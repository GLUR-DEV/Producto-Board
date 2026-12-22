using Android.App;
using Android.App.Job;
using TaskBoard.Core;

namespace TaskBoard.Mobile;

/// <summary>One sync, run by Android about every 15 minutes. The app's screens need not exist.</summary>
[Service(Name = "com.glursolutions.taskboard.SyncJob", Permission = "android.permission.BIND_JOB_SERVICE", Exported = false)]
public sealed class SyncJob : JobService
{
    private CancellationTokenSource? _stop;

    public override bool OnStartJob(JobParameters? job)
    {
        _stop = new CancellationTokenSource();
        _ = RunAsync(job, _stop.Token);
        return true; // still working
    }

    private async Task RunAsync(JobParameters? job, CancellationToken stop)
    {
        try
        {
            var services = IPlatformApplication.Current!.Services;
            var sync = services.GetRequiredService<SyncController>();
            var background = services.GetRequiredService<BackgroundSync>();
            var status = await Task.Run(() => sync.SyncNowAsync(stop), stop);
            if (status == SyncStatus.Unauthorized && sync.IsPaired) background.StopPeriodic();
            else if (status == SyncStatus.Idle) await background.ApplyAsync(); // brings live sync back if Android ended it
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Android.Util.Log.Warn("TaskBoard", $"Background sync failed: {ex.GetType().Name}"); }
        finally { JobFinished(job, false); }
    }

    /// <summary>Android wants the job to end now. The next one comes at its usual time.</summary>
    public override bool OnStopJob(JobParameters? job)
    {
        _stop?.Cancel();
        return false;
    }
}
