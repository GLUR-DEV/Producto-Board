using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Mobile.Services;
using AndroidSettings = Android.Provider.Settings;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;

namespace TaskBoard.Mobile;

/// <summary>
/// The medication reminders on Android: the notifications, the alarms that wake the app, and what Android allows.
/// Opening the app does not remove these notifications; only an answer does.
/// </summary>
public sealed class MedNotifications : IMedNotifier, IMedSystem
{
    private const string Reminders = "med", MissedChannel = "med-missed", Notes = "med-notes";
    private const string DueTag = "med-due", LowTag = "med-low";
    private const int MissedId = 10, ZoneId = 11;
    private const string Hidden = "Medication reminder";

    private static Context Context => Android.App.Application.Context;
    private readonly NotificationManager _manager = (NotificationManager)Context.GetSystemService(Context.NotificationService)!;
    private readonly AlarmManager _alarms = (AlarmManager)Context.GetSystemService(Context.AlarmService)!;

    public MedNotifications()
    {
        var reminders = new NotificationChannel(Reminders, "Medication reminders", NotificationImportance.High);
        reminders.EnableVibration(true);
        reminders.SetVibrationPattern([0, 700, 300, 700, 300, 700]);
        _manager.CreateNotificationChannel(reminders);
        _manager.CreateNotificationChannel(new NotificationChannel(MissedChannel, "Missed medication", NotificationImportance.Low));
        _manager.CreateNotificationChannel(new NotificationChannel(Notes, "Medication refills and notes", NotificationImportance.Default));
    }

    // ---- Notifications ------------------------------------------------------

    public void ShowDue(MedNotice notice, bool alert)
    {
        // A quiet update must not bring back one that was swiped away. The next repeat does.
        if (!alert && !Showing(DueTag).Contains(notice.Id)) return;

        var builder = Start(Reminders, notice.Title, notice.Text)
            .SetCategory(Notification.CategoryReminder)
            .SetOngoing(true).SetAutoCancel(false).SetOnlyAlertOnce(!alert)
            .SetWhen(notice.Id * 60_000L).SetShowWhen(true);
        if (notice.Lines.Count > 0) builder.SetStyle(Lines(notice.Lines));
        if (notice.Look is { } look)
        {
            builder.SetColor(Color.ParseColor(MedLook.Hex(look.Color)));
            builder.SetLargeIcon(Picture(look.Color, look.Shape));
        }
        builder.AddAction(Button(notice.Keys.Count > 1 ? "Take all" : "Taken", MedReceiver.Taken, notice, 0));
        if (notice.CanLater) builder.AddAction(Button("Later", MedReceiver.Later, notice, 1));
        builder.AddAction(notice.Keys.Count > 1
            ? new Notification.Action.Builder(null, "Open", OpenMeds()).Build()
            : Button("Skip", MedReceiver.Skip, notice, 2));
        Post(DueTag, notice.Id, builder, quietCopy: b => b.SetCategory(Notification.CategoryReminder)
            .SetOngoing(true).SetAutoCancel(false).SetOnlyAlertOnce(!alert), Reminders, Hidden);
    }

    public void KeepDue(IReadOnlySet<int> ids)
    {
        foreach (int id in Showing(DueTag).Where(id => !ids.Contains(id))) _manager.Cancel(DueTag, id);
    }

