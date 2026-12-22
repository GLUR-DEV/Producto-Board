using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using TaskBoard.Core;

namespace TaskBoard.Mobile;

/// <summary>
/// Live sync: keeps the connection to the PC open while the app is hidden, with a permanent notification.
/// The type is specialUse because dataSync is stopped after 6 hours a day and no other type describes this.
/// </summary>
[Service(Name = "com.glursolutions.taskboard.LiveSyncService", Exported = false, ForegroundServiceType = ForegroundService.TypeSpecialUse)]
[Property("android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE", Value = "Keeps the person's task board in step with their own PC over their private network.")]
public sealed class LiveSyncService : Service
{
    private SyncController? _sync;
    private Notifications? _notifications;
    private bool _offline;

    public static bool IsRunning { get; private set; }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var services = IPlatformApplication.Current!.Services;
        _notifications ??= services.GetRequiredService<Notifications>();
        try
        {
            var notification = _notifications.BuildLive(_offline);
            if (OperatingSystem.IsAndroidVersionAtLeast(34))
                StartForeground(Notifications.LiveId, notification, ForegroundService.TypeSpecialUse);
            else StartForeground(Notifications.LiveId, notification);
        }
        catch (Java.Lang.IllegalStateException) // Android restarted it at a time it may not start
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }
        IsRunning = true;
        if (_sync is null)
        {
            _sync = services.GetRequiredService<SyncController>();
            _sync.Changed += OnSyncChanged;
            var sync = _sync;
            _ = Task.Run(() => sync.SetLiveAsync(true));
        }
        return StartCommandResult.Sticky;
    }

    private void OnSyncChanged()
    {
        if (_sync is not { } sync || !IsRunning) return;
        // Trying again cannot help with these, so the loop has ended. SyncNotices tells the person.
        if (sync.Status is SyncStatus.Unauthorized or SyncStatus.UpdateRequired or SyncStatus.TooLarge)
        {
            StopSelf();
            return;
        }
        if (sync.Status == SyncStatus.Syncing) return;
        bool offline = sync.Status is SyncStatus.Offline or SyncStatus.ServerStarting;
        if (offline == _offline) return;
        _offline = offline;
        _notifications?.UpdateLive(offline);
    }

    public override void OnDestroy()
    {
        IsRunning = false;
        if (_sync is { } sync)
        {
            sync.Changed -= OnSyncChanged;
            _sync = null;
            _ = Task.Run(() => sync.SetLiveAsync(false));
        }
        base.OnDestroy();
    }
}
