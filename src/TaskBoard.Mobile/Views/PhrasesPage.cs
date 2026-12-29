using CommunityToolkit.Maui.Markup;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The saved phrases, opened from Settings: add, edit, move and delete. Every change is saved at once.</summary>
public sealed class PhrasesPage : ContentPage
{
    private const string EditPhrase = "Edit", Up = "Move up", Down = "Move down", Remove = "Delete", Restore = "Restore original";

    private readonly PhrasesViewModel _phrases;
    private bool _busy; // a double tap must not open two

    public PhrasesPage(PhrasesViewModel phrases)
    {
        _phrases = phrases;
        Title = "Saved phrases";
        BindingContext = phrases;
        BackgroundColor = Palette.Window;

        var set = new VerticalStackLayout { Spacing = 14 }
            .Bind(BindableLayout.ItemsSourceProperty, nameof(PhrasesViewModel.SetItems));
        BindableLayout.SetItemTemplate(set, new DataTemplate(PhraseView));
        static Label Heading(string text) => new() { Text = text, TextColor = Palette.Accent, FontAttributes = FontAttributes.Bold };
        var list = new VerticalStackLayout { Spacing = 14 }
            .Bind(BindableLayout.ItemsSourceProperty, nameof(PhrasesViewModel.Items));
        BindableLayout.SetItemTemplate(list, new DataTemplate(PhraseView));
        BindableLayout.SetEmptyView(list, new Label { Text = "No phrases yet.", TextColor = Palette.TextMuted });
        var add = new Button { Text = "Add phrase", BackgroundColor = Palette.Accent, TextColor = Palette.Text }
            .Bind(IsVisibleProperty, nameof(PhrasesViewModel.CanAdd));
        add.Clicked += async (_, _) => await OnceAsync(() => EditAsync(null));

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16, Spacing = 16,
                Children =
                {
                    new Label { Text = "Tick these under a prompt to add them to it.", TextColor = Palette.TextMuted },
                    Heading("Set phrases, for the type of a step"), set, Heading("Your phrases"), list, add
                }
            }
        };
    }

    private View PhraseView()
    {
        var more = CardEditorPage.SmallButton("...", Palette.Column).SemanticDescription("Phrase actions");
        more.VerticalOptions = LayoutOptions.Start;
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                new Label { TextColor = Palette.Text, FontSize = 16 }.Bind(Label.TextProperty, nameof(PhraseRecord.Name)),
                new Label { Text = "On by default", TextColor = Palette.Accent, FontSize = 12 }
                    .Bind(IsVisibleProperty, nameof(PhraseRecord.OnByDefault)),
                new Label { TextColor = Palette.TextMuted }.Bind(Label.TextProperty, nameof(PhraseRecord.Text))
            }
        }, 0);
        row.Add(more, 1);
        more.Clicked += async (_, _) =>
        {
            if (row.BindingContext is PhraseRecord phrase) await OnceAsync(() => ActionsAsync(phrase));
        };
        return row;
    }

    private async Task ActionsAsync(PhraseRecord phrase)
    {
        if (Phrases.KindOf(phrase.Id) != StepKind.None)
        {
            string[] choices = PhrasesViewModel.CanRestore(phrase) ? [EditPhrase, Restore] : [EditPhrase];
            string? choice = await DisplayActionSheetAsync(phrase.Name, "Cancel", null, choices);
            if (choice == EditPhrase) await EditAsync(phrase);
            else if (choice == Restore && await DisplayAlertAsync($"Give \"{phrase.Name}\" its original wording?",
                         "Prompts that already contain yours keep it.", "Restore", "Cancel"))
                _phrases.Restore(phrase.Id);
            return;
        }
        int at = _phrases.Items.ToList().FindIndex(p => p.Id == phrase.Id);
        var actions = new List<string> { EditPhrase };
        if (at > 0) actions.Add(Up);
        if (at < _phrases.Items.Count - 1) actions.Add(Down);
        switch (await DisplayActionSheetAsync(phrase.Name, "Cancel", Remove, [.. actions]))
        {
            case EditPhrase:
                await EditAsync(phrase);
                break;
            case Up:
                _phrases.Move(phrase.Id, up: true);
                break;
            case Down:
                _phrases.Move(phrase.Id, up: false);
                break;
            case Remove:
                if (await DisplayAlertAsync($"Delete \"{phrase.Name}\"?", "Prompts that already contain it keep it.", "Delete", "Cancel"))
                    _phrases.Remove(phrase.Id);
                break;
        }
    }

    private Task EditAsync(PhraseRecord? phrase) => PhraseEditorPage.ShowAsync(Navigation, _phrases.CreateEditor(phrase));

    private async Task OnceAsync(Func<Task> show)
    {
        if (_busy) return;
        _busy = true;
        try { await show(); }
        finally { _busy = false; }
    }
}