    public void ShowMissed(string title, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            _manager.Cancel(MissedId);
            return;
        }
        var seen = MedReceiver.Intent(Context, MedReceiver.MissedSeen, 1);
        var builder = Start(MissedChannel, title, "You can still record it in the app.").SetOnlyAlertOnce(true).SetDeleteIntent(seen);
        if (lines.Count > 1) builder.SetStyle(Lines(lines));
        Post(null, MissedId, builder, b => b.SetOnlyAlertOnce(true).SetDeleteIntent(seen), MissedChannel, "Missed medication");
    }

    public void ShowLow(Guid med, string title, string text) =>
        Post(LowTag, med.GetHashCode(), Start(Notes, title, text), b => b, Notes, "Medication refill");

    public void ClearLow(Guid med) => _manager.Cancel(LowTag, med.GetHashCode());

    public void ShowZoneChanged(string title, string text) => _manager.Notify(ZoneId, Start(Notes, title, text).Build());

    private int[] Showing(string tag) =>
        (_manager.GetActiveNotifications() ?? []).Where(n => n.Tag == tag).Select(n => n.Id).ToArray();

    private static Notification.Builder Start(string channel, string title, string text) =>
        new Notification.Builder(Context, channel)
            .SetContentTitle(title).SetContentText(text)
            .SetStyle(new Notification.BigTextStyle().BigText(text))
            .SetSmallIcon(Resource.Drawable.ic_med)
            .SetContentIntent(OpenMeds())
            .SetAutoCancel(true)
            .SetVisibility(NotificationVisibility.Private);

    private static Notification.InboxStyle Lines(IReadOnlyList<string> lines)
    {
        var style = new Notification.InboxStyle();
        foreach (string line in lines.Take(7)) style.AddLine(line); // Android shows no more
        if (lines.Count > 7) style.SetSummaryText($"and {lines.Count - 7} more");
        return style;
    }

    /// <summary>
    /// Names stay off the lock screen. Android hides them by itself only if the person chose that for the whole phone.
    /// Otherwise the copy without names is shown while the phone is locked, and replaced as soon as it is unlocked.
    /// </summary>
    private void Post(string? tag, int id, Notification.Builder builder, Func<Notification.Builder, Notification.Builder> quietCopy,
        string channel, string hiddenTitle)
    {
        var hidden = quietCopy(Start(channel, hiddenTitle, "Unlock and open it to see more.")).SetVisibility(NotificationVisibility.Public).Build();
        var guard = (KeyguardManager)Context.GetSystemService(Context.KeyguardService)!;
        bool hide = guard is { IsKeyguardLocked: true, IsDeviceSecure: true } && ShowsPrivateWhenLocked();
        _manager.Notify(tag, id, hide ? hidden : builder.SetPublicVersion(hidden).Build());
    }

    private static bool ShowsPrivateWhenLocked()
    {
        try { return AndroidSettings.Secure.GetInt(Context.ContentResolver, "lock_screen_allow_private_notifications", 1) != 0; }
        catch (Java.Lang.SecurityException) { return true; } // not told, so assume that names would be seen
    }

    private static Notification.Action Button(string text, string action, MedNotice notice, int number) =>
        new Notification.Action.Builder(null, text, MedReceiver.Intent(Context, action, notice.Id * 4 + number, notice.Keys)).Build();

    private static PendingIntent OpenMeds()
    {
        var open = new Intent(Context, typeof(MainActivity)).SetAction(Intent.ActionMain)
            .SetData(Android.Net.Uri.Parse(PairLinkInbox.OpenMeds))
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        return PendingIntent.GetActivity(Context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private static Bitmap Picture(int color, MedShape shape)
    {
        const int size = 144;
        var bitmap = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        using var paint = new Paint(PaintFlags.AntiAlias) { Color = Color.ParseColor(MedLook.Hex(color)) };
        using var path = AndroidX.Core.Graphics.PathParser.CreatePathFromPathData(MedLook.Path(shape))!;
        path.SetFillType(Android.Graphics.Path.FillType.EvenOdd!);
        canvas.Scale(size / 24f, size / 24f);
        canvas.DrawPath(path, paint);
        return bitmap;
    }

    // ---- Alarms -------------------------------------------------------------

    public void SetAlarms(DateTimeOffset? reminder, DateTimeOffset? upkeep)
    {
        var wake = MedReceiver.Intent(Context, MedReceiver.Alarm, 2);
        if (reminder is not { } at) _alarms.Cancel(wake);
        // The alarm clock kind is the only one that Android never delays, however long the phone has been asleep
        else if (!Exact(() => _alarms.SetAlarmClock(new AlarmManager.AlarmClockInfo(Milliseconds(at), OpenMeds()), wake)))
            _alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, Milliseconds(at), wake);

        var tidy = MedReceiver.Intent(Context, MedReceiver.Upkeep, 3);
        if (upkeep is not { } then) _alarms.Cancel(tidy);
        else if (!Exact(() => _alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, Milliseconds(then), tidy)))
            _alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, Milliseconds(then), tidy);
    }

    /// <summary>Rounded up, because an alarm that is a moment early finds nothing to do.</summary>
    private static long Milliseconds(DateTimeOffset at) => at.AddTicks(TimeSpan.TicksPerMillisecond - 1).ToUnixTimeMilliseconds();

    private bool Exact(Action set)
    {
        if (!ExactAllowed) return false;
        try { set(); }
        catch (Java.Lang.SecurityException) { return false; } // taken away at this very moment
        return true;
    }

    // ---- What Android allows ------------------------------------------------

    private bool ExactAllowed => !OperatingSystem.IsAndroidVersionAtLeast(31) || _alarms.CanScheduleExactAlarms();
    private bool ChannelOn => _manager.GetNotificationChannel(Reminders)?.Importance is not NotificationImportance.None;

    public MedProblem Problem => !_manager.AreNotificationsEnabled() || !ChannelOn ? MedProblem.Notifications
        : ExactAllowed ? MedProblem.None : MedProblem.ExactAlarms;

    public async Task AskAsync()
    {
        // Before Android 13 there is nothing to ask
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) await Permissions.RequestAsync<Permissions.PostNotifications>();
    }

    public void Fix(MedProblem problem)
    {
        Intent? screen = null;
        if (problem == MedProblem.ExactAlarms && OperatingSystem.IsAndroidVersionAtLeast(31))
            screen = new Intent(AndroidSettings.ActionRequestScheduleExactAlarm, Android.Net.Uri.Parse("package:" + Context.PackageName));
        else if (problem == MedProblem.Notifications && _manager.AreNotificationsEnabled())
            screen = new Intent(AndroidSettings.ActionChannelNotificationSettings).PutExtra(AndroidSettings.ExtraChannelId, Reminders);
        else if (problem == MedProblem.Notifications) screen = new Intent(AndroidSettings.ActionAppNotificationSettings);
        if (screen is null) return;
        screen.PutExtra(AndroidSettings.ExtraAppPackage, Context.PackageName).AddFlags(ActivityFlags.NewTask);
        try { Context.StartActivity(screen); }
        catch (ActivityNotFoundException) { } // some phones leave a screen out: the warning remains
    }
}
