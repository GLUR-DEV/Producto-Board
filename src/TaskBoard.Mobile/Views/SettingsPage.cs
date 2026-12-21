using CommunityToolkit.Maui.Markup;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The Settings tab. Pairing, schedule and the rest are added in later slices.</summary>
public sealed class SettingsPage : ContentPage
{
    public SettingsPage(SettingsPageViewModel viewModel)
    {
        Title = "Settings";
        BindingContext = viewModel;
        BackgroundColor = Palette.Window;
        Content = new VerticalStackLayout
        {
            Padding = 24,
            Spacing = 12,
            Children =
            {
                new Label { TextColor = Palette.Text, FontSize = 18 }
                    .Bind(Label.TextProperty, nameof(SettingsPageViewModel.VersionText)),
                new Label { TextColor = Palette.TextMuted }
                    .Bind(Label.TextProperty, nameof(SettingsPageViewModel.PairingText)),
                new Label { TextColor = Palette.Error }
                    .Bind(Label.TextProperty, nameof(SettingsPageViewModel.Warning))
                    .Bind(IsVisibleProperty, nameof(SettingsPageViewModel.HasWarning))
            }
        };
    }
}
