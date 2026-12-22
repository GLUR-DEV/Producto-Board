using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

/// <summary>Moving cards, and delete with undo.</summary>
public class BoardEditingTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 22);
    private readonly PhoneRig _rig = new();
    private readonly List<TaskCompletionSource> _waits = [];
    private readonly BoardPageViewModel _vm;

    public BoardEditingTests() => _vm = new(_rig.Board.Store, _rig.Sync, a => a(), () => Today, (time, stop) =>
    {
        Assert.Equal(TimeSpan.FromSeconds(5), time);
        var wait = new TaskCompletionSource();
        stop.Register(() => wait.TrySetCanceled());
        _waits.Add(wait);
        return wait.Task;
    });

    public void Dispose()
    {
        _vm.Dispose();
        _rig.Dispose();
    }

    private Guid Add(string title, CardStatus status = CardStatus.Todo) =>
        _rig.Board.Store.AddCard(new CardRecord { Title = title, Status = status, DueDate = Today });

    private CardRecord Card(Guid id) => _rig.Board.Store.Snapshot().Cards.Single(c => c.Id == id);

    [Fact]
    public void Moves_forward_and_back_and_stops_at_the_ends()
    {
        var id = Add("a");
        _vm.Move(id, forward: false);
        Assert.Equal(CardStatus.Todo, Card(id).Status);
        _vm.Move(id, true);
        Assert.Single(_vm.Doing);
        _vm.Move(id, true);
        _vm.Move(id, true);
        Assert.Equal((CardStatus.Done, Today), (Card(id).Status, Card(id).CompletedDate));
        _vm.Move(id, false);
        Assert.Equal((CardStatus.Doing, null), (Card(id).Status, Card(id).CompletedDate));
    }

    [Fact]
    public void Delete_hides_at_once_and_deletes_when_time_runs_out()
    {
        var id = Add("a");
        _vm.RequestDelete(id);
        Assert.Empty(_vm.Todo);
        Assert.Equal("TODO 0", _vm.TodoTitle);
        Assert.Equal("Deleted \"a\"", _vm.PendingText);
        Assert.Null(Card(id).Deleted);
        _waits[0].SetResult();
        Assert.NotNull(Card(id).Deleted);
        Assert.False(_vm.HasPendingDelete);
    }

    [Fact]
    public void Undo_brings_the_card_back()
    {
        var id = Add("a");
        _vm.RequestDelete(id);
        _vm.UndoDeleteCommand.Execute(null);
        Assert.Single(_vm.Todo);
        Assert.True(_waits[0].Task.IsCanceled);
        Assert.Null(Card(id).Deleted);
    }

    [Fact]
    public void Hiding_the_app_cancels_the_delete()
    {
        var id = Add("a");
        _vm.RequestDelete(id);
        _vm.CancelPendingDelete();
        Assert.False(_waits[0].TrySetResult());
        Assert.Null(Card(id).Deleted);
        Assert.Single(_vm.Todo);
    }

    [Fact]
    public void A_second_delete_makes_the_first_one_final()
    {
        var (a, b) = (Add("a"), Add("b"));
        _vm.RequestDelete(a);
        _vm.RequestDelete(b);
        Assert.NotNull(Card(a).Deleted);
        Assert.Null(Card(b).Deleted);
        _vm.UndoDeleteCommand.Execute(null);
        Assert.Equal("b", Assert.Single(_vm.Todo).Title);
    }

    [Fact]
    public void A_card_deleted_elsewhere_during_the_wait_ends_the_undo()
    {
        var id = Add("a");
        _vm.RequestDelete(id);
        _rig.Board.Store.Delete(id);
        Assert.False(_vm.HasPendingDelete);
    }

    [Fact]
    public void Closing_never_deletes()
    {
        var id = Add("a");
        _vm.RequestDelete(id);
        _vm.Dispose();
        Assert.Null(Card(id).Deleted);
    }

    [Fact]
    public void Unchanged_cards_are_not_replaced()
    {
        Add("b");
        Add("c");
        var kept = _vm.Todo.ToList();
        Add("a");
        Assert.Equal(new[] { "a", "b", "c" }, _vm.Todo.Select(c => c.Title));
        Assert.Same(kept[0], _vm.Todo[1]);
        Assert.Same(kept[1], _vm.Todo[2]);
    }

    [Fact]
    public void An_edit_that_changes_the_order_moves_the_card()
    {
        Add("a");
        var id = Add("b");
        Add("c");
        var editor = _vm.CreateEditor(id)!;
        (editor.Title, editor.Category) = ("z", "Work");
        editor.Save();
        Assert.Equal(new[] { "a", "c", "z" }, _vm.Todo.Select(c => c.Title));
    }

    [Fact]
    public void No_editor_for_a_card_that_has_gone()
    {
        var id = Add("a");
        _rig.Board.Store.Delete(id);
        Assert.Null(_vm.CreateEditor(id));
        Assert.True(_vm.CreateEditor()!.IsNew);
    }
}
