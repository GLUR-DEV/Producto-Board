using CommunityToolkit.Maui.Markup;
using Microsoft.Maui.Controls.Shapes;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>One column (TODO, DOING or DONE): the status chip over a pull-to-refresh list of cards.</summary>
public sealed class ColumnPage : ContentPage
{
    public ColumnPage(BoardPageViewModel viewModel, string itemsPath, string titlePath, Func<Task> chipTapped)
    {
        BindingContext = viewModel;
        BackgroundColor = Palette.Window;
        this.Bind(TitleProperty, titlePath);

        var chipLabel = new Label { TextColor = Colors.White, FontSize = 13 }
            .Bind(Label.TextProperty, $"{nameof(BoardPageViewModel.Chip)}.{nameof(StatusChip.Text)}")
            .SemanticDescription("Sync status. Tap for help.");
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
            Margin = new Thickness(16, 0)
        }.Bind(ItemsView.ItemsSourceProperty, itemsPath);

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

        var grid = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        grid.Add(chip, 0, 0);
        grid.Add(body, 0, 1);
        Content = grid;
    }

    private static View CardTemplate()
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
            Padding = 12, Margin = new Thickness(0, 0, 0, 10),
            Content = new VerticalStackLayout { Spacing = 4, Children = { category, title, description, footer } }
        }.Bind(SemanticProperties.DescriptionProperty, nameof(CardDisplay.AccessibleText));
    }
}
