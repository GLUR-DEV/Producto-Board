using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>The daily task list. The PC copies these to TODO on the schedule; the phone only edits them.</summary>
public sealed partial class DailyTasksViewModel : CardListViewModel
{
    [ObservableProperty] private string _hint = "";

    public ObservableCollection<CardDisplay> Tasks { get; } = [];

    public DailyTasksViewModel(BoardStore store, Action<Action> onUi, Func<DateOnly>? today = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null) : base(store, true, onUi, today, delay) => Start();

    protected override void Show(BoardDocument board, List<CardRecord> records)
    {
        Apply(Tasks, SortRules.Daily(records).Select(CardDisplay.FromDaily).ToList());
        var (days, time) = DailySchedule.Of(board);
        Hint = $"The PC adds these to TODO {DailySchedule.Describe(days, time)}. Change this in Settings.";
    }
}
