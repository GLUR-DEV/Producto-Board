using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class BoardPageViewModelTests
{
    private static BoardStore NewStore() => new(BoardStore.CreateEmpty(), StoreRole.Client);

    [Fact]
    public void Empty_board_says_no_cards()
    {
        using var vm = new BoardPageViewModel(NewStore(), a => a());
        Assert.Equal("No cards yet.", vm.Summary);
    }

    [Fact]
    public void Summary_follows_added_cards()
    {
        var store = NewStore();
        using var vm = new BoardPageViewModel(store, a => a());
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        store.AddCard(new CardRecord { Id = Guid.NewGuid(), Title = "One" });
        Assert.Equal("1 card.", vm.Summary);
        store.AddCard(new CardRecord { Id = Guid.NewGuid(), Title = "Two" });
        Assert.Equal("2 cards.", vm.Summary);
        Assert.Contains(nameof(BoardPageViewModel.Summary), changes);
    }

    [Fact]
    public void Disposed_view_model_stops_listening()
    {
        var store = NewStore();
        var vm = new BoardPageViewModel(store, a => a());
        vm.Dispose();
        store.AddCard(new CardRecord { Id = Guid.NewGuid(), Title = "One" });
        Assert.Equal("No cards yet.", vm.Summary);
    }
}
