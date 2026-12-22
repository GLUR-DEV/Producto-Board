using Android.App;
using Android.Content;

namespace TaskBoard.Mobile;

/// <summary>Starts live sync again after the phone restarts or the app is updated.</summary>
[BroadcastReceiver(Name = "com.glursolutions.taskboard.BootReceiver", Exported = false)]
[IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced })]
public sealed class BootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (IPlatformApplication.Current?.Services.GetService<BackgroundSync>() is not { } background) return;
        var pending = GoAsync();
        _ = Task.Run(async () =>
        {
            try { await background.ApplyAsync(); }
            catch (Exception ex) { Android.Util.Log.Warn("TaskBoard", $"Start-up failed: {ex.GetType().Name}"); }
            finally { pending?.Finish(); }
        });
    }
}
