using Android.App;
using Android.Appwidget;
using Android.Content;
using TaskBoard.Core;

namespace TaskBoard.Mobile;

/// <summary>Redraws the home screen widgets when the board changes, when a sync ends a long silence, and when the day changes.</summary>
public sealed class WidgetUpdates
{
    private const int Delay = 300; // ms: several changes at once are drawn once

    private readonly object _gate = new();
    private readonly BoardStore _store;
    private readonly PhoneSettings _settings;
    private readonly Timer _timer;
    private volatile bool _shownStale;

    private static Context Context => Android.App.Application.Context;

    public WidgetUpdates(BoardStore store, SyncController sync, PhoneSettings settings)
    {
        (_store, _settings) = (store, settings);
        _timer = new Timer(_ => Draw());
        store.Changed += (_, _) => Refresh();
        sync.Changed += () =>
        {
            if (_shownStale != WidgetBoard.IsStale(settings.LastSync, DateTimeOffset.UtcNow)) Refresh();
        };
    }

    /// <summary>Draws the widgets soon, on another thread.</summary>
    public void Refresh() => _timer.Change(Delay, Timeout.Infinite);

    public WidgetBoard Read(CardStatus column) => WidgetBoard.From(_store.Snapshot(), column,
        DateOnly.FromDateTime(DateTime.Now), _settings.LastSync, DateTimeOffset.UtcNow);

    /// <summary>Draws all widgets now and plans the next time that they change by themselves. Not for the main thread.</summary>
    public void Draw()
    {
        try
        {
            lock (_gate)
            {
                if (AppWidgetManager.GetInstance(Context) is not { } manager) return; // a device without widgets
                int[] ids = manager.GetAppWidgetIds(new ComponentName(Context, Java.Lang.Class.FromType(typeof(BoardWidget)))) ?? [];
                TimeZoneInfo.ClearCachedData(); // .NET keeps the zone that the app started with
                Plan(ids.Length > 0);
                if (ids.Length == 0) return;
                _shownStale = WidgetBoard.IsStale(_settings.LastSync, DateTimeOffset.UtcNow);
                foreach (int id in ids) BoardWidget.Draw(Context, manager, id, Read);
            }
        }
        // On a timer thread an error would end the app
        catch (Exception ex) { Android.Util.Log.Warn("TaskBoard", $"Widget update failed: {ex.GetType().Name}"); }
    }

    private void Plan(bool any)
    {
        var alarms = (AlarmManager)Context.GetSystemService(Context.AlarmService)!;
        var tick = PendingIntent.GetBroadcast(Context, 0, new Intent(Context, typeof(BoardWidget)).SetAction(BoardWidget.RefreshAction),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        // Does not wake the phone: nobody sees the widget until it is woken
        if (any)
            alarms.SetWindow(AlarmType.Rtc, WidgetBoard.NextChange(DateTimeOffset.UtcNow, TimeZoneInfo.Local, _settings.LastSync).ToUnixTimeMilliseconds(),
                10 * 60_000, tick); // the shortest window that Android allows without exact alarms
        else alarms.Cancel(tick);
    }
}
