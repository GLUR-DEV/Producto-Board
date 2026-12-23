using System.Collections;
using System.Collections.Specialized;
using CommunityToolkit.Maui.Markup;
using Microsoft.Maui.Controls.Shapes;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>One column (TODO, DOING or DONE): the status chip, a pull-to-refresh list of cards, the add button and the undo bar.</summary>
public sealed class ColumnPage : ContentPage
{
    private readonly BoardPageViewModel _viewModel;
    private readonly CardStatus _status;
    private readonly List<CardView> _cards = [];
    private readonly Func<Guid?, Task> _open;

    /// <param name="open">Opens the view of a card, or the editor for a new one when given null.</param>
    public ColumnPage(BoardPageViewModel viewModel, CardStatus status, Func<Task> chipTapped, Func<Guid?, Task> open)
    {
        (_viewModel, _status, _open) = (viewModel, status, open);
        var (itemsPath, titlePath) = status switch
        {
            CardStatus.Todo => (nameof(BoardPageViewModel.Todo), nameof(BoardPageViewModel.TodoTitle)),
            CardStatus.Doing => (nameof(BoardPageViewModel.Doing), nameof(BoardPageViewModel.DoingTitle)),
            _ => (nameof(BoardPageViewModel.Done), nameof(BoardPageViewModel.DoneTitle))
        };
        BindingContext = viewModel;
        BackgroundColor = Palette.Window;
        this.Bind(TitleProperty, titlePath);

        var chipLabel = new Label { TextColor = Colors.White, FontSize = 13 }
            .Bind(Label.TextProperty, $"{nameof(BoardPageViewModel.Chip)}.{nameof(StatusChip.Text)}")
            .Bind(SemanticProperties.DescriptionProperty, $"{nameof(BoardPageViewModel.Chip)}.{nameof(StatusChip.Text)}",
                stringFormat: "Sync status: {0}");
        var chip = new Border
        {
            HorizontalOptions = LayoutOptions.Start, Margin = new Thickness(16, 10, 16, 4),
            Padding = new Thickness(12, 4), StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = chipLabel
        }.Bind(BackgroundColorProperty, nameof(BoardPageViewModel.Chip), converter: new ChipColorConverter());
        chip.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await chipTapped()) });

        var list = new CollectionView
        {
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(CardTemplate),
            Margin = new Thickness(16, 0),
            Footer = new BoxView { HeightRequest = 80, Color = Colors.Transparent } // keeps the last card clear of the add button
        }.Bind(ItemsView.ItemsSourceProperty, itemsPath);
        KeepTopVisible(list);

        var refresh = new RefreshView { Content = list, RefreshColor = Palette.Accent }
            .Bind(RefreshView.IsRefreshingProperty, nameof(BoardPageViewModel.IsRefreshing), BindingMode.TwoWay)
            .Bind(RefreshView.CommandProperty, nameof(BoardPageViewModel.SyncNowCommand));

        // Not an EmptyView, so pulling to refresh still works on an empty column
        var empty = new Label
        {
            Text = "Nothing here.", TextColor = Palette.TextMuted, HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 40), InputTransparent = true
        }.Bind(IsVisibleProperty, $"{itemsPath}.Count", converter: new CountIsZeroConverter());

        var body = new Grid();
        body.Add(refresh);
        body.Add(empty);
        var add = AddButton("Add a card");
        add.Clicked += async (_, _) => await _open(null);
        body.Add(add);

        var grid = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) } };
        grid.Add(chip, 0, 0);
        grid.Add(body, 0, 1);
        grid.Add(UndoBar(), 0, 2);
        Content = grid;
    }

    /// <summary>
    /// Android keeps the first visible card in place when one is added above it. At the top of the list that
    /// would hide a new card that sorts first, so there the list goes back to the top.
    /// </summary>
    internal static void KeepTopVisible(CollectionView list)
    {
        bool atTop = true;
        INotifyCollectionChanged? watched = null;
        void ToTop()
        {
            if (atTop && list.ItemsSource is ICollection { Count: > 0 }) list.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
        }
        void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (atTop && e.NewStartingIndex == 0) list.Dispatcher.Dispatch(() => { atTop = true; ToTop(); });
        }
        list.Scrolled += (_, e) => atTop = e.FirstVisibleItemIndex <= 0;
        // Only while shown, because the cards outlast the page
        list.Loaded += (_, _) =>
        {
            if (watched is not null) watched.CollectionChanged -= OnChanged;
            watched = list.ItemsSource as INotifyCollectionChanged;
            if (watched is not null) watched.CollectionChanged += OnChanged;
            ToTop();
        };
        list.Unloaded += (_, _) =>
        {
            if (watched is not null) watched.CollectionChanged -= OnChanged;
            watched = null;
        };
    }

    internal static Button AddButton(string description) => new Button
    {
        Text = "+", FontSize = 28, WidthRequest = 56, HeightRequest = 56, CornerRadius = 28, Padding = 0,
        BackgroundColor = Palette.Accent, TextColor = Colors.White, Margin = 20,
        HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.End
    }.SemanticDescription(description);

    /// <summary>Shown while a deleted card or daily task can still be brought back.</summary>
    internal static View UndoBar()
    {
        var bar = new Grid
        {
            BackgroundColor = Palette.Column, Padding = new Thickness(16, 6), ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        }.Bind(IsVisibleProperty, nameof(CardListViewModel.HasPendingDelete));
        bar.Add(new Label
            { TextColor = Palette.Text, VerticalOptions = LayoutOptions.Center, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation }
            .Bind(Label.TextProperty, nameof(CardListViewModel.PendingText)), 0);
        bar.Add(new Button { Text = "Undo", TextColor = Palette.Accent, BackgroundColor = Colors.Transparent, FontAttributes = FontAttributes.Bold }
            .Bind(Button.CommandProperty, nameof(CardListViewModel.UndoDeleteCommand)), 1);
        return bar;
    }

    /// <summary>The first card for which <paramref name="hit"/> is true. The list reuses its few card views.</summary>
    public CardView? FindCard(Func<CardView, bool> hit) => _cards.Find(card => hit(card));

    private View CardTemplate()
    {
        var face = CardFace();
        var card = new CardView(face, _status, _viewModel.Move);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            if (card.BindingContext is CardDisplay shown) await _open(shown.Id);
        };
        face.GestureRecognizers.Add(tap);
        _cards.Add(card);
        return card;
    }

    /// <summary>How a card or daily task looks in a list.</summary>
    internal static Border CardFace()
    {
        var category = new Label { FontSize = 11, TextColor = Palette.TextMuted }
            .Bind(Label.TextProperty, nameof(CardDisplay.CategoryText))
            .Bind(IsVisibleProperty, nameof(CardDisplay.HasCategory));
        var title = new Label
            { FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Palette.Text, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation }
            .Bind(Label.TextProperty, nameof(CardDisplay.Title));
        var description = new Label
            { FontSize = 13, TextColor = Palette.TextMuted, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation }
            .Bind(Label.TextProperty, nameof(CardDisplay.Description))
            .Bind(IsVisibleProperty, nameof(CardDisplay.HasDescription));

        var steps = new Label { FontSize = 12, TextColor = Palette.TextMuted }
            .Bind(Label.TextProperty, nameof(CardDisplay.StepsLine))
            .Bind(IsVisibleProperty, nameof(CardDisplay.HasSteps));

        var pillLabel = new Label { FontSize = 11 }
            .Bind(Label.TextProperty, nameof(CardDisplay.PriorityText))
            .Bind(Label.TextColorProperty, nameof(CardDisplay.Priority), converter: new PriorityColorConverter(text: true));
        var pill = new Border
        {
            Padding = new Thickness(10, 2), StrokeThickness = 0, VerticalOptions = LayoutOptions.Center,
            StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = pillLabel
        }.Bind(BackgroundColorProperty, nameof(CardDisplay.Priority), converter: new PriorityColorConverter(text: false));
        var date = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation }
            .Bind(Label.TextProperty, nameof(CardDisplay.DateText))
            .Bind(Label.TextColorProperty, nameof(CardDisplay.IsOverdue), converter: new OverdueColorConverter());
        var footer = new HorizontalStackLayout { Spacing = 10, Children = { pill, date } };

        return new Border
        {
            BackgroundColor = Palette.Card, Stroke = Palette.CardBorder, StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = 12,
            Content = new VerticalStackLayout { Spacing = 4, Children = { category, title, description, steps, footer } }
        }.Bind(SemanticProperties.DescriptionProperty, nameof(CardDisplay.AccessibleText));
    }
}
