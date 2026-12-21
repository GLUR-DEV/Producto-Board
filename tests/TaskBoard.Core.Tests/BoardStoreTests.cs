using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class BoardStoreTests
{
    private static BoardStore Store() => new(BoardStore.CreateEmpty(), StoreRole.Hub);

    [Fact]
    public void UpdateStampsOnlyChangedGroupsAndRefusesDeletedCards()
    {
        var store = Store();
        var id = store.AddCard(new CardRecord { Title = "a" });
        var before = store.Snapshot().Cards[0];
        var edited = store.Snapshot().Cards[0];
        edited.Title = "b";
        Assert.True(store.Update(before, edited));
        var after = store.Snapshot().Cards[0];
        Assert.NotEqual(before.Stamps["title"], after.Stamps["title"]);
        Assert.Equal(before.Stamps["priority"], after.Stamps["priority"]);
        store.Delete(id);
        Assert.False(store.Update(after, edited));
    }

    [Fact]
    public void SavesAndLoads()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(folder, "board.json");
        var store = Store();
        using (var autosave = new Autosave(store, path))
        {
            store.AddCard(new CardRecord { Title = "a" });
            Assert.True(autosave.Flush());
        }
        Assert.Equal("a", BoardFiles.Load(path, out _)!.Cards[0].Title);
        Directory.Delete(folder, true);
    }
}
