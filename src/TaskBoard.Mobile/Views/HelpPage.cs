using TaskBoard.Core;

namespace TaskBoard.Mobile.Views;

/// <summary>Opened from the Offline chip: why the PC can't be reached and what to check.</summary>
public sealed class HelpPage : ContentPage
{
    public HelpPage()
    {
        Title = "Can't reach the PC";
        BackgroundColor = Palette.Window;
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24, Spacing = 16,
                Children =
                {
                    new Label { Text = "Offline", TextColor = Palette.Text, FontSize = 20, FontAttributes = FontAttributes.Bold },
                    new Label { Text = "Your cards are safe on this phone. Changes you make now are sent to the PC when it can be reached.", TextColor = Palette.TextMuted },
                    new Label { Text = HelpText.Tailscale, TextColor = Palette.TextMuted }
                }
            }
        };
    }
}
