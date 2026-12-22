using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TaskBoard.Core.ViewModels;

/// <summary>The board screen: three columns in the shared sort order, moving, the status chip and Sync now.</summary>
public sealed partial class BoardPageViewModel : CardListViewModel
{
    private readonly SyncController _sync;

    [ObservableProperty] private StatusChip _chip = StatusChip.For(SyncStatus.Idle, false, false, false);
    [ObservableProperty] private bool _isRefreshing;

    /// <summary>Updated in place, so a change does not lose the scroll position.</summary>
    public ObservableCollection<CardDisplay> Todo { get; } = [];
    public ObservableCollection<CardDisplay> Doing { get; } = [];
    public ObservableCollection<CardDisplay> Done { get; } = [];

    public string TodoTitle => $"TODO {Todo.Count}";
    public string DoingTitle => $"DOING {Doing.Count}";
    public string DoneTitle => $"DONE {Done.Count}";

    public BoardPageViewModel(BoardStore store, SyncController sync, Action<Action> onUi, Func<DateOnly>? today = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null) : base(store, false, onUi, today, delay)
    {
        _sync = sync;
        sync.Changed += OnSyncChanged;
        Start();
    }

    private void OnSyncChanged() => OnUi(() => Chip = _sync.Chip);

    protected override void Show(BoardDocument board, List<CardRecord> records)
    {
        var today = Today();
        void Column(ObservableCollection<CardDisplay> target, CardStatus status, string title)
        {
            int before = target.Count;
            Apply(target, SortRules.Column(records, status).Select(c => CardDisplay.From(c, today)).ToList());
            if (target.Count != before) OnPropertyChanged(title);
        }
        Column(Todo, CardStatus.Todo, nameof(TodoTitle));
        Column(Doing, CardStatus.Doing, nameof(DoingTitle));
        Column(Done, CardStatus.Done, nameof(DoneTitle));
        Chip = _sync.Chip;
    }

    /// <summary>Forward is TODO to DOING to DONE. Past either end nothing happens.</summary>
    public void Move(Guid id, bool forward)
    {
        if (Find(id) is not { } card) return;
        var next = card.Status + (forward ? 1 : -1);
        if (Enum.IsDefined(next)) Store.SetStatus(id, next, Today());
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        IsRefreshing = true;
        try { await _sync.SyncNowAsync(); }
        finally { IsRefreshing = false; }
    }

    public override void Dispose()
    {
        base.Dispose();
        _sync.Changed -= OnSyncChanged;
    }
}
