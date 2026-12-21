using CommunityToolkit.Maui.Markup;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The Board tab. Only a card count in 1.1.1; the three columns arrive in 1.1.3.</summary>
public sealed class BoardPage : ContentPage
{
    public BoardPage(BoardPageViewModel viewModel)
    {
        Title = "Board";
        BindingContext = viewModel;
        BackgroundColor = Palette.Window;
        Content = new VerticalStackLayout
        {
            Padding = 24,
            Children =
            {
                new Label { TextColor = Palette.Text, FontSize = 18 }
                    .Bind(Label.TextProperty, nameof(BoardPageViewModel.Summary))
                    .SemanticDescription("Number of cards on the board")
            }
        };
    }
}
