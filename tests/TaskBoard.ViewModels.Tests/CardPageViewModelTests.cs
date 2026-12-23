using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class CardPageViewModelTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Client);

    private CardPageViewModel Open(bool daily = false)
    {
        var card = new CardRecord { Title = "card", DueDate = Today };
        var id = daily ? _store.AddDaily(card) : _store.AddCard(card);
        var board = _store.Snapshot();
        return new(_store, (daily ? board.DailyTasks : board.Cards).Single(c => c.Id == id), daily, a => a(), () => Today);
    }

    [Fact]
    public void Offers_to_move_only_when_the_last_step_is_ticked()
    {
        using var vm = Open();
        vm.AddStep("a");
        vm.AddStep("b");
        Assert.False(vm.SetDone(vm.Steps[0].Id, true));
        Assert.Equal("Steps (1/2)", vm.StepsTitle);
        Assert.True(vm.SetDone(vm.Steps[1].Id, true));
        Assert.False(vm.SetDone(vm.Steps[1].Id, false));
        vm.MoveToDone();
        Assert.Equal(CardStatus.Done, vm.Card.Status);
        Assert.False(vm.SetDone(vm.Steps[1].Id, true));
    }

    [Fact]
    public void Daily_steps_cannot_be_ticked()
    {
        using var vm = Open(daily: true);
        vm.AddStep("a");
        Assert.False(vm.SetDone(vm.Steps[0].Id, true));
        Assert.False(vm.Steps[0].Done);
        Assert.Equal("Steps (1)", vm.StepsTitle);
    }

    [Fact]
    public void An_open_prompt_stays_open_when_the_step_changes()
    {
        using var vm = Open();
        vm.AddStep("a");
        vm.AddStep("b");
        var row = vm.Steps[1];
        var editor = vm.CreateStepEditor(row.Id)!;
        editor.Prompt = "do it";
        Assert.Equal(SaveResult.Saved, editor.Save());
        row.IsExpanded = true;
        vm.MoveStep(row.Id, up: true);
        Assert.Same(row, vm.Steps[0]);
        Assert.True(row.ShowPrompt);
    }

    [Fact]
    public void Saving_a_step_leaves_the_part_that_was_not_edited()
    {
        using var vm = Open();
        vm.AddStep("a");
        var id = vm.Steps[0].Id;
        var editor = vm.CreateStepEditor(id)!;
        Assert.False(editor.HasChanges);
        _store.EditStep(vm.Id, id, null, "from the PC");
        editor.Text = "";
        Assert.Equal(SaveResult.Invalid, editor.Save());
        editor.Text = "b";
        Assert.Equal(SaveResult.Saved, editor.Save());
        Assert.Equal(("b", "from the PC"), (vm.Steps[0].Text, vm.Steps[0].Prompt));
        vm.DeleteStep(id);
        editor.Text = "c";
        Assert.Equal(SaveResult.DeletedElsewhere, editor.Save());
    }

    [Fact]
    public void Knows_when_the_card_has_gone()
    {
        using var vm = Open();
        _store.Delete(vm.Id);
        Assert.True(vm.IsGone);
        Assert.False(vm.AddStep("a"));
    }

    [Fact]
    public void The_list_shows_progress()
    {
        using var vm = Open();
        Assert.False(vm.Display.HasSteps);
        vm.AddStep("a");
        Assert.Equal("0/1 step", vm.Display.StepsText);
        Assert.EndsWith("0/1 step done.", vm.Display.AccessibleText);
    }
}
