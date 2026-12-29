using Android.App;
using Android.Content;
using TaskBoard.Core;
using TaskBoard.Mobile.Services;

namespace TaskBoard.Mobile;

/// <summary>The app's notifications. Each kind has its own channel, so the person can silence one in Android's settings.</summary>
public sealed class Notifications : INotifier
{
    public const int LiveId = 1;
    private const int DailyId = 2, ProblemId = 3;
    private const string Daily = "daily", New = "new", Problem = "problem", Live = "live";
    private const string NewTag = "new", Runs = "run";
    private readonly Dictionary<int, (string Title, string Text, string Open)> _runs = []; // to swap their text when the phone is locked or unlocked

    private static Context Context => Android.App.Application.Context;
    private readonly NotificationManager _manager = (NotificationManager)Context.GetSystemService(Context.NotificationService)!;

    public Notifications()
    {
        void Channel(string id, string name, NotificationImportance importance) =>
            _manager.CreateNotificationChannel(new NotificationChannel(id, name, importance));
        Channel(Daily, "Daily tasks added", NotificationImportance.Default);
        Channel(New, "New cards from the PC", NotificationImportance.Default);
        Channel(Problem, "Sync problems", NotificationImportance.Default);
        Channel(Runs, "Prompts that ran on the PC", NotificationImportance.High);
        Channel(Live, "Live sync is running", NotificationImportance.Low);
    }

    public bool Allowed => _manager.AreNotificationsEnabled();

    // The PC replaces the old daily copies, so a new notification replaces the old one too
    public void ShowDaily(string title, string text) => _manager.Notify(DailyId, Build(Daily, title, text));

    // Each is kept, so cards from an earlier sync are not lost from view
    public void ShowNewCards(string title, string text) =>
        _manager.Notify(NewTag, (int)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() & int.MaxValue), Build(New, title, text));

    public void ShowProblem(string title, string text, bool pairAgain) =>
        _manager.Notify(ProblemId, Build(Problem, title, text, pairAgain));

    public void ShowRun(Guid step, string title, string text, string open)
    {
        int id = step.GetHashCode();
        lock (_runs) _runs[id] = (title, text, open);
        _manager.Notify(Runs, id, BuildRun(title, text, open, LockScreen.Hides(), again: false));
    }

    /// <summary>The phone was locked or unlocked. On the lock screen only the result is shown.</summary>
    /// <param name="off">The screen went off, so it is about to be locked.</param>
    public void Relock(bool off)
    {
        bool hide = LockScreen.Hides(off);
        foreach (var shown in _manager.GetActiveNotifications() ?? [])
        {
            if (shown.Tag != Runs) continue;
            (string Title, string Text, string Open) run;
            lock (_runs)
                if (!_runs.TryGetValue(shown.Id, out run)) continue;
            _manager.Notify(Runs, shown.Id, BuildRun(run.Title, run.Text, run.Open, hide, again: true));
        }
    }

    private static Notification BuildRun(string title, string text, string open, bool hide, bool again)
    {
        Notification.Builder Start(string shown) => Builder(Runs, title, shown, open).SetOnlyAlertOnce(again);
        var hidden = Start("Unlock and open it to see more.").SetVisibility(NotificationVisibility.Public).Build();
        return hide ? hidden : Start(text).SetVisibility(NotificationVisibility.Private).SetPublicVersion(hidden).Build();
    }

    public void ClearProblem() => _manager.Cancel(ProblemId);

    /// <summary>All except the live sync one, which belongs to its service.</summary>
    public void ClearAll()
    {
        _manager.Cancel(DailyId);
        _manager.Cancel(ProblemId);
        foreach (var shown in _manager.GetActiveNotifications() ?? [])
            if (shown.Tag == NewTag) _manager.Cancel(shown.Tag, shown.Id);
    }

    /// <param name="step">The step that runs on the PC, or null.</param>
    /// <param name="off">The screen went off.</param>
    public Notification BuildLive(bool offline, string? step, bool off = false)
    {
        Notification.Builder Start(string title, string text) => Builder(Live, title, text).SetAutoCancel(false).SetOngoing(true).SetOnlyAlertOnce(true);
        const string trying = "The PC can't be reached. Trying again.";
        if (step is null) return Start("Live sync is on", offline ? trying : "Changes on your PC and this phone sync as they happen.").Build();
        var hidden = Start("Waiting for a prompt on your PC", offline ? trying : "").SetVisibility(NotificationVisibility.Public).Build();
        return LockScreen.Hides(off) ? hidden : Start("Waiting for a prompt on your PC", offline ? $"{step}\n{trying}" : step)
            .SetVisibility(NotificationVisibility.Private).SetPublicVersion(hidden).Build();
    }

    public void UpdateLive(bool offline, string? step, bool off) => _manager.Notify(LiveId, BuildLive(offline, step, off));

    private static Notification Build(string channel, string title, string text, bool settings = false) =>
        Builder(channel, title, text, settings ? PairLinkInbox.OpenSettings : null).Build();

    private static Notification.Builder Builder(string channel, string title, string text, string? link = null)
    {
        var open = new Intent(Context, typeof(MainActivity)).SetAction(Intent.ActionMain)
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        if (link is not null) open.SetData(Android.Net.Uri.Parse(link));
        var tap = PendingIntent.GetActivity(Context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        return new Notification.Builder(Context, channel)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetStyle(new Notification.BigTextStyle().BigText(text))
            .SetSmallIcon(Resource.Drawable.ic_notify)
            .SetContentIntent(tap)
            .SetAutoCancel(true);
    }
}

internal static class LockScreen
{
    /// <summary>
    /// The phone is locked and would show private text all the same. Android hides it by itself only if the person chose that
    /// for the whole phone.
    /// </summary>
    /// <param name="off">The screen went off, so count it as locked already.</param>
    public static bool Hides(bool off = false)
    {
        var context = Android.App.Application.Context;
        var guard = (KeyguardManager)context.GetSystemService(Context.KeyguardService)!;
        if (!guard.IsDeviceSecure || !(off || guard.IsKeyguardLocked)) return false;
        try { return Android.Provider.Settings.Secure.GetInt(context.ContentResolver, "lock_screen_allow_private_notifications", 1) != 0; }
        catch (Java.Lang.SecurityException) { return true; } // not told, so assume that it would be seen
    }
}

/// <summary>Keeps what a prompt is about off the lock screen, as far as Android lets the app hear about it.</summary>
public sealed class LockReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (IPlatformApplication.Current?.Services is not { } services) return;
        bool off = intent?.Action == Intent.ActionScreenOff;
        services.GetRequiredService<Notifications>().Relock(off);
        LiveSyncService.Current?.Show(off);
    }
}
