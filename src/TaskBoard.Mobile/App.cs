using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Mobile.Services;
using TaskBoard.Mobile.Views;

namespace TaskBoard.Mobile;

public sealed class App(NavigationPage root, SettingsPage settings, PhoneBoard board, PairingViewModel pairing,
    SyncController sync, BoardPageViewModel boardViewModel, DailyTasksViewModel dailyViewModel) : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(root);
        // In the foreground the app syncs on its own. Hidden, it saves at once and stops.
        window.Activated += (_, _) =>
        {
            boardViewModel.Refresh();
            sync.Start();
        };
        window.Stopped += (_, _) =>
        {
            boardViewModel.CancelPendingDelete(); // hidden during the undo time: the card stays
            dailyViewModel.CancelPendingDelete();
            board.Flush();
            sync.Stop();
        };
        _ = pairing.InitAsync();
        // A taskboard:// link fills in the pairing fields and shows Settings.
        PairLinkInbox.SetHandler(url => MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (!pairing.ApplyLink(url)) return;
            if (!root.Navigation.NavigationStack.Contains(settings)) await root.PushAsync(settings);
            else while (root.CurrentPage != settings) await root.PopAsync(); // the daily tasks may be on top
        }));
        return window;
    }
}
