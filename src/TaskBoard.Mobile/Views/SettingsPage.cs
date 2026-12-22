using CommunityToolkit.Maui.Markup;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The Settings tab: pairing and the Tailscale help. Schedule and categories come in later slices.</summary>
public sealed class SettingsPage : ContentPage
{
    private const string Help =
        "Sync only works while:\n" +
        "\u2022 This phone has Tailscale turned on, signed in to the same account as the PC.\n" +
        "\u2022 Task Board is running on the PC, with Sync switched on in File > Sync.\n" +
        "\u2022 The tailscale serve command shown in the PC's Sync window has been run.\n" +
        "If the PC can't be reached, the app keeps your changes and syncs when it can.";

    private readonly PairingViewModel _pairing;

    public SettingsPage(SettingsPageViewModel viewModel, PairingViewModel pairing)
    {
        _pairing = pairing;
        Title = "Settings";
        BindingContext = viewModel;
        BackgroundColor = Palette.Window;

        var scan = ActionButton("Scan QR code", Palette.Column);
        scan.Clicked += async (_, _) => await ScanAsync();
        var pair = ActionButton("Pair", Palette.Accent);
        pair.Clicked += async (_, _) => await _pairing.PairAsync();
        var unpair = ActionButton("Unpair", Palette.Column).Bind(IsVisibleProperty, nameof(PairingViewModel.IsPaired));
        unpair.Clicked += async (_, _) => await UnpairAsync();

        var pairingBox = new VerticalStackLayout
        {
            Spacing = 10,
            BindingContext = pairing,
            Children =
            {
                new Label { Text = "Pairing", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold },
                new Label { TextColor = Palette.TextMuted }.Bind(Label.TextProperty, nameof(PairingViewModel.PairedText)),
                Field("PC name, like pc.tail1234.ts.net", nameof(PairingViewModel.Host), Keyboard.Url),
                Field("Code, like 7M3Q9-4XK2B", nameof(PairingViewModel.Code), Keyboard.Text),
                Field("Name of this phone", nameof(PairingViewModel.DeviceName), Keyboard.Text),
                scan, pair, unpair,
                new Label { TextColor = Palette.TextMuted }.Bind(Label.TextProperty, nameof(PairingViewModel.Status))
            }
        };

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24,
                Spacing = 20,
                Children =
                {
                    new Label { TextColor = Palette.Text, FontSize = 18 }
                        .Bind(Label.TextProperty, nameof(SettingsPageViewModel.VersionText)),
                    new Label { TextColor = Palette.Error }
                        .Bind(Label.TextProperty, nameof(SettingsPageViewModel.Warning))
                        .Bind(IsVisibleProperty, nameof(SettingsPageViewModel.HasWarning)),
                    pairingBox,
                    new Label { Text = "Help with Tailscale", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold },
                    new Label { Text = Help, TextColor = Palette.TextMuted }
                }
            }
        };
    }

    private static Button ActionButton(string text, Color fill)
    {
        var button = new Button { Text = text, BackgroundColor = fill, TextColor = Palette.Text };
        button.SetBinding(IsEnabledProperty, nameof(PairingViewModel.CanEdit));
        return button;
    }

    private static Entry Field(string placeholder, string path, Keyboard keyboard) =>
        new Entry
        {
            Placeholder = placeholder, Keyboard = keyboard, TextColor = Palette.Text,
            PlaceholderColor = Palette.TextMuted, BackgroundColor = Palette.Field
        }.Bind(Entry.TextProperty, path);

    private async Task ScanAsync()
    {
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
        {
            _pairing.Report("The camera is needed to scan. You can type the PC name and code instead.");
            return;
        }
        var page = new ScanPage();
        await Navigation.PushModalAsync(page);
        string? text = await page.Result;
        if (Navigation.ModalStack.Contains(page)) await Navigation.PopModalAsync();
        if (text is not null) _pairing.ApplyLink(text);
    }

    private async Task UnpairAsync()
    {
        if (await DisplayAlertAsync("Unpair this phone?", "The board on this phone is kept. You can pair again at any time.",
                "Unpair", "Cancel"))
            await _pairing.UnpairAsync();
    }
}
