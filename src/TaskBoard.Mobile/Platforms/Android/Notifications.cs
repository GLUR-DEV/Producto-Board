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
    private const string NewTag = "new";

    private static Context Context => Android.App.Application.Context;
    private readonly NotificationManager _manager = (NotificationManager)Context.GetSystemService(Context.NotificationService)!;

    public Notifications()
    {
        void Channel(string id, string name, NotificationImportance importance) =>
            _manager.CreateNotificationChannel(new NotificationChannel(id, name, importance));
        Channel(Daily, "Daily tasks added", NotificationImportance.Default);
        Channel(New, "New cards from the PC", NotificationImportance.Default);
        Channel(Problem, "Sync problems", NotificationImportance.Default);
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

    public void ClearProblem() => _manager.Cancel(ProblemId);

    /// <summary>All except the live sync one, which belongs to its service.</summary>
    public void ClearAll()
    {
        _manager.Cancel(DailyId);
        _manager.Cancel(ProblemId);
        foreach (var shown in _manager.GetActiveNotifications() ?? [])
            if (shown.Tag == NewTag) _manager.Cancel(shown.Tag, shown.Id);
    }

    public Notification BuildLive(bool offline) => Build(Live, "Live sync is on",
        offline ? "The PC can't be reached. Trying again." : "Changes on your PC and this phone sync as they happen.", ongoing: true);

    public void UpdateLive(bool offline) => _manager.Notify(LiveId, BuildLive(offline));

    private static Notification Build(string channel, string title, string text, bool settings = false, bool ongoing = false)
    {
        var open = new Intent(Context, typeof(MainActivity)).SetAction(Intent.ActionMain)
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        if (settings) open.SetData(Android.Net.Uri.Parse(PairLinkInbox.OpenSettings));
        var tap = PendingIntent.GetActivity(Context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        return new Notification.Builder(Context, channel)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetStyle(new Notification.BigTextStyle().BigText(text))
            .SetSmallIcon(channel == Problem ? Android.Resource.Drawable.StatNotifyError : Android.Resource.Drawable.StatNotifySync)
            .SetContentIntent(tap)
            .SetAutoCancel(!ongoing)
            .SetOngoing(ongoing)
            .SetOnlyAlertOnce(ongoing)
            .Build();
    }
}
