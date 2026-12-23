using CommunityToolkit.Maui.Markup;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Mobile.Services;

namespace TaskBoard.Mobile.Views;

public enum EditorResult { Cancelled, Saved, Delete }

/// <summary>New and Edit, for a card or a daily task. Modal, so the only ways out are Save, Delete and Cancel (or back).</summary>
public sealed class CardEditorPage : ContentPage
{
    private readonly CardEditorViewModel _viewModel;
    private readonly TaskCompletionSource<EditorResult> _result = new();
    private bool _asking;

    /// <summary>Opens the editor over the current page and closes it again when the person is done.</summary>
    public static async Task<EditorResult> ShowAsync(INavigation navigation, CardEditorViewModel viewModel)
    {
        var page = new CardEditorPage(viewModel);
        await navigation.PushModalAsync(page);
        var result = await page._result.Task;
        await navigation.PopModalAsync();
        return result;
    }

    private CardEditorPage(CardEditorViewModel viewModel)
    {
        _viewModel = viewModel;
        BindingContext = viewModel;
        BackgroundColor = Palette.Window;

        var cancel = SmallButton("Cancel", Palette.Column);
        cancel.Clicked += async (_, _) => await CancelAsync();
        var save = SmallButton("Save", Palette.Accent);
        save.Clicked += async (_, _) => await SaveAsync();
        var heading = new Label
        {
            Text = $"{(viewModel.IsNew ? "New" : "Edit")} {viewModel.Kind}", TextColor = Palette.Text, FontSize = 18,
            FontAttributes = FontAttributes.Bold, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center
        };
        var header = new Grid
        {
            Padding = new Thickness(16, 8), BackgroundColor = Palette.Chrome,
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
        header.Add(cancel, 0);
        header.Add(heading, 1);
        header.Add(save, 2);

        // Outside the scrolling part, so it is seen wherever the form is scrolled to
        var error = new Label { TextColor = Palette.Error, Margin = new Thickness(16, 8, 16, 0) }
            .Bind(Label.TextProperty, nameof(CardEditorViewModel.Error))
            .Bind(IsVisibleProperty, nameof(CardEditorViewModel.HasError));

        var form = new VerticalStackLayout { Padding = 16, Spacing = 6 };
        form.Add(Caption("Title"));
        form.Add(Field(nameof(CardEditorViewModel.Title), "Title", Limits.Title));
        form.Add(Caption("Category"));
        form.Add(CategoryRow());
        form.Add(Caption("Priority"));
        form.Add(new Picker
        {
            ItemsSource = new List<Priority> { Priority.High, Priority.Medium, Priority.Low },
            TextColor = Palette.Text, BackgroundColor = Palette.Field
        }.Bind(Picker.SelectedItemProperty, nameof(CardEditorViewModel.Priority), BindingMode.TwoWay)
            .SemanticDescription("Priority"));
        if (viewModel.IsDaily)
        {
            form.Add(new Label
            {
                Text = "Added to TODO as \"Due today\" on each day of the schedule.", TextColor = Palette.TextMuted,
                Margin = new Thickness(0, 6, 0, 0)
            });
        }
        else
        {
            form.Add(Caption("Due date"));
            form.Add(new DatePicker { Format = "dd MMM yyyy", TextColor = Palette.Text, BackgroundColor = Palette.Field }
                .Bind(DatePicker.DateProperty, nameof(CardEditorViewModel.DueDate), BindingMode.TwoWay)
                .Bind(IsEnabledProperty, nameof(CardEditorViewModel.CanPickDate))
                .SemanticDescription("Due date"));
            form.Add(SameDayRow());
        }
        form.Add(Caption("Description"));
        form.Add(new Editor
        {
            HeightRequest = 120, TextColor = Palette.Text, BackgroundColor = Palette.Field
        }.Bind(Editor.TextProperty, nameof(CardEditorViewModel.Description), BindingMode.TwoWay)
            .SemanticDescription("Description"));

        var more = new Button
        {
            TextColor = Palette.Text, BackgroundColor = Palette.Column, Margin = new Thickness(0, 10, 0, 0)
        }.Bind(Button.TextProperty, nameof(CardEditorViewModel.ShowMore),
                convert: (bool open) => open ? "Hide resources, GitHub and folder" : "Resources, GitHub and folder")
            .Bind(Button.CommandProperty, nameof(CardEditorViewModel.ToggleMoreCommand));
        form.Add(more);
        form.Add(MoreSection().Bind(IsVisibleProperty, nameof(CardEditorViewModel.ShowMore)));

        if (!viewModel.IsNew)
        {
            var delete = new Button
            {
                Text = $"Delete {viewModel.Kind}", TextColor = Palette.Error, BackgroundColor = Palette.Column,
                Margin = new Thickness(0, 20, 0, 0)
            };
            delete.Clicked += (_, _) => _result.TrySetResult(EditorResult.Delete);
            form.Add(delete);
        }

        var page = new Grid
        {
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) }
        };
        page.Add(header, 0, 0);
        page.Add(error, 0, 1);
        page.Add(new ScrollView { Content = form }, 0, 2);
        Content = page;
        // Keeps the header clear of the status bar and the form clear of the keyboard
        SafeAreaEdges = SafeAreaEdges.All;
    }

    // ---- Parts --------------------------------------------------------------

    private View CategoryRow()
    {
        var choose = SmallButton("Choose", Palette.Column);
        choose.IsVisible = _viewModel.Categories.Count > 0;
        choose.Clicked += async (_, _) =>
        {
            string? answer = await DisplayActionSheetAsync("Category", "Cancel", null, [.. _viewModel.Categories]);
            if (answer is not null && _viewModel.Categories.Contains(answer)) _viewModel.Category = answer;
        };
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(Field(nameof(CardEditorViewModel.Category), "Pick or type a category", Limits.Category), 0);
        row.Add(choose, 1);
        return row;
    }

    private static View SameDayRow()
    {
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(new Label
        {
            Text = "Same day / daily card (due the day it is created)", TextColor = Palette.TextMuted,
            VerticalOptions = LayoutOptions.Center
        }, 0);
        row.Add(new Switch { OnColor = Palette.Accent }
            .Bind(Switch.IsToggledProperty, nameof(CardEditorViewModel.IsSameDay), BindingMode.TwoWay)
            .SemanticDescription("Same day card"), 1);
        return row;
    }

    private View MoreSection()
    {
        var rows = new VerticalStackLayout { Spacing = 12 };
        BindableLayout.SetItemsSource(rows, _viewModel.Resources);
        BindableLayout.SetItemTemplate(rows, new DataTemplate(ResourceView));

        var add = new Button { Text = "Add resource", TextColor = Palette.Text, BackgroundColor = Palette.Column }
            .Bind(Button.CommandProperty, nameof(CardEditorViewModel.AddResourceCommand))
            .Bind(IsVisibleProperty, nameof(CardEditorViewModel.CanAddResource));

        var open = SmallButton("Open", Palette.Column);
        open.Bind(IsVisibleProperty, nameof(CardEditorViewModel.GitHub),
            convert: (string? repo) => GitHubRepo.IsValid(repo?.Trim()));
        open.Clicked += async (_, _) => await LinkOpener.OpenAsync(this, GitHubRepo.ToUrl(_viewModel.GitHub.Trim()));
        var gitHub = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        gitHub.Add(Field(nameof(CardEditorViewModel.GitHub), "owner/repo", Limits.GitHub, Keyboard.Url), 0);
        gitHub.Add(open, 1);

        return new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Caption("Resources (up to 5)"), rows, add, Caption("GitHub (optional)"), gitHub,
                Caption("Project folder on the PC (optional)"),
                Field(nameof(CardEditorViewModel.Folder), "C:\\Code\\project", Limits.Folder, Keyboard.Url)
            }
        };
    }

    private View ResourceView()
    {
        var kind = new Picker
        {
            ItemsSource = new List<ResourceKind> { ResourceKind.Web, ResourceKind.Path }, WidthRequest = 90,
            TextColor = Palette.Text, BackgroundColor = Palette.Field
        }.Bind(Picker.SelectedItemProperty, nameof(ResourceRow.Kind), BindingMode.TwoWay)
            .SemanticDescription("Web or Path");
        var open = SmallButton("Open", Palette.Column);
        open.SetBinding(IsVisibleProperty, nameof(ResourceRow.IsWeb));
        var remove = SmallButton("Remove", Palette.Column);

        var first = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        first.Add(Field(nameof(ResourceRow.Label), "Label", Limits.Label), 0);
        first.Add(kind, 1);
        var view = new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                first,
                Field(nameof(ResourceRow.Address), "https://example.com or C:\\file", Limits.Address, Keyboard.Url),
                new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End, Children = { open, remove } }
            }
        };
        open.Clicked += async (_, _) =>
        {
            if (view.BindingContext is not ResourceRow row) return;
            string address = ResourceAddress.Clean(row.Address);
            if (ResourceAddress.IsWeb(address)) await LinkOpener.OpenAsync(this, address);
            else await DisplayAlertAsync("Can't open the link", "Enter an http(s):// link first.", "OK");
        };
        remove.Clicked += (_, _) =>
        {
            if (view.BindingContext is ResourceRow row) _viewModel.RemoveResourceCommand.Execute(row);
        };
        return view;
    }

    internal static Label Caption(string text) =>
        new() { Text = text, TextColor = Palette.TextMuted, FontSize = 13, Margin = new Thickness(0, 6, 0, 0) };

    private static Entry Field(string path, string placeholder, int maxLength, Keyboard? keyboard = null) =>
        new Entry
        {
            Placeholder = placeholder, MaxLength = maxLength, Keyboard = keyboard ?? Keyboard.Text,
            TextColor = Palette.Text, PlaceholderColor = Palette.TextMuted, BackgroundColor = Palette.Field
        }.Bind(Entry.TextProperty, path, BindingMode.TwoWay);

    internal static Button SmallButton(string text, Color fill) =>
        new() { Text = text, BackgroundColor = fill, TextColor = Palette.Text, Padding = new Thickness(14, 6) };

    // ---- Closing ------------------------------------------------------------

    private async Task SaveAsync()
    {
        switch (_viewModel.Save())
        {
            case SaveResult.Saved:
                _result.TrySetResult(EditorResult.Saved);
                break;
            case SaveResult.DeletedElsewhere:
                await DisplayAlertAsync("Task Board", $"This {_viewModel.Kind} was deleted on another device, so nothing was saved.", "OK");
                _result.TrySetResult(EditorResult.Cancelled);
                break;
        }
    }

    private async Task CancelAsync()
    {
        if (_asking) return;
        _asking = true;
        try
        {
            if (!_viewModel.HasChanges
                || await DisplayAlertAsync("Discard changes?", $"Your changes to this {_viewModel.Kind} are not saved.", "Discard", "Keep editing"))
                _result.TrySetResult(EditorResult.Cancelled);
        }
        finally { _asking = false; }
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CancelAsync();
        return true; // the page is closed by whoever opened it
    }
}
