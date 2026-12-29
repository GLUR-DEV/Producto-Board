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
    IBackgroundSync background, MedReminders reminders, WidgetUpdates widgets) : Microsoft.Maui.Controls.Application
{
    // Made with the app, so that the home screen widgets follow the board from the start
    private readonly WidgetUpdates _widgets = widgets;

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var scope = services.CreateScope();
        var root = scope.ServiceProvider.GetRequiredService<NavigationPage>();
        var settings = scope.ServiceProvider.GetRequiredService<SettingsPage>();
        var boardViewModel = services.GetRequiredService<BoardPageViewModel>();
        var dailyViewModel = services.GetRequiredService<DailyTasksViewModel>();
        var backgroundViewModel = services.GetRequiredService<BackgroundSyncViewModel>();
        var medsViewModel = services.GetRequiredService<MedsViewModel>();
        var pairing = services.GetRequiredService<PairingViewModel>();

        var window = new Window(root);
        // Doses become due while the app is just showing
        var clock = root.Dispatcher.CreateTimer();
        clock.Interval = TimeSpan.FromSeconds(15);
        clock.Tick += (_, _) => medsViewModel.Refresh();
        // In the foreground the app syncs on its own. Hidden, it saves at once and stops, unless live sync is on.
        window.Activated += async (_, _) =>
        {
            notices.SetVisible(true);
            boardViewModel.Refresh();
            backgroundViewModel.Refresh();
            TimeZoneInfo.ClearCachedData(); // the phone may have travelled
            reminders.Run(); // also plans them again after "Force stop", which removes the alarms
            medsViewModel.Refresh();
            _widgets.Refresh();
            clock.Start();
            await sync.StartAsync();
            await background.ApplyAsync(); // brings back what Android may have ended
        };
        window.Stopped += (_, _) =>
        {
            clock.Stop();
            boardViewModel.CancelPendingDelete(); // hidden during the undo time: the card stays
            dailyViewModel.CancelPendingDelete();
            board.Flush();
            sync.Stop();
            notices.SetVisible(false);
        };
        window.Destroying += (_, _) => scope.Dispose();
        _ = pairing.InitAsync();
        // A taskboard:// link fills in the pairing fields and shows Settings. A notification opens Settings or the medication,
        // and a widget opens the board.
        PairLinkInbox.SetHandler(url => MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (WidgetLink.Parse(url) is { } link)
            {
                await scope.ServiceProvider.GetRequiredService<BoardTabs>().OpenLinkAsync(link);
                return;
            }
            if (url == PairLinkInbox.OpenMeds)
            {
                // Not over an editor, which may hold unsaved changes
                if (root.Navigation.ModalStack.Count > 0) return;
                var meds = scope.ServiceProvider.GetRequiredService<MedsPage>();
                if (!root.Navigation.NavigationStack.Contains(meds)) await root.PushAsync(meds);
                else while (root.CurrentPage != meds) await root.PopAsync();
                medsViewModel.Seen(); // when it was showing already
                return;
            }
            if (url != PairLinkInbox.OpenSettings && !pairing.ApplyLink(url)) return;
            if (!root.Navigation.NavigationStack.Contains(settings)) await root.PushAsync(settings);
            else while (root.CurrentPage != settings) await root.PopAsync(); // the daily tasks may be on top
        }));
        return window;
    }
}
