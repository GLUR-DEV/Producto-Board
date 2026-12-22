using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class CategoriesViewModelTests
{
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Client);

    private CategoriesViewModel Vm() => new(_store, a => a());

    private static void Add(CategoriesViewModel vm, string name)
    {
        vm.NewName = name;
        vm.AddCommand.Execute(null);
    }

    [Fact]
    public void Adds_trimmed_and_clears_the_field()
    {
        using var vm = Vm();
        Add(vm, "  Work ");
        Assert.Equal(new[] { "Work" }, vm.Items);
        Assert.Equal("", vm.NewName);
    }

    [Fact]
    public void Blank_and_duplicate_names_are_refused()
    {
        using var vm = Vm();
        Add(vm, " ");
        Assert.Equal("Type a category name.", vm.Message);
        Add(vm, "Work");
        Add(vm, "WORK");
        Assert.Contains("already there", vm.Message);
        Assert.Single(vm.Items);
    }

    [Fact]
    public void Names_are_cut_to_the_limit()
    {
        using var vm = Vm();
        Add(vm, new string('x', 50));
        Assert.Equal(Limits.Category, vm.Items[0].Length);
    }

    [Fact]
    public void Removed_category_leaves_cards_alone_and_can_be_added_again()
    {
        _store.AddCard(new CardRecord { Title = "a", Category = "Work" });
        using var vm = Vm();
        Add(vm, "Work");
        vm.RemoveCommand.Execute("Work");
        Assert.Empty(vm.Items);
        Assert.Equal("Work", _store.Snapshot().Cards[0].Category);
        Add(vm, "Work");
        Assert.Equal(new[] { "Work" }, vm.Items);
    }
}
