using Microsoft.Maui.Controls.PlatformConfiguration;
using Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Mobile.Services;
using TaskBoard.Mobile.Views;

namespace TaskBoard.Mobile;

/// <summary>Board and Settings as tabs along the top, with swipe between pages.</summary>
public sealed class AppTabs : Microsoft.Maui.Controls.TabbedPage
{
    public AppTabs(BoardPage board, SettingsPage settings)
    {
        Children.Add(board);
        Children.Add(settings);
        BarBackgroundColor = Palette.Chrome;
        BarTextColor = Palette.Text;
        SelectedTabColor = Palette.Accent;
        UnselectedTabColor = Palette.TextMuted;
        On<Microsoft.Maui.Controls.PlatformConfiguration.Android>().SetToolbarPlacement(ToolbarPlacement.Top).SetIsSwipePagingEnabled(true);
    }
}

public sealed class App(AppTabs tabs, PhoneBoard board, PairingViewModel pairing) : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(tabs);
        // Save at once when the app is hidden, so nothing waits for the 500 ms timer.
        window.Stopped += (_, _) => board.Flush();
        _ = pairing.InitAsync();
        // A taskboard:// link fills in the pairing fields and shows Settings.
        PairLinkInbox.SetHandler(url => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (pairing.ApplyLink(url)) tabs.CurrentPage = tabs.Children[1];
        }));
        return window;
    }
}
