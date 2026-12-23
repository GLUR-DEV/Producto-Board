using CommunityToolkit.Maui.Markup;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The history by day, for all medication or one. Tapping a line corrects it.</summary>
public sealed class MedHistoryPage : ContentPage
{
    private readonly BoardStore _store;
    private readonly OneAtATime _once = new();
    private MedHistoryViewModel? _history;

    public MedHistoryPage(BoardStore store)
    {
        _store = store;
        Title = "History";
        BackgroundColor = Palette.Window;
        var filter = new Picker { TextColor = Palette.Text, BackgroundColor = Palette.Field, Margin = new Thickness(16, 12, 16, 0) }
            .Bind(Picker.ItemsSourceProperty, nameof(MedHistoryViewModel.Filters))
            .Bind(Picker.SelectedIndexProperty, nameof(MedHistoryViewModel.FilterIndex), BindingMode.TwoWay)
            .SemanticDescription("Which medication");
        var summary = MedParts.Muted(nameof(MedHistoryViewModel.Summary));
        summary.Margin = new Thickness(16, 8);
        // A year can be over a thousand lines, so unlike the other lists this one only makes what is seen
        var list = new CollectionView { SelectionMode = SelectionMode.None, ItemTemplate = new DataTemplate(LineView), Margin = new Thickness(16, 0) }
            .Bind(ItemsView.ItemsSourceProperty, nameof(MedHistoryViewModel.Rows));
        var page = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) } };
        page.Add(filter, 0, 0);
        page.Add(summary, 0, 1);
        page.Add(list, 0, 2);
        Content = page;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_history is null) BindingContext = _history = new(_store, action => MainThread.BeginInvokeOnMainThread(action));
        else _history.Refresh();
    }

    /// <summary>A new page is made each time it is opened, so its view model must let go of the store.</summary>
    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (Navigation.NavigationStack.Contains(this)) return; // only covered by the editor
        _history?.Dispose();
        _history = null;
    }

    private View LineView()
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 8), ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(MedParts.Icon(), 0);
        row.Add(new VerticalStackLayout
        {
            Children =
            {
                new Label { TextColor = Palette.Text, FontSize = 16 }.Bind(Label.TextProperty, nameof(HistoryRow.Name)),
                new Label { TextColor = Palette.TextMuted, FontSize = 13 }
                    .Bind(Label.TextProperty, binding1: new Binding(nameof(HistoryRow.Time)), binding2: new Binding(nameof(HistoryRow.Detail)),
                        convert: ((string? time, string? detail) v) => $"{v.time}, {v.detail}")
            }
        }, 1);
        row.Add(new Label { FontSize = 14, VerticalOptions = LayoutOptions.Center }
            .Bind(Label.TextProperty, nameof(HistoryRow.State))
            .Bind(Label.TextColorProperty, nameof(HistoryRow.IsMissed), convert: (bool missed) => missed ? Palette.Error : Palette.Text), 2);
        row.Bind(SemanticProperties.DescriptionProperty, nameof(HistoryRow.AccessibleText));
        MedParts.OnTap(row, async () =>
        {
            if (row.BindingContext is HistoryRow line && _history is { } history)
                await _once.RunAsync(() => DoseEditorPage.ShowAsync(this, history.CreateEditor(line)));
        });
        var heading = MedParts.Heading("").Bind(Label.TextProperty, nameof(HistoryRow.Heading)).Bind(IsVisibleProperty, nameof(HistoryRow.HasHeading));
        (heading.FontSize, heading.Margin) = (16, new Thickness(0, 14, 0, 2));
        return new VerticalStackLayout { Children = { heading, row } };
    }
}
