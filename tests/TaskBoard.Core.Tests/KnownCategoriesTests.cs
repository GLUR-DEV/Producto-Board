using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class KnownCategoriesTests
{
    [Fact]
    public void Picker_joins_stored_and_used_names_but_settings_lists_only_stored()
    {
        var store = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client);
        store.AddCategory("Work");
        store.AddCategory("Old");
        store.RemoveCategory("Old");
        store.AddCard(new CardRecord { Title = "a", Category = "work" });
        store.AddCard(new CardRecord { Title = "b", Category = "Home" });
        store.AddDaily(new CardRecord { Title = "c", Category = "Daily" });
        store.Delete(store.AddCard(new CardRecord { Title = "d", Category = "Gone" }));

        var board = store.Snapshot();
        Assert.Equal(new[] { "Daily", "Home", "Work" }, KnownCategories.ForPicker(board));
        Assert.Equal(new[] { "Work" }, KnownCategories.Stored(board));
    }

    [Fact]
    public void A_removed_category_still_used_by_a_card_stays_in_the_picker()
    {
        var store = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client);
        store.AddCategory("Work");
        store.AddCard(new CardRecord { Title = "a", Category = "Work" });
        store.RemoveCategory("Work");
        Assert.Equal(new[] { "Work" }, KnownCategories.ForPicker(store.Snapshot()));
        Assert.Empty(KnownCategories.Stored(store.Snapshot()));
    }
}
