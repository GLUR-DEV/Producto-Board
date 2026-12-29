using Android.App.Job;
using Android.Content;
using Android.OS;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile;

/// <summary>
/// Starts and stops the two kinds of background sync: the periodic job and the live sync service. While this phone waits for a
/// prompt on the PC, live sync is on whatever the settings say.
/// </summary>
public sealed class BackgroundSync : IBackgroundSync
{
    private const int JobId = 1;
    private const long Interval = 15 * 60 * 1000; // Android's minimum

    private readonly PhoneSettings _settings;
    private readonly ITokenStore _tokens;
    private readonly Notifications _notifications;
    private readonly PhoneBoard _board;
    private readonly SemaphoreSlim _gate = new(1);
    private string? _waitingFor;

    public BackgroundSync(PhoneSettings settings, ITokenStore tokens, Notifications notifications, PhoneBoard board)
    {
        (_settings, _tokens, _notifications, _board) = (settings, tokens, notifications, board);
        _waitingFor = WaitingFor;
        board.Store.Changed += (_, _) =>
        {
            string? now = WaitingFor;
            if (now == Interlocked.Exchange(ref _waitingFor, now)) return;
            _ = Task.Run(ApplyAsync);
        };
    }

    /// <summary>The step that this phone sent and that has not ended, or null.</summary>
    public string? WaitingFor => RunRules.WaitingFor(_board.Store.Snapshot(), DateTimeOffset.UtcNow);

    private static Context Context => Android.App.Application.Context;
    private static JobScheduler Jobs => (JobScheduler)Context.GetSystemService(Context.JobSchedulerService)!;

    public bool NotificationsAllowed => _notifications.Allowed;

    public bool BatteryExempt =>
        ((PowerManager)Context.GetSystemService(Context.PowerService)!).IsIgnoringBatteryOptimizations(Context.PackageName);

    public async Task AskNotificationsAsync()
    {
        // Before Android 13 there is nothing to ask
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) await Permissions.RequestAsync<Permissions.PostNotifications>();
    }

    public void AskBattery()
    {
        try
        {
            Context.StartActivity(new Intent(Android.Provider.Settings.ActionRequestIgnoreBatteryOptimizations,
                Android.Net.Uri.Parse("package:" + Context.PackageName)).AddFlags(ActivityFlags.NewTask));
        }
        catch (ActivityNotFoundException) { } // some phones leave this screen out: the note in Settings remains
    }

    public async Task ApplyAsync()
    {
        await _gate.WaitAsync();
        try { await ApplyOnceAsync(); }
        finally { _gate.Release(); }
    }

    private async Task ApplyOnceAsync()
    {
        bool paired = _settings.Host.Length > 0 && await _tokens.GetAsync() is not null, on = paired && _settings.BackgroundSync;
        if (!on) StopPeriodic();
        else if (Jobs.GetPendingJob(JobId) is null) // scheduling again would restart its 15 minutes
        {
            var job = new JobInfo.Builder(JobId, new ComponentName(Context, Java.Lang.Class.FromType(typeof(SyncJob))));
            job.SetPeriodic(Interval);
            job.SetRequiredNetworkType(NetworkType.Any);
            job.SetPersisted(true); // survives a restart of the phone
            Jobs.Schedule(job.Build()!);
        }

        var live = new Intent(Context, typeof(LiveSyncService));
        if (on && _settings.LiveSync || paired && WaitingFor is not null)
        {
            if (LiveSyncService.Current is { } running) { running.ShowIfChanged(); return; }
            try { Context.StartForegroundService(live); }
            // Not allowed from the background without the battery exemption: the next opening of the app starts it
            catch (Java.Lang.IllegalStateException) { }
        }
        // One that is still starting asks again itself, because Android ends an app that stops it at that moment
        else if (LiveSyncService.Current is not null) Context.StopService(live);
    }

    /// <summary>The PC no longer accepts this phone. Pairing again calls ApplyAsync, which starts it again.</summary>
    public void StopPeriodic() => Jobs.Cancel(JobId);
}
