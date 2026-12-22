using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Mobile.Services;
using TaskBoard.Mobile.Views;

namespace TaskBoard.Mobile;

/// <summary>
/// Android also starts this for background sync, when there is no window. So the screens and their view models
/// are only made in CreateWindow, and the pages anew for each window, because live sync can outlast one.
/// </summary>
public sealed class App(IServiceProvider services, PhoneBoard board, SyncController sync, SyncNotices notices,
    IBackgroundSync background) : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var scope = services.CreateScope();
        var root = scope.ServiceProvider.GetRequiredService<NavigationPage>();
        var settings = scope.ServiceProvider.GetRequiredService<SettingsPage>();
        var boardViewModel = services.GetRequiredService<BoardPageViewModel>();
        var dailyViewModel = services.GetRequiredService<DailyTasksViewModel>();
        var backgroundViewModel = services.GetRequiredService<BackgroundSyncViewModel>();
        var pairing = services.GetRequiredService<PairingViewModel>();

        var window = new Window(root);
        // In the foreground the app syncs on its own. Hidden, it saves at once and stops, unless live sync is on.
        window.Activated += async (_, _) =>
        {
            notices.SetVisible(true);
            boardViewModel.Refresh();
            backgroundViewModel.Refresh();
            await sync.StartAsync();
            await background.ApplyAsync(); // brings back what Android may have ended
        };
        window.Stopped += (_, _) =>
        {
            boardViewModel.CancelPendingDelete(); // hidden during the undo time: the card stays
            dailyViewModel.CancelPendingDelete();
            board.Flush();
            sync.Stop();
            notices.SetVisible(false);
        };
        window.Destroying += (_, _) => scope.Dispose();
        _ = pairing.InitAsync();
        // A taskboard:// link fills in the pairing fields and shows Settings. A notification may only open Settings.
        PairLinkInbox.SetHandler(url => MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (url != PairLinkInbox.OpenSettings && !pairing.ApplyLink(url)) return;
            if (!root.Navigation.NavigationStack.Contains(settings)) await root.PushAsync(settings);
            else while (root.CurrentPage != settings) await root.PopAsync(); // the daily tasks may be on top
        }));
        return window;
    }
}
