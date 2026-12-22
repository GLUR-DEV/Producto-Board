using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class DailyTasksViewModelTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);

    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Client);
    private readonly TaskCompletionSource _wait = new();

    private DailyTasksViewModel Vm() => new(_store, a => a(), () => Today, (_, stop) => _wait.Task.WaitAsync(stop));

    private Guid AddTask(string title, Priority priority = Priority.Medium) =>
        _store.AddDaily(new CardRecord { Title = title, Category = "Home", Priority = priority, DueDate = Today.AddDays(-9), IsSameDay = true });

    private List<CardRecord> Live => _store.Snapshot().DailyTasks.FindAll(t => t.Deleted is null);

    [Fact]
    public void Lists_only_daily_tasks_and_never_as_overdue()
    {
        _store.AddCard(new CardRecord { Title = "card" });
        AddTask("low", Priority.Low);
        AddTask("high", Priority.High);
        using var vm = Vm();
        Assert.Equal(new[] { "high", "low" }, vm.Tasks.Select(t => t.Title));
        Assert.All(vm.Tasks, t => { Assert.Equal("Daily", t.DateText); Assert.False(t.IsOverdue); });
    }

    [Fact]
    public void Hint_follows_the_schedule()
    {
        using var vm = Vm();
        _store.SetSchedule(DailySchedule.WeekdaysOnly(), "09:00");
        Assert.Contains(DailySchedule.Describe(DailySchedule.WeekdaysOnly(), new TimeSpan(9, 0, 0)), vm.Hint);
    }

    [Fact]
    public void New_task_goes_to_the_daily_list_as_same_day()
    {
        using var vm = Vm();
        var editor = vm.CreateEditor()!;
        Assert.Equal("daily task", editor.Kind);
        Assert.False(editor.HasChanges);
        (editor.Title, editor.Category) = ("Water plants", "Home");
        Assert.Equal(SaveResult.Saved, editor.Save());
        Assert.True(Assert.Single(Live).IsSameDay);
        Assert.Empty(_store.Snapshot().Cards);
        Assert.Equal("Water plants", Assert.Single(vm.Tasks).Title);
    }

    [Fact]
    public void Edit_changes_the_task_and_reports_one_deleted_elsewhere()
    {
        var id = AddTask("old");
        using var vm = Vm();
        var editor = vm.CreateEditor(id)!;
        Assert.False(editor.HasChanges);
        editor.Title = "new";
        Assert.Equal(SaveResult.Saved, editor.Save());
        Assert.Equal("new", Assert.Single(vm.Tasks).Title);

        var late = vm.CreateEditor(id)!;
        late.Title = "too late";
        _store.Delete(id, daily: true);
        Assert.Equal(SaveResult.DeletedElsewhere, late.Save());
        Assert.Null(vm.CreateEditor(id));
    }

    [Fact]
    public void Delete_hides_at_once_and_undo_brings_it_back()
    {
        var id = AddTask("a");
        using var vm = Vm();
        vm.RequestDelete(id);
        Assert.Empty(vm.Tasks);
        Assert.True(vm.HasPendingDelete);
        vm.UndoDeleteCommand.Execute(null);
        Assert.Single(vm.Tasks);
        Assert.Single(Live);
    }

    [Fact]
    public async Task Delete_happens_when_the_undo_time_is_over()
    {
        var id = AddTask("a");
        using var vm = Vm();
        vm.RequestDelete(id);
        Assert.Single(Live);
        _wait.SetResult();
        Assert.True(await PhoneRig.UntilAsync(() => Live.Count == 0));
        Assert.False(vm.HasPendingDelete);
    }
}
