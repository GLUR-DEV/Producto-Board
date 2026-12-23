using Android.App;
using Android.Content;
using TaskBoard.Core;

namespace TaskBoard.Mobile;

/// <summary>Starts live sync and the medication reminders again after the phone restarts or the app is updated. Both remove what was planned.</summary>
[BroadcastReceiver(Name = "com.glursolutions.taskboard.BootReceiver", Exported = false)]
[IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced })]
public sealed class BootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (IPlatformApplication.Current?.Services is not { } services) return;
        var pending = GoAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                services.GetRequiredService<MedReminders>().Run(restarted: true); // first, as someone may be waiting for it
                services.GetRequiredService<PhoneBoard>().Flush();
            }
            catch (Exception ex) { Android.Util.Log.Warn("TaskBoard", $"Medication start-up failed: {ex.GetType().Name}"); }
            try { await services.GetRequiredService<BackgroundSync>().ApplyAsync(); }
            catch (Exception ex) { Android.Util.Log.Warn("TaskBoard", $"Start-up failed: {ex.GetType().Name}"); }
            finally { pending?.Finish(); }
        });
    }
}
