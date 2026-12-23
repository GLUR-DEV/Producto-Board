using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class CardEditorViewModelTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Client);

    private CardEditorViewModel New() => new(_store, null, Today) { Title = "Card", Category = "Work" };
    private CardRecord Only => Assert.Single(_store.Snapshot().Cards, c => c.Deleted is null);

    private CardEditorViewModel Edit(CardRecord card)
    {
        _store.AddCard(card);
        return new(_store, Only, Today);
    }

    private static CardRecord Sample() => new()
    {
        Title = "Card", Category = "Work", Description = "one\r\ntwo", DueDate = Today.AddDays(-3),
        Status = CardStatus.Done, CompletedDate = Today.AddDays(-1)
    };

    [Fact]
    public void New_card_is_saved_to_todo_with_its_category()
    {
        var vm = New();
        vm.Priority = Priority.High;
        vm.DueDate = new DateTime(2027, 1, 5);
        Assert.Equal(SaveResult.Saved, vm.Save());
        Assert.Equal((CardStatus.Todo, Priority.High, new DateOnly(2027, 1, 5)), (Only.Status, Only.Priority, Only.DueDate));
        Assert.Equal(new[] { "Work" }, KnownCategories.Stored(_store.Snapshot()));
    }

    [Fact]
    public void Title_then_category_are_required()
    {
        var vm = new CardEditorViewModel(_store, null, Today) { Title = " " };
        Assert.Equal(SaveResult.Invalid, vm.Save());
        Assert.Equal("Please enter a title.", vm.Error);
        vm.Title = "x";
        Assert.False(vm.HasError);
        vm.Save();
        Assert.Equal("Please choose or type a category.", vm.Error);
        Assert.Empty(_store.Snapshot().Cards);
    }

    [Fact]
    public void Text_is_cut_to_the_core_limits()
    {
        var vm = New();
        vm.Title = vm.Category = new string('x', 500);
        vm.AddResourceCommand.Execute(null);
        vm.Resources[0].Label = new string('l', 500);
        vm.Resources[0].Address = "https://e.com/" + new string('a', 500);
        Assert.Equal(SaveResult.Saved, vm.Save());
        Assert.Equal((Limits.Title, Limits.Category), (Only.Title.Length, Only.Category.Length));
        Assert.Equal((Limits.Label, Limits.Address), (Only.Resources[0].Label.Length, Only.Resources[0].Url.Length));
    }

    [Fact]
    public void At_most_five_resources()
    {
        var vm = New();
        for (int i = 0; i < 7; i++) vm.AddResourceCommand.Execute(null);
        Assert.Equal(5, vm.Resources.Count);
        Assert.False(vm.CanAddResource);
        vm.RemoveResourceCommand.Execute(vm.Resources[0]);
        Assert.True(vm.CanAddResource);
    }

    [Theory]
    [InlineData("", "https://a.b", ResourceKind.Web, "Give each resource link a label.")]
    [InlineData("x", "", ResourceKind.Web, "Give each resource link an address.")]
    [InlineData("x", "https://a.b", ResourceKind.Path, "This is a web link. Choose Web.")]
    [InlineData("x", @"C:\a", ResourceKind.Web, "This is a file or folder path. Choose Path.")]
    [InlineData("x", "a.b", ResourceKind.Web, "Use an http(s):// link for a web resource.")]
    [InlineData("x", @"docs\a", ResourceKind.Path, @"Use a full file or folder path (like C:\Docs\file.txt).")]
    public void Wrong_resources_are_refused_and_the_section_opens(string label, string address, ResourceKind kind, string error)
    {
        var vm = New();
        vm.Resources.Add(new ResourceRow { Label = label, Address = address, Kind = kind });
        Assert.Equal(SaveResult.Invalid, vm.Save());
        Assert.Equal(error, vm.Error);
        Assert.True(vm.ShowMore);
    }

    [Fact]
    public void Chosen_kinds_are_saved_and_survive_a_sync()
    {
        var vm = New();
        vm.Resources.Add(new ResourceRow { Label = "web", Address = "https://a.b", Kind = ResourceKind.Web });
        vm.Resources.Add(new ResourceRow { Label = "path", Address = "\"C:\\My Docs\"", Kind = ResourceKind.Path });
        vm.Resources.Add(new ResourceRow());
        Assert.Equal(SaveResult.Saved, vm.Save());

        var sent = BoardSerializer.Deserialize(_store.ToJson(), new HybridClock("00000000"), _ => ResourceKind.Path, []);
        var pc = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub);
        pc.MergeFrom(sent);
        Assert.Equal(new[] { new Resource("web", "https://a.b", ResourceKind.Web), new Resource("path", @"C:\My Docs", ResourceKind.Path) },
            pc.Snapshot().Cards[0].Resources);
    }

    [Fact]
    public void GitHub_must_be_owner_slash_repo()
    {
        var vm = New();
        vm.GitHub = "https://github.com/a/b";
        Assert.Equal(SaveResult.Invalid, vm.Save());
        Assert.True(vm.ShowMore);
        vm.GitHub = " a/b ";
        Assert.Equal(SaveResult.Saved, vm.Save());
        Assert.Equal("a/b", Only.GitHub);
    }

    [Fact]
    public void New_same_day_card_is_due_today()
    {
        var vm = New();
        vm.DueDate = new DateTime(2027, 5, 5);
        vm.IsSameDay = true;
        Assert.False(vm.CanPickDate);
        vm.Save();
        Assert.Equal((Today, true), (Only.DueDate, Only.IsSameDay));
    }

    [Fact]
    public void Existing_same_day_card_keeps_its_day()
    {
        var card = Sample();
        card.IsSameDay = true;
        var vm = Edit(card);
        vm.IsSameDay = false;
        vm.IsSameDay = true;
        vm.Save();
        Assert.Equal(Today.AddDays(-3), Only.DueDate);
    }

    [Fact]
    public void Only_changed_fields_are_stamped()
    {
        var vm = Edit(Sample());
        var before = Only.Stamps;
        vm.Title = "Renamed";
        Assert.Equal(SaveResult.Saved, vm.Save());
        Assert.Equal(new[] { "title" }, Only.Stamps.Where(s => before[s.Key] != s.Value).Select(s => s.Key));
        Assert.Equal((CardStatus.Done, Today.AddDays(-1)), (Only.Status, Only.CompletedDate));
    }

    [Theory]
    [InlineData("one\r\ntwo")]
    [InlineData("one\ntwo\n")]
    public void Opening_and_saving_changes_nothing(string description)
    {
        var card = Sample();
        card.Description = description;
        var vm = Edit(card);
        var before = Only.Stamps;
        Assert.False(vm.HasChanges);
        vm.Save();
        Assert.Equal(before, Only.Stamps);
        Assert.Equal(description, Only.Description);
    }

    [Fact]
    public void Line_breaks_are_saved_the_way_the_pc_shows_them()
    {
        var vm = New();
        vm.Description = "a\nb";
        vm.Save();
        Assert.Equal("a\r\nb", Only.Description);
    }

    [Fact]
    public void HasChanges_ignores_an_added_empty_resource_line()
    {
        var vm = Edit(Sample());
        vm.AddResourceCommand.Execute(null);
        Assert.False(vm.HasChanges);
        vm.Resources[0].Label = "x";
        Assert.True(vm.HasChanges);
    }

    [Fact]
    public void A_new_card_suggests_the_folder_of_its_category_until_one_is_typed()
    {
        var sample = Sample();
        sample.Folder = @"C:\Code\work";
        _store.AddCard(sample);
        var vm = new CardEditorViewModel(_store, null, Today) { Title = "Card", Category = "work" };
        Assert.Equal(@"C:\Code\work", vm.Folder);
        vm.Category = "Other";
        Assert.Equal("", vm.Folder);
        vm.Folder = "not a folder";
        vm.Category = "Work";
        Assert.Equal("not a folder", vm.Folder);
        Assert.Equal(SaveResult.Invalid, vm.Save());
        Assert.Equal(ProjectFolder.Invalid, vm.Error);
        vm.Folder = @"D:\mine";
        Assert.Equal(SaveResult.Saved, vm.Save());
        Assert.Contains(_store.Snapshot().Cards, c => c.Folder == @"D:\mine");
    }

    [Fact]
    public void Card_deleted_elsewhere_is_not_brought_back()
    {
        var vm = Edit(Sample());
        _store.Delete(vm.CardId!.Value);
        vm.Title = "Renamed";
        vm.Category = "New";
        Assert.Equal(SaveResult.DeletedElsewhere, vm.Save());
        Assert.DoesNotContain(_store.Snapshot().Cards, c => c.Deleted is null);
        Assert.Empty(_store.Snapshot().Categories);
    }
}
