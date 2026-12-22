using Android.App.Job;
using Android.Content;
using Android.OS;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile;

/// <summary>Starts and stops the two kinds of background sync: the periodic job and the live sync service.</summary>
public sealed class BackgroundSync(PhoneSettings settings, ITokenStore tokens, Notifications notifications) : IBackgroundSync
{
    private const int JobId = 1;
    private const long Interval = 15 * 60 * 1000; // Android's minimum

    private static Context Context => Android.App.Application.Context;
    private static JobScheduler Jobs => (JobScheduler)Context.GetSystemService(Context.JobSchedulerService)!;

    public bool NotificationsAllowed => notifications.Allowed;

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
        bool on = settings.BackgroundSync && settings.Host.Length > 0 && await tokens.GetAsync() is not null;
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
        if (on && settings.LiveSync)
        {
            if (LiveSyncService.IsRunning) return;
            try { Context.StartForegroundService(live); }
            // Not allowed from the background without the battery exemption: the next opening of the app starts it
            catch (Java.Lang.IllegalStateException) { }
        }
        else Context.StopService(live);
    }

    /// <summary>The PC no longer accepts this phone. Pairing again calls ApplyAsync, which starts it again.</summary>
    public void StopPeriodic() => Jobs.Cancel(JobId);
}
