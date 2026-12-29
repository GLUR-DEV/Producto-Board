using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TaskBoard.Core.ViewModels;

/// <summary>What the board and the daily task list share: following the store, opening the editor, and delete with undo.</summary>
public abstract partial class CardListViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(5);

    private sealed record PendingDelete(Guid Id, string Title, CancellationTokenSource Stop);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly bool _daily;
    private PendingDelete? _pending;

    protected BoardStore Store { get; }
    protected Action<Action> OnUi { get; }
    protected Func<DateOnly> Today { get; }

    /// <param name="daily">Works on the daily tasks instead of the cards.</param>
    /// <param name="onUi">Runs an action on the UI thread. Tests pass a direct call.</param>
    /// <param name="today">The phone's local date. Tests pass a fixed one.</param>
    /// <param name="delay">Waits out the undo time. Tests pass one they control.</param>
    protected CardListViewModel(BoardStore store, bool daily, Action<Action> onUi, Func<DateOnly>? today,
        Func<TimeSpan, CancellationToken, Task>? delay)
    {
        (Store, _daily, OnUi) = (store, daily, onUi);
        Today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Call at the end of the constructor: shows the board and follows its changes.</summary>
    protected void Start()
    {
        Store.Changed += OnStoreChanged;
        Refresh();
    }

    private void OnStoreChanged(bool remote, long version) => OnUi(Refresh);

    private List<CardRecord> Records(BoardDocument board) => _daily ? board.DailyTasks : board.Cards;

    /// <summary>Updates what is shown. Also call it when the app returns, because "Due today" and "Overdue" depend on the date.</summary>
    public void Refresh()
    {
        var board = Store.Snapshot();
        var records = Records(board);
        // Deleted on another device meanwhile: there is nothing left to undo
        if (_pending is { } p && !records.Exists(c => c.Id == p.Id && c.Deleted is null)) ClearPending();
        Show(board, records.Where(c => c.Id != _pending?.Id).ToList());
    }

    /// <param name="records">The cards or daily tasks, without one that is waiting to be deleted.</param>
    protected abstract void Show(BoardDocument board, List<CardRecord> records);

    /// <summary>Makes the shown list equal to the wanted one, touching only the cards that differ.</summary>
    protected static void Apply(ObservableCollection<CardDisplay> shown, List<CardDisplay> wanted)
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

    /// <summary>An editor for a new card (no id) or an existing one. Null when that card has gone.</summary>
    public CardEditorViewModel? CreateEditor(Guid? id = null)
    {
        if (id is not { } existing) return new CardEditorViewModel(Store, null, Today(), _daily);
        return Find(existing) is { } card ? new CardEditorViewModel(Store, card, Today(), _daily) : null;
    }

    /// <summary>Phone only: the view of a card. Null when that card has gone. Dispose it when the view closes.</summary>
    public CardPageViewModel? OpenCard(Guid id) =>
        Find(id) is { } card ? new CardPageViewModel(Store, card, _daily, OnUi, Today, new PhoneAutorun(Store)) : null;

    /// <summary>Drops a dragged card just before another one, or at the end (null).</summary>
    public void Place(Guid id, Guid? before) => Store.PlaceCard(id, before, _daily);

    protected CardRecord? Find(Guid id) => Records(Store.Snapshot()).Find(c => c.Id == id && c.Deleted is null);

    // ---- Delete with undo ---------------------------------------------------

    /// <summary>A deleted card is waiting for its undo time to run out.</summary>
    public bool HasPendingDelete => _pending is not null;
    public string PendingText => _pending is null ? "" : $"Deleted \"{_pending.Title}\"";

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
        OnUi(() => { if (ReferenceEquals(_pending, pending)) CommitDelete(); });
    }

    private void CommitDelete()
    {
        if (_pending is not { } pending) return;
        ClearPending();
        Store.Delete(pending.Id, _daily);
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

    public virtual void Dispose()
    {
        _pending?.Stop.Cancel();
        _pending = null;
        Store.Changed -= OnStoreChanged;
    }
}
