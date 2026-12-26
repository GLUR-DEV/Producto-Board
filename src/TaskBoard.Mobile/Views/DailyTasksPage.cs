using CommunityToolkit.Maui.Markup;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The daily tasks, opened from Settings: add, edit, and delete with undo. The PC copies them to TODO.</summary>
public sealed class DailyTasksPage : ContentPage
{
    private readonly DailyTasksViewModel _viewModel;
    private bool _opening;

    public CardReorder Reorder { get; }

    public DailyTasksPage(DailyTasksViewModel viewModel)
    {
        _viewModel = viewModel;
        Title = "Daily tasks";
        BindingContext = viewModel;
        BackgroundColor = Palette.Window;

        var hint = new Label { TextColor = Palette.TextMuted, Margin = new Thickness(16, 12, 16, 8) }
            .Bind(Label.TextProperty, nameof(DailyTasksViewModel.Hint));
        var list = new CollectionView
        {
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(TaskTemplate),
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 10 },
            Margin = new Thickness(16, 0),
            Footer = new BoxView { HeightRequest = 80, Color = Colors.Transparent } // keeps the last task clear of the add button
        }.Bind(ItemsView.ItemsSourceProperty, nameof(DailyTasksViewModel.Tasks));
        ColumnPage.KeepTopVisible(list);
        Reorder = new CardReorder(list, () => viewModel.Tasks, free: false, viewModel.Place);
        var empty = new Label
        {
            Text = "No daily tasks yet.", TextColor = Palette.TextMuted, HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 40), InputTransparent = true
        }.Bind(IsVisibleProperty, $"{nameof(DailyTasksViewModel.Tasks)}.Count", converter: new CountIsZeroConverter());
        var add = ColumnPage.AddButton("Add a daily task");
        add.Clicked += async (_, _) => await OpenAsync(null);
        var body = new Grid { Children = { list, empty, Reorder.DropLine, add } };

        var page = new Grid
        {
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
        page.Add(hint, 0, 0);
        page.Add(body, 0, 1);
        page.Add(ColumnPage.UndoBar(), 0, 2);
        Content = page;
    }

    private View TaskTemplate()
    {
        var (face, handle) = ColumnPage.CardFace();
        Reorder.Add(face, handle);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            if (face.BindingContext is CardDisplay shown) await OpenAsync(shown.Id);
        };
        face.GestureRecognizers.Add(tap);
        return face;
    }

    private async Task OpenAsync(Guid? id)
    {
        if (_opening) return;
        _opening = true; // a double tap must not open two
        try
        {
            if (id is { } task) await CardViewPage.ShowAsync(Navigation, _viewModel, task);
            else await CardEditorPage.ShowAsync(Navigation, _viewModel.CreateEditor()!);
        }
        finally { _opening = false; }
    }
}
