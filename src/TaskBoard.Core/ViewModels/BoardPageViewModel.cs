using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TaskBoard.Core.ViewModels;

/// <summary>The board screen: three columns in the shared sort order, the status chip and Sync now.</summary>
public sealed partial class BoardPageViewModel : ObservableObject, IDisposable
{
    private readonly BoardStore _store;
    private readonly SyncController _sync;
    private readonly Action<Action> _onUi;
    private readonly Func<DateOnly> _today;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TodoTitle))]
    private IReadOnlyList<CardDisplay> _todo = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(DoingTitle))]
    private IReadOnlyList<CardDisplay> _doing = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(DoneTitle))]
    private IReadOnlyList<CardDisplay> _done = [];

    [ObservableProperty] private StatusChip _chip = StatusChip.For(SyncStatus.Idle, false, false, false);
    [ObservableProperty] private bool _isRefreshing;

    public string TodoTitle => $"TODO {Todo.Count}";
    public string DoingTitle => $"DOING {Doing.Count}";
    public string DoneTitle => $"DONE {Done.Count}";

    /// <param name="onUi">Runs an action on the UI thread. Tests pass a direct call.</param>
    /// <param name="today">The phone's local date. Tests pass a fixed one.</param>
    public BoardPageViewModel(BoardStore store, SyncController sync, Action<Action> onUi, Func<DateOnly>? today = null)
    {
        (_store, _sync, _onUi) = (store, sync, onUi);
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        store.Changed += OnStoreChanged;
        sync.Changed += OnSyncChanged;
        Refresh();
    }

    private void OnStoreChanged(bool remote, long version) => _onUi(Refresh);
    private void OnSyncChanged() => _onUi(() => Chip = _sync.Chip);

    /// <summary>Rebuilds the columns. Also call it when the app returns, because "Due today" and "Overdue" depend on the date.</summary>
    public void Refresh()
    {
        var cards = _store.Snapshot().Cards;
        var today = _today();
        List<CardDisplay> Column(CardStatus status) =>
            SortRules.Column(cards, status).Select(c => CardDisplay.From(c, today)).ToList();
        Todo = Column(CardStatus.Todo);
        Doing = Column(CardStatus.Doing);
        Done = Column(CardStatus.Done);
        Chip = _sync.Chip;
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
        _store.Changed -= OnStoreChanged;
        _sync.Changed -= OnSyncChanged;
    }
}
