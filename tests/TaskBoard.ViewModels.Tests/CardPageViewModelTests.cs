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
    public void A_step_shows_its_run_and_sends_answers()
    {
        var id = _store.AddCard(new CardRecord { Title = "card", Folder = "C:\\card" });
        var step = _store.AddStep(id, "a", "p", false, "", StepKind.Audit)!.Value;
        using var vm = new CardPageViewModel(_store, _store.Snapshot().Cards[0], false, a => a(), () => Today, new PhoneAutorun(_store));
        var row = vm.Steps[0];
        Assert.False(row.CanAutorun); // the switch on the PC is off
        _store.SetAutorunPhone(true);
        Assert.True(row.CanAutorun);
        Assert.Contains("can't edit", vm.ConfirmText(step));
        Assert.Null(vm.Autorun(step));
        Assert.True(row is { IsActive: true, CanAutorun: false, RunState: "Sent" });
        _store.SaveRun(new RunRecord
        {
            StepId = step, CardId = id, State = RunState.Finished, Session = "s", Folder = "C:\\run", Note = "n",
            Messages = [new(false, "p", default), new(true, "Which?", default)]
        }, _store.Asks()[0]);
        Assert.True(row is { IsActive: false, CanAnswer: true, AsksForEdits: true, RunState: "Finished", RunNote: "n" });
        Assert.Equal("Please type an answer.", vm.SendAnswer(step));
        (row.Answer, row.AllowEdits) = ("The first", true);
        Assert.StartsWith("Folder: C:\\run\n\nClaude may change", vm.ConfirmText(step, answer: true));
        Assert.Null(vm.SendAnswer(step));
        Assert.True(row is { Answer: "", AllowEdits: false, CanAnswer: false });
        Assert.Equal("The first", row.Messages[^1].Text);
        Assert.True(_store.Asks()[0].AllowEdits);
        _store.SetFolder(id, "");
        Assert.Contains("no project folder", vm.Autorun(step));
    }

    [Fact]
    public void Daily_steps_cannot_be_ticked()
    {
        using var vm = Open(daily: true);
        vm.AddStep("a");
        Assert.False(vm.SetDone(vm.Steps[0].Id, true));
        Assert.False(vm.Steps[0].Done);
        Assert.Equal("Steps (1)", vm.StepsTitle);
        vm.AddStep("b");
        vm.PlaceStep(vm.Steps[1].Id, vm.Steps[0].Id);
        Assert.Equal(["b", "a"], vm.Steps.Select(s => s.Text));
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
        vm.PlaceStep(row.Id, null);
        Assert.Same(row, vm.Steps[1]);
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
    public void Add_prompt_starts_with_the_step_and_the_default_phrases()
    {
        using var vm = Open();
        vm.AddStep("do it");
        var id = vm.Steps[0].Id;
        Assert.Equal("", vm.CreateStepEditor(id)!.Prompt); // plain Edit
        var first = Phrases.Own(_store.Snapshot())[0];
        _store.EditPhrase(first.Id, first.Name, first.Text, onByDefault: true);
        var editor = vm.CreateStepEditor(id, addPrompt: true)!;
        Assert.Equal($"do it\n\n{first.Text}", editor.Prompt);
        Assert.True(editor.Phrases[0].IsOn);
        Assert.False(editor.HasChanges);
        Assert.Equal(SaveResult.Saved, editor.Save()); // unchanged still saves it
        Assert.Equal($"do it\n\n{first.Text}", vm.Steps[0].Prompt);
        Assert.Equal(vm.Steps[0].Prompt, vm.CreateStepEditor(id, addPrompt: true)!.Prompt);
    }

    [Fact]
    public void Ticks_follow_the_prompt()
    {
        using var vm = Open();
        vm.AddStep("a");
        var editor = vm.CreateStepEditor(vm.Steps[0].Id, addPrompt: true)!;
        var phrase = editor.Phrases[1];
        editor.SetPhrase(phrase, true);
        Assert.True(phrase.IsOn);
        editor.Prompt += " Really.";
        Assert.False(phrase.IsOn);
        editor.Prompt = new string('x', Limits.Prompt);
        editor.SetPhrase(phrase, true);
        Assert.False(phrase.IsOn);
        Assert.True(editor.HasError);
    }

    [Fact]
    public void Shows_the_queue_and_the_last_run()
    {
        using var vm = Open();
        vm.AddStep("a");
        var row = vm.Steps[0];
        _store.EditStep(vm.Id, row.Id, null, "p");
        vm.SetQueued(row.Id, true);
        Assert.True(row.IsQueued);
        Assert.Equal("0/1 step  |  Queued", vm.Display.StepsLine);
        _store.MarkStepRun(vm.Id, row.Id, new DateTimeOffset(new DateTime(2026, 12, 23, 18, 40, 0, DateTimeKind.Local)));
        Assert.False(row.IsQueued);
        Assert.Equal("Last run 23 Dec, 6:40 pm", row.LastRunText);
    }

    [Fact]
    public void Phrase_editor_refuses_doubles()
    {
        using var phrases = new PhrasesViewModel(_store, a => a());
        var editor = phrases.CreateEditor();
        (editor.Name, editor.Text) = ("new", phrases.Items[0].Text);
        Assert.Equal(SaveResult.Invalid, editor.Save());
        editor.Text = "something new";
        Assert.Equal(SaveResult.Saved, editor.Save());
        Assert.Equal("something new", phrases.Items[^1].Text);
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
