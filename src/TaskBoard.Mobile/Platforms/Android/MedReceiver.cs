using Android.App;
using Android.Content;
using TaskBoard.Core;

namespace TaskBoard.Mobile;

/// <summary>Runs when a medication alarm goes off or a button on a reminder is pressed, also when the app is closed.</summary>
[BroadcastReceiver(Name = "com.glursolutions.taskboard.MedReceiver", Exported = false)]
public sealed class MedReceiver : BroadcastReceiver
{
    public const string Alarm = "alarm", Upkeep = "upkeep", Taken = "taken", Later = "later", Skip = "skip", MissedSeen = "missed-seen";
    private const string Keys = "keys";

    public static PendingIntent Intent(Context context, string action, int number, IReadOnlyList<DoseKey>? keys = null)
    {
        var intent = new Intent(context, typeof(MedReceiver)).SetAction(action).AddFlags(ActivityFlags.ReceiverForeground);
        if (keys is not null) intent.PutExtra(Keys, keys.Select(k => k.ToString()).ToArray());
        return PendingIntent.GetBroadcast(context, number, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    public override void OnReceive(Context? context, Intent? intent)
    {
        var keys = (intent?.GetStringArrayExtra(Keys) ?? []).Select(DoseKey.Parse).OfType<DoseKey>().ToList();
        string? action = intent?.Action;
        MedWork.Start(this, reminders =>
        {
            switch (action)
            {
                case Taken: reminders.Answer(keys, DoseState.Taken); break;
                case Skip: reminders.Answer(keys, DoseState.Skipped); break;
                case Later: reminders.Later(keys); break;
                case MissedSeen: reminders.MissedSeen(); break;
                default: reminders.Run(); break;
            }
        });
    }
}

/// <summary>The clock or the time zone changed, or exact alarms were allowed or forbidden: plan the reminders anew.</summary>
[BroadcastReceiver(Name = "com.glursolutions.taskboard.ClockReceiver", Exported = false)]
[IntentFilter(new[]
{
    Android.Content.Intent.ActionTimeChanged, Android.Content.Intent.ActionTimezoneChanged,
    "android.app.action.SCHEDULE_EXACT_ALARM_PERMISSION_STATE_CHANGED"
})]
public sealed class ClockReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        MedWork.Start(this, reminders => reminders.Run());
        IPlatformApplication.Current?.Services.GetRequiredService<WidgetUpdates>().Refresh(); // its dates depend on the day
    }
}

/// <summary>Swaps the reminder without names for the full one, as far as Android lets a waiting app hear about the unlocking.</summary>
public sealed class UnlockReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) => MedWork.Start(this, reminders => reminders.Run());
}

internal static class MedWork
{
    /// <summary>Does the work off the main thread, and saves before Android may end the app.</summary>
    public static void Start(BroadcastReceiver receiver, Action<MedReminders> work)
    {
        if (IPlatformApplication.Current?.Services is not { } services) return;
        var pending = receiver.GoAsync();
        _ = Task.Run(() =>
        {
            try
            {
                TimeZoneInfo.ClearCachedData(); // .NET keeps the zone that the app started with
                work(services.GetRequiredService<MedReminders>());
                services.GetRequiredService<PhoneBoard>().Flush();
            }
            catch (Exception ex) { Android.Util.Log.Warn("TaskBoard", $"Medication reminder failed: {ex.GetType().Name}"); }
            finally { pending?.Finish(); }
        });
    }
}
