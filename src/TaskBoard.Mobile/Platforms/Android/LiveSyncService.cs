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
    private BackgroundSync? _background;
    private Timer? _check;
    private bool _offline;
    private string? _shown; // the step in the notification

    /// <summary>Null when it does not run.</summary>
    public static LiveSyncService? Current { get; private set; }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var services = IPlatformApplication.Current!.Services;
        _notifications ??= services.GetRequiredService<Notifications>();
        _background ??= services.GetRequiredService<BackgroundSync>();
        try
        {
            var notification = _notifications.BuildLive(_offline, _shown = _background.WaitingFor);
            if (OperatingSystem.IsAndroidVersionAtLeast(34))
                StartForeground(Notifications.LiveId, notification, ForegroundService.TypeSpecialUse);
            else StartForeground(Notifications.LiveId, notification);
        }
        catch (Java.Lang.IllegalStateException) // Android restarted it at a time it may not start
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }
        Current = this;
        if (_sync is null)
        {
            _sync = services.GetRequiredService<SyncController>();
            _sync.Changed += OnSyncChanged;
            var sync = _sync;
            _ = Task.Run(() => sync.SetLiveAsync(true));
            // The prompt can have ended already, and one that never ends must not keep this going
            var background = _background;
            _check = new Timer(_ => _ = background.ApplyAsync(), null, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(5));
        }
        return StartCommandResult.Sticky;
    }

    /// <summary>Shows how it stands now.</summary>
    public void Show(bool off = false)
    {
        if (Current == this) _notifications?.UpdateLive(_offline, _shown = _background?.WaitingFor, off);
    }

    /// <summary>Leaves it alone otherwise, because the person may have swiped it away.</summary>
    public void ShowIfChanged()
    {
        if (_background?.WaitingFor != _shown) Show();
    }

    private void OnSyncChanged()
    {
        if (_sync is not { } sync || Current != this) return;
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
        Show();
    }

    public override void OnDestroy()
    {
        Current = null;
        _check?.Dispose();
        if (_sync is { } sync)
        {
            sync.Changed -= OnSyncChanged;
            _sync = null;
            _ = Task.Run(() => sync.SetLiveAsync(false));
        }
        base.OnDestroy();
    }
}
