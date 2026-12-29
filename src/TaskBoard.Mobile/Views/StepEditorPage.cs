using CommunityToolkit.Maui.Markup;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>Edits one step: its text, its optional prompt and, on a card with a GitHub repository, its version and kind.</summary>
public sealed class StepEditorPage : ContentPage
{
    private readonly StepEditorViewModel _step;
    private readonly TaskCompletionSource _closed = new();
    private bool _asking;

    public static async Task ShowAsync(INavigation navigation, StepEditorViewModel step)
    {
        var page = new StepEditorPage(step);
        await navigation.PushModalAsync(page);
        await page._closed.Task;
        await navigation.PopModalAsync();
    }

    private StepEditorPage(StepEditorViewModel step)
    {
        _step = step;
        BindingContext = step;
        BackgroundColor = Palette.Window;

        var cancel = CardEditorPage.SmallButton("Cancel", Palette.Column);
        cancel.Clicked += async (_, _) => await CancelAsync();
        var save = CardEditorPage.SmallButton("Save", Palette.Accent);
        save.Clicked += async (_, _) => await SaveAsync();
        var header = new Grid
        {
            Padding = new Thickness(16, 8), BackgroundColor = Palette.Chrome,
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
        header.Add(cancel, 0);
        header.Add(new Label
        {
            Text = "Edit step", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center
        }, 1);
        header.Add(save, 2);

        var fields = new VerticalStackLayout
        {
            Padding = new Thickness(16, 8, 16, 6), Spacing = 6,
            Children =
            {
                new Label { TextColor = Palette.Error }
                    .Bind(Label.TextProperty, nameof(StepEditorViewModel.Error))
                    .Bind(IsVisibleProperty, nameof(StepEditorViewModel.HasError)),
                CardEditorPage.Caption("Step"),
                StepLine(),
                CardEditorPage.Caption("Prompt (optional)")
            }
        };
        // Fills the rest of the page and scrolls by itself, so a long prompt stays above the keyboard
        var prompt = new Editor
        {
            MaxLength = Limits.Prompt, TextColor = Palette.Text, BackgroundColor = Palette.Field, Margin = new Thickness(16, 0)
        }.Bind(Editor.TextProperty, nameof(StepEditorViewModel.Prompt), BindingMode.TwoWay)
            .SemanticDescription("Prompt");

        var page = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        page.Add(header, 0, 0);
        page.Add(fields, 0, 1);
        page.Add(prompt, 0, 2);
        page.Add(PhrasesView(), 0, 3);
        Content = page;
        SafeAreaEdges = SafeAreaEdges.All;
    }

    private View StepLine()
    {
        var line = new Grid { ColumnSpacing = 6, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        line.Add(new Entry { MaxLength = Limits.StepText, TextColor = Palette.Text, BackgroundColor = Palette.Field }
            .Bind(Entry.TextProperty, nameof(StepEditorViewModel.Text), BindingMode.TwoWay)
            .SemanticDescription("Step"), 1);
        if (!_step.HasVersionAndKind) return line;
        line.Add(VersionEntry(nameof(StepEditorViewModel.Version)), 0);
        line.Add(KindPicker(nameof(StepEditorViewModel.Kind)), 2);
        return line;
    }

    /// <summary>The box for a version such as 1.4.1.</summary>
    internal static Entry VersionEntry(string path) => new Entry
    {
        Placeholder = "Ver", MaxLength = 17, WidthRequest = 64, TextColor = Palette.Text, PlaceholderColor = Palette.TextMuted,
        BackgroundColor = Palette.Field, IsTextPredictionEnabled = false
    }.Bind(Entry.TextProperty, path, BindingMode.TwoWay).SemanticDescription("Version");

    /// <summary>Scope, Code or None.</summary>
    internal static Picker KindPicker(string path) => new Picker
    {
        ItemsSource = StepPrompt.Kinds.ToList(), WidthRequest = 68, TextColor = Palette.Text, BackgroundColor = Palette.Field
    }.Bind(Picker.SelectedItemProperty, path, BindingMode.TwoWay).SemanticDescription("Prompt for");

    private const double PhraseRow = 36;

    /// <summary>The person's own phrases, which scroll, and in a narrow column at the right the one of each kind.</summary>
    private View PhrasesView()
    {
        VerticalStackLayout Ticks(System.Collections.IEnumerable phrases)
        {
            var ticks = new VerticalStackLayout();
            BindableLayout.SetItemsSource(ticks, phrases);
            BindableLayout.SetItemTemplate(ticks, new DataTemplate(PhraseTickView));
            return ticks;
        }

        var save = CardEditorPage.SmallButton("+ New", Palette.Column).SemanticDescription("Save new phrase")
            .Bind(IsVisibleProperty, nameof(StepEditorViewModel.CanSavePhrase));
        save.Clicked += async (_, _) =>
        {
            if (_asking) return;
            _asking = true;
            try { await PhraseEditorPage.ShowAsync(Navigation, _step.CreatePhraseEditor()); }
            finally { _asking = false; }
            _step.ReloadPhrases();
        };
        var heading = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        heading.Add(Heading("Phrases to add at the end"), 0);
        heading.Add(save, 1);

        var parts = new Grid
        {
            Padding = new Thickness(16, 8, 16, 12), RowSpacing = 4,
            RowDefinitions = { new(GridLength.Auto), new(new GridLength(3 * PhraseRow)) },
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }
        };
        parts.Add(heading, 0, 0);
        parts.Add(new ScrollView { Content = Ticks(_step.Phrases) }, 0, 1);
        if (!_step.HasVersionAndKind) return parts;
        var line = new BoxView { WidthRequest = 1, Color = Palette.CardBorder, Margin = new Thickness(10, 0) };
        parts.Add(line, 1, 0);
        parts.SetRowSpan(line, 2);
        parts.Add(Heading("Type"), 2, 0);
        parts.Add(Ticks(_step.SetPhrases), 2, 1);
        return parts;

        static Label Heading(string text) => new() { Text = text, TextColor = Palette.TextMuted, FontSize = 13, VerticalOptions = LayoutOptions.Center };
    }

    private View PhraseTickView()
    {
        // A label, not a CheckBox, because that one also reports the changes that come from typing in the prompt
        var box = new Label { FontSize = 22, WidthRequest = 34, TextColor = Palette.Accent, VerticalOptions = LayoutOptions.Center }
            .Bind(Label.TextProperty, nameof(PhraseTick.IsOn), convert: (bool on) => on ? "\u2611" : "\u2610")
            .Bind(SemanticProperties.DescriptionProperty, nameof(PhraseTick.IsOn), convert: (bool on) => on ? "On" : "Off");
        var name = new Label { TextColor = Palette.Text, VerticalOptions = LayoutOptions.Center, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation }
            .Bind(Label.TextProperty, nameof(PhraseTick.Name));
        var row = new Grid { HeightRequest = PhraseRow, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        row.Add(box, 0);
        row.Add(name, 1);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (row.BindingContext is PhraseTick phrase) _step.SetPhrase(phrase, !phrase.IsOn);
        };
        row.GestureRecognizers.Add(tap);
        return row;
    }

    private async Task SaveAsync()
    {
        var result = _step.Save();
        if (result == SaveResult.Invalid) return;
        if (result == SaveResult.DeletedElsewhere)
            await DisplayAlertAsync("Task Board", "This step was deleted on another device, so nothing was saved.", "OK");
        _closed.TrySetResult();
    }

    private async Task CancelAsync()
    {
        if (_asking) return;
        _asking = true;
        try
        {
            if (!_step.HasChanges
                || await DisplayAlertAsync("Discard changes?", "Your changes to this step are not saved.", "Discard", "Keep editing"))
                _closed.TrySetResult();
        }
        finally { _asking = false; }
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CancelAsync();
        return true; // the page is closed by ShowAsync
    }
}
