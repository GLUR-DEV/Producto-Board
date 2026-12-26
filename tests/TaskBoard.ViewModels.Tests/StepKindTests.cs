using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class StepKindTests
{
    private const string Commit = "Do not commit or push. Leave the changes for me to review.";
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Hub);

    private string Scope => Phrases.Of(StepKind.Scope, _store.Snapshot())!.Text;

    private CardPageViewModel Open(string gitHub = "owner/repo") => Open(_store.AddCard(new CardRecord { Title = "t", Category = "c", GitHub = gitHub }));

    private CardPageViewModel Open(Guid id) =>
        new(_store, _store.Snapshot().Cards.Single(c => c.Id == id), false, a => a(), () => new DateOnly(2026, 12, 28));

    private static void Add(CardPageViewModel vm, string version, StepKind kind, string text = "Fix it")
    {
        (vm.NewVersion, vm.NewKind) = (version, kind);
        Assert.True(vm.AddStep(text));
    }

    [Fact]
    public void Scope_and_code_create_a_prompt_with_their_phrase()
    {
        using var vm = Open();
        Assert.True(vm.HasGitHub);
        Assert.Equal(("", StepKind.Scope), (vm.NewVersion, vm.NewKind));
        Add(vm, "1.4.1", StepKind.Code);
        Add(vm, "", StepKind.Scope);
        Add(vm, "1.5", StepKind.None);
        Assert.Equal([$"1.4.1 - Fix it\n\n{Commit}", $"Fix it\n\n{Scope}", ""], vm.Steps.Select(s => s.Prompt));
        Assert.Equal(["1.4.1 Code", " Scope", "1.5 "], vm.Steps.Select(s => $"{s.Version} {s.KindText}"));
    }

    [Fact]
    public void Phrases_on_by_default_are_added_once_and_a_removed_phrase_is_left_out()
    {
        var live = Phrases.Live(_store.Snapshot());
        _store.EditPhrase(live[0].Id, "Ask", "Ask me.", true);
        _store.EditPhrase(live[2].Id, "Commit", Commit, true);
        using var vm = Open();
        Add(vm, "1.4", StepKind.Code);
        Assert.Equal($"1.4 - Fix it\n\nAsk me.\n{Commit}", vm.Steps[0].Prompt);
        _store.RemovePhrase(live[2].Id);
        Add(vm, "1.4", StepKind.Code);
        Assert.Equal("1.4 - Fix it\n\nAsk me.", vm.Steps[1].Prompt);
    }

    [Theory]
    [InlineData("1", false)]
    [InlineData("v1.4", false)]
    [InlineData("1.4.", false)]
    [InlineData("1.4.1.2", false)]
    [InlineData("1.4", true)]
    [InlineData(" 1.4.1 ", true)]
    [InlineData("", true)]
    public void Only_versions_with_two_or_three_numbers(string version, bool ok)
    {
        using var vm = Open();
        vm.NewVersion = version;
        Assert.Equal(ok, vm.AddStep("a"));
        Assert.Equal(!ok, vm.HasStepError);
        Assert.Equal(ok ? 1 : 0, vm.Steps.Count);
    }

    [Fact]
    public void The_box_starts_with_the_last_version_used()
    {
        using var vm = Open();
        Add(vm, "1.4.1", StepKind.Code);
        Add(vm, "", StepKind.None);
        using var again = Open(vm.Id);
        Assert.Equal(("1.4.1", StepKind.Scope), (again.NewVersion, again.NewKind));
    }

    [Fact]
    public void Without_a_repository_steps_are_plain()
    {
        using var vm = Open("");
        Assert.False(vm.HasGitHub);
        Add(vm, "1.4", StepKind.Code);
        Assert.Equal(("", "", ""), (vm.Steps[0].Prompt, vm.Steps[0].Version, vm.Steps[0].KindText));
        Assert.False(vm.CreateStepEditor(vm.Steps[0].Id)!.HasVersionAndKind);
    }

    [Fact]
    public void The_editor_updates_the_parts_that_were_not_edited()
    {
        using var vm = Open();
        Add(vm, "1.4", StepKind.Scope);
        var editor = vm.CreateStepEditor(vm.Steps[0].Id)!;
        editor.Prompt += "\nMy own line";
        editor.Kind = StepKind.Code;
        foreach (string typed in new[] { "1.4.", "1.4.2" }) editor.Version = typed;
        Assert.StartsWith("1.4.2 - Fix it\n", editor.Prompt);
        Assert.Contains("My own line", editor.Prompt);
        Assert.Contains(Commit, editor.Prompt);
        Assert.DoesNotContain(Scope, editor.Prompt);
        Assert.Equal(SaveResult.Saved, editor.Save());
        Assert.Equal(("1.4.2", "Code"), (vm.Steps[0].Version, vm.Steps[0].KindText));

        editor = vm.CreateStepEditor(vm.Steps[0].Id)!;
        editor.Prompt = editor.Prompt.Replace("1.4.2 - Fix it", "Mine");
        editor.Version = "1.5";
        Assert.StartsWith("Mine\n", editor.Prompt);
        editor.Version = "x";
        Assert.Equal(SaveResult.Invalid, editor.Save());
    }

    [Fact]
    public void Choosing_a_kind_for_a_plain_step_creates_its_prompt_and_none_takes_it_back()
    {
        using var vm = Open();
        Add(vm, "1.4", StepKind.None);
        var editor = vm.CreateStepEditor(vm.Steps[0].Id)!;
        editor.Kind = StepKind.Scope;
        editor.Version = "1.6";
        editor.Kind = StepKind.Code;
        Assert.Equal($"1.6 - Fix it\n\n{Commit}", editor.Prompt);
        editor.Kind = StepKind.None;
        Assert.Equal("", editor.Prompt);
        Assert.True(editor.HasChanges); // the version
    }

    [Fact]
    public void Version_and_kind_sync_and_a_phone_edit_of_one_keeps_the_other()
    {
        using var vm = Open();
        Add(vm, "1.4", StepKind.Scope);
        var step = vm.Steps[0].Id;
        var phone = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client);
        phone.MergeFrom(_store.GetChangesSince(0));
        phone.EditStep(vm.Id, step, null, null, kind: StepKind.Code);
        _store.EditStep(vm.Id, step, null, null, version: "1.5");
        _store.MergeFrom(phone.GetChangesSince(0));
        Assert.Equal(("1.5", "Code"), (vm.Steps[0].Version, vm.Steps[0].KindText));
    }
}
