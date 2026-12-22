using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class BoardPageViewModelTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);

    private static BoardPageViewModel Vm(PhoneRig r) => new(r.Board.Store, r.Sync, a => a(), () => Today);

    private static void Add(PhoneRig r, string title, CardStatus status, Priority priority = Priority.Medium, int dueIn = 5) =>
        r.Board.Store.AddCard(new CardRecord
        {
            Title = title, Status = status, Priority = priority, DueDate = Today.AddDays(dueIn),
            CompletedDate = status == CardStatus.Done ? Today : null
        });

    [Fact]
    public void Empty_board_has_three_empty_columns()
    {
        using var r = new PhoneRig();
        using var vm = Vm(r);
        Assert.Empty(vm.Todo);
        Assert.Empty(vm.Doing);
        Assert.Empty(vm.Done);
        Assert.Equal("TODO 0", vm.TodoTitle);
    }

    [Fact]
    public void Columns_follow_the_shared_sort_order_and_titles_show_counts()
    {
        using var r = new PhoneRig();
        Add(r, "low", CardStatus.Todo, Priority.Low);
        Add(r, "high late", CardStatus.Todo, Priority.High, dueIn: 9);
        Add(r, "high soon", CardStatus.Todo, Priority.High, dueIn: 1);
        Add(r, "busy", CardStatus.Doing);
        Add(r, "finished", CardStatus.Done);
        using var vm = Vm(r);

        Assert.Equal(new[] { "high soon", "high late", "low" }, vm.Todo.Select(c => c.Title));
        Assert.Equal("TODO 3", vm.TodoTitle);
        Assert.Equal("DOING 1", vm.DoingTitle);
        Assert.Equal("DONE 1", vm.DoneTitle);
    }

    [Fact]
    public void Deleted_cards_are_not_shown()
    {
        using var r = new PhoneRig();
        Add(r, "gone", CardStatus.Todo);
        var id = r.Board.Store.Snapshot().Cards[0].Id;
        using var vm = Vm(r);
        Assert.Single(vm.Todo);
        r.Board.Store.Delete(id);
        Assert.Empty(vm.Todo);
    }

    [Fact]
    public void Columns_follow_changes_and_raise_title_changes()
    {
        using var r = new PhoneRig();
        using var vm = Vm(r);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Add(r, "new", CardStatus.Doing);
        Assert.Single(vm.Doing);
        Assert.Contains(nameof(BoardPageViewModel.DoingTitle), changed);
    }

    [Fact]
    public async Task Sync_now_clears_the_spinner_and_updates_the_chip()
    {
        using var r = new PhoneRig();
        using var vm = Vm(r);
        await r.Sync.StartAsync();
        await r.Sync.StopAsync();
        vm.SyncNowCommand.Execute(null);
        Assert.True(await PhoneRig.UntilAsync(() => !vm.IsRefreshing && vm.Chip.Text == "Synced"));
    }

    [Fact]
    public async Task Unpaired_phone_shows_not_paired()
    {
        using var r = new PhoneRig(paired: false);
        using var vm = Vm(r);
        await vm.SyncNowCommand.ExecuteAsync(null);
        Assert.False(vm.IsRefreshing);
        Assert.Equal("Not paired", vm.Chip.Text);
    }

    [Fact]
    public async Task Offline_pc_shows_offline_with_help()
    {
        using var r = new PhoneRig();
        r.Pc.Throw = new HttpRequestException();
        using var vm = Vm(r);
        await vm.SyncNowCommand.ExecuteAsync(null);
        Assert.Equal("Offline", vm.Chip.Text);
        Assert.Equal(ChipAction.Help, vm.Chip.Action);
    }

    [Fact]
    public void Refresh_applies_a_new_date()
    {
        using var r = new PhoneRig();
        var day = Today;
        r.Board.Store.AddCard(new CardRecord { Title = "x", DueDate = Today, IsSameDay = true });
        using var vm = new BoardPageViewModel(r.Board.Store, r.Sync, a => a(), () => day);
        Assert.Equal("Due today", vm.Todo[0].DateText);
        day = Today.AddDays(1);
        vm.Refresh();
        Assert.True(vm.Todo[0].IsOverdue);
    }
}
