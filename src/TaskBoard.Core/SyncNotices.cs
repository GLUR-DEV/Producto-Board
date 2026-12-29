namespace TaskBoard.Core;

/// <summary>Shows and removes the phone's notifications.</summary>
public interface INotifier
{
    void ShowDaily(string title, string text);
    void ShowNewCards(string title, string text);
    /// <param name="pairAgain">Tapping it should open the pairing screen.</param>
    void ShowProblem(string title, string text, bool pairAgain);
    /// <summary>An autorun that this phone sent has ended.</summary>
    /// <param name="open">The address that opens its step.</param>
    void ShowRun(Guid step, string title, string text, string open);
    void ClearProblem();
    void ClearAll();
}

/// <summary>
/// Decides what the person is told while the app is hidden: daily cards added, other new cards from the PC,
/// and sync problems. Those are not shown while the app is open, because the board and status chip show it.
/// The end of an autorun is always told, because the person waits for it.
/// </summary>
public sealed class SyncNotices : IDisposable
{
    /// <summary>A PC that is off overnight is normal, so being out of reach is only reported after this long.</summary>
    public static readonly TimeSpan OfflineLimit = TimeSpan.FromHours(24);

    private readonly object _gate = new();
    private readonly BoardStore _store;
    private readonly SyncController _sync;
    private readonly PhoneSettings _settings;
    private readonly INotifier _notifier;
    private readonly TimeProvider _time;
    private readonly HashSet<Guid> _known;
    private readonly HashSet<(Guid, DateTimeOffset)> _ended; // not by stamp, which also changes when the PC deals with a late Stop
    private volatile bool _visible;

    public SyncNotices(BoardStore store, SyncController sync, PhoneSettings settings, INotifier notifier, TimeProvider? time = null)
    {
        (_store, _sync, _settings, _notifier, _time) = (store, sync, settings, notifier, time ?? TimeProvider.System);
        _known = store.Snapshot().Cards.Select(c => c.Id).ToHashSet();
        _ended = store.Runs().Where(r => r.HasEnded).Select(r => (r.StepId, r.Since)).ToHashSet();
        store.Changed += OnStoreChanged;
        sync.Changed += OnSyncChanged;
    }

    private bool MayShow => !_visible && _settings.BackgroundSync;

    /// <summary>Opening the app also removes what is showing.</summary>
    public void SetVisible(bool visible)
    {
        _visible = visible;
        if (visible) _notifier.ClearAll();
    }

    // ---- New cards ----------------------------------------------------------

    /// <summary>The live cards that were not known before, split into daily copies and others.</summary>
    public static (List<CardRecord> Daily, List<CardRecord> Other) Classify(IReadOnlySet<Guid> known, IEnumerable<CardRecord> now)
    {
        var added = now.Where(c => c.Deleted is null && !known.Contains(c.Id)).ToList();
        return (added.FindAll(c => c.DailySourceId is not null), added.FindAll(c => c.DailySourceId is null));
    }

    private void OnStoreChanged(bool remote, long version)
    {
        List<CardRecord> daily, other;
        List<RunRecord> ended;
        var board = _store.Snapshot();
        lock (_gate)
        {
            var cards = board.Cards;
            ended = board.Runs.Where(r => r.HasEnded && _ended.Add((r.StepId, r.Since))).ToList();
            (daily, other) = Classify(_known, cards);
            _known.UnionWith(cards.Select(c => c.Id));
        }
        if (!remote) return;
        foreach (var run in ended.Where(r => r.IsNews && r.Device == board.DeviceId))
            if (board.Cards.Find(c => c.Id == run.CardId) is { } card && card.Steps.Find(s => s.Id == run.StepId) is { } step)
                _notifier.ShowRun(step.Id, RunRules.NoticeTitle(run), RunRules.NoticeText(run, step.Text),
                    new WidgetLink(card.Status, card.Id, Step: step.Id).ToString());
        if (!MayShow) return;
        if (daily.Count > 0)
            _notifier.ShowDaily(daily.Count == 1 ? "Daily task added to TODO" : $"{daily.Count} daily tasks added to TODO", Titles(daily));
        if (other.Count > 0)
            _notifier.ShowNewCards(other.Count == 1 ? "New card from your PC" : $"{other.Count} new cards from your PC", Titles(other));
    }

    private static string Titles(List<CardRecord> cards) =>
        string.Join(", ", cards.Take(5).Select(c => c.Title)) + (cards.Count > 5 ? $" and {cards.Count - 5} more" : "");

    // ---- Problems -----------------------------------------------------------

    private void OnSyncChanged()
    {
        if (!_sync.IsPaired) return;
        var status = _sync.Status;
        if (status == SyncStatus.Syncing || (status == SyncStatus.Idle && !_sync.HasSynced)) return;
        lock (_gate)
        {
            if (status == SyncStatus.Idle)
            {
                if (_settings.FailingSince is null && _settings.ToldAbout is null) return;
                (_settings.FailingSince, _settings.ToldAbout) = (null, null);
                Save();
                _notifier.ClearProblem();
                return;
            }

            bool unreachable = status is SyncStatus.Offline or SyncStatus.ServerStarting;
            if (unreachable)
            {
                if (_settings.FailingSince is null)
                {
                    _settings.FailingSince = _time.GetUtcNow();
                    Save();
                }
                // One of the other problems is still open: do not add a second notification about it
                if (_settings.ToldAbout is not null || _time.GetUtcNow() - _settings.FailingSince < OfflineLimit) return;
                status = SyncStatus.Offline;
            }
            if (!MayShow || _settings.ToldAbout == status) return;

            _settings.ToldAbout = status;
            Save();
            var (title, text) = status switch
            {
                SyncStatus.Unauthorized => ("Pair this phone again", "The PC no longer accepts this phone, so syncing has stopped."),
                SyncStatus.Offline => ("Not synced for a day",
                    "The PC can't be reached. Check Tailscale, and that Task Board is running on the PC with Sync on."),
                _ => ("Sync has stopped", _sync.Chip.Message ?? "Open Task Board for details.")
            };
            _notifier.ShowProblem(title, text, status == SyncStatus.Unauthorized);
        }
    }

    /// <summary>Failing to remember this only risks telling the person twice.</summary>
    private void Save()
    {
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        _store.Changed -= OnStoreChanged;
        _sync.Changed -= OnSyncChanged;
    }
}
