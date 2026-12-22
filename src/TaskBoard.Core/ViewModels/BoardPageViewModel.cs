using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TaskBoard.Core.ViewModels;

/// <summary>The board screen: three columns in the shared sort order, moving, delete with undo, the status chip and Sync now.</summary>
public sealed partial class BoardPageViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(5);

    private sealed record PendingDelete(Guid Id, string Title, CancellationTokenSource Stop);

    private readonly BoardStore _store;
    private readonly SyncController _sync;
    private readonly Action<Action> _onUi;
    private readonly Func<DateOnly> _today;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private PendingDelete? _pending;

    [ObservableProperty] private StatusChip _chip = StatusChip.For(SyncStatus.Idle, false, false, false);
    [ObservableProperty] private bool _isRefreshing;

    /// <summary>Updated in place, so a change does not lose the scroll position.</summary>
    public ObservableCollection<CardDisplay> Todo { get; } = [];
    public ObservableCollection<CardDisplay> Doing { get; } = [];
    public ObservableCollection<CardDisplay> Done { get; } = [];

    public string TodoTitle => $"TODO {Todo.Count}";
    public string DoingTitle => $"DOING {Doing.Count}";
    public string DoneTitle => $"DONE {Done.Count}";

    /// <summary>A deleted card is waiting for its undo time to run out.</summary>
    public bool HasPendingDelete => _pending is not null;
    public string PendingText => _pending is null ? "" : $"Deleted \"{_pending.Title}\"";

    /// <param name="onUi">Runs an action on the UI thread. Tests pass a direct call.</param>
    /// <param name="today">The phone's local date. Tests pass a fixed one.</param>
    /// <param name="delay">Waits out the undo time. Tests pass one they control.</param>
    public BoardPageViewModel(BoardStore store, SyncController sync, Action<Action> onUi, Func<DateOnly>? today = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        (_store, _sync, _onUi) = (store, sync, onUi);
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        _delay = delay ?? Task.Delay;
        store.Changed += OnStoreChanged;
        sync.Changed += OnSyncChanged;
        Refresh();
    }

    private void OnStoreChanged(bool remote, long version) => _onUi(Refresh);
    private void OnSyncChanged() => _onUi(() => Chip = _sync.Chip);

    /// <summary>Updates the columns. Also call it when the app returns, because "Due today" and "Overdue" depend on the date.</summary>
    public void Refresh()
    {
        var cards = _store.Snapshot().Cards;
        // Deleted on another device meanwhile: there is nothing left to undo
        if (_pending is { } p && !cards.Exists(c => c.Id == p.Id && c.Deleted is null)) ClearPending();

        var today = _today();
        var shown = cards.Where(c => c.Id != _pending?.Id).ToList();
        void Column(ObservableCollection<CardDisplay> target, CardStatus status, string title)
        {
            int before = target.Count;
            Apply(target, SortRules.Column(shown, status).Select(c => CardDisplay.From(c, today)).ToList());
            if (target.Count != before) OnPropertyChanged(title);
        }
        Column(Todo, CardStatus.Todo, nameof(TodoTitle));
        Column(Doing, CardStatus.Doing, nameof(DoingTitle));
        Column(Done, CardStatus.Done, nameof(DoneTitle));
        Chip = _sync.Chip;
    }

    /// <summary>Makes the shown list equal to the wanted one, touching only the cards that differ.</summary>
    private static void Apply(ObservableCollection<CardDisplay> shown, List<CardDisplay> wanted)
    {
        var ids = wanted.Select(c => c.Id).ToHashSet();
        for (int i = shown.Count - 1; i >= 0; i--)
            if (!ids.Contains(shown[i].Id)) shown.RemoveAt(i);
        for (int i = 0; i < wanted.Count; i++)
        {
            int at = i;
            while (at < shown.Count && shown[at].Id != wanted[i].Id) at++;
            if (at == shown.Count) { shown.Insert(i, wanted[i]); continue; }
            if (at != i) shown.Move(at, i);
            if (shown[i] != wanted[i]) shown[i] = wanted[i];
        }
    }

    // ---- Cards --------------------------------------------------------------

    /// <summary>Forward is TODO to DOING to DONE. Past either end nothing happens.</summary>
    public void Move(Guid id, bool forward)
    {
        if (Find(id) is not { } card) return;
        var next = card.Status + (forward ? 1 : -1);
        if (Enum.IsDefined(next)) _store.SetStatus(id, next, _today());
    }

    /// <summary>An editor for a new card (no id) or an existing one. Null when that card has gone.</summary>
    public CardEditorViewModel? CreateEditor(Guid? id = null)
    {
        if (id is not { } existing) return new CardEditorViewModel(_store, null, _today());
        return Find(existing) is { } card ? new CardEditorViewModel(_store, card, _today()) : null;
    }

    private CardRecord? Find(Guid id) => _store.Snapshot().Cards.Find(c => c.Id == id && c.Deleted is null);

    // ---- Delete with undo ---------------------------------------------------

    /// <summary>Hides the card now and deletes it once the undo time has run out.</summary>
    public void RequestDelete(Guid id)
    {
        CommitDelete(); // only one card waits at a time
        if (Find(id) is not { } card) return;
        var pending = new PendingDelete(id, card.Title, new CancellationTokenSource());
        SetPending(pending);
        Refresh();
        _ = WaitAsync(pending);
    }

    private async Task WaitAsync(PendingDelete pending)
    {
        try { await _delay(UndoTime, pending.Stop.Token); }
        catch (OperationCanceledException) { return; }
        _onUi(() => { if (ReferenceEquals(_pending, pending)) CommitDelete(); });
    }

    private void CommitDelete()
    {
        if (_pending is not { } pending) return;
        ClearPending();
        _store.Delete(pending.Id);
    }

    [RelayCommand]
    private void UndoDelete() => CancelPendingDelete();

    /// <summary>Undo, and also what happens when the app is hidden during the wait: the card stays.</summary>
    public void CancelPendingDelete()
    {
        if (_pending is null) return;
        ClearPending();
        Refresh();
    }

    private void ClearPending()
    {
        _pending?.Stop.Cancel();
        SetPending(null);
    }

    private void SetPending(PendingDelete? pending)
    {
        _pending = pending;
        OnPropertyChanged(nameof(HasPendingDelete));
        OnPropertyChanged(nameof(PendingText));
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        IsRefreshing = true;
        try { await _sync.SyncNowAsync(); }
        finally { IsRefreshing = false; }
    }

    public void Dispose()
    {
        _pending?.Stop.Cancel();
        _pending = null;
        _store.Changed -= OnStoreChanged;
        _sync.Changed -= OnSyncChanged;
    }
}