/// <summary>Adds or edits one saved phrase.</summary>
public sealed class PhraseEditorPage : ContentPage
{
    private readonly PhraseEditorViewModel _phrase;
    private readonly TaskCompletionSource _closed = new();
    private bool _asking;

    public static async Task ShowAsync(INavigation navigation, PhraseEditorViewModel phrase)
    {
        var page = new PhraseEditorPage(phrase);
        await navigation.PushModalAsync(page);
        await page._closed.Task;
        await navigation.PopModalAsync();
    }

    private PhraseEditorPage(PhraseEditorViewModel phrase)
    {
        _phrase = phrase;
        BindingContext = phrase;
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
            Text = phrase.Heading, TextColor = Palette.Text, FontSize = 18,
            FontAttributes = FontAttributes.Bold, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center
        }, 1);
        header.Add(save, 2);

        var on = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        on.Add(new Label { Text = "On by default when a prompt is added", TextColor = Palette.Text, VerticalOptions = LayoutOptions.Center }, 0);
        on.Add(new Switch { OnColor = Palette.Accent }
            .Bind(Switch.IsToggledProperty, nameof(PhraseEditorViewModel.OnByDefault), BindingMode.TwoWay)
            .SemanticDescription("On by default"), 1);

        var nameCaption = CardEditorPage.Caption("Name");
        var name = new Entry { MaxLength = Limits.PhraseName, TextColor = Palette.Text, BackgroundColor = Palette.Field }
            .Bind(Entry.TextProperty, nameof(PhraseEditorViewModel.Name), BindingMode.TwoWay)
            .SemanticDescription("Name");
        nameCaption.IsVisible = name.IsVisible = on.IsVisible = !phrase.IsSet;

        var form = new VerticalStackLayout
        {
            Padding = 16, Spacing = 6,
            Children =
            {
                new Label { TextColor = Palette.Error }
                    .Bind(Label.TextProperty, nameof(PhraseEditorViewModel.Error))
                    .Bind(IsVisibleProperty, nameof(PhraseEditorViewModel.HasError)),
                nameCaption, name,
                CardEditorPage.Caption("Phrase, added as one line to the prompt"),
                new Editor { MaxLength = Limits.PhraseText, HeightRequest = 120, TextColor = Palette.Text, BackgroundColor = Palette.Field }
                    .Bind(Editor.TextProperty, nameof(PhraseEditorViewModel.Text), BindingMode.TwoWay)
                    .SemanticDescription("Phrase"),
                on
            }
        };
        var page = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        page.Add(header, 0, 0);
        page.Add(new ScrollView { Content = form }, 0, 1);
        Content = page;
        SafeAreaEdges = SafeAreaEdges.All;
    }

    private async Task SaveAsync()
    {
        var result = _phrase.Save();
        if (result == SaveResult.Invalid) return;
        if (result == SaveResult.DeletedElsewhere)
            await DisplayAlertAsync("Task Board", "This phrase was deleted on another device, so nothing was saved.", "OK");
        _closed.TrySetResult();
    }

    private async Task CancelAsync()
    {
        if (_asking) return;
        _asking = true;
        try
        {
            if (!_phrase.HasChanges
                || await DisplayAlertAsync("Discard changes?", "Your changes to this phrase are not saved.", "Discard", "Keep editing"))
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
