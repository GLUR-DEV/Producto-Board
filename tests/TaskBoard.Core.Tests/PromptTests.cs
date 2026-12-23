using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

/// <summary>Phrases, the project folder, and running and queueing prompts.</summary>
public class PromptTests
{
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Hub);
    private static readonly string[] All = { "A.", "B.", "C." };

    private (Guid Card, Guid Step) Step(string prompt = "p", string folder = "", string category = "Work")
    {
        var card = _store.AddCard(new CardRecord { Title = "card", Category = category, Folder = folder });
        return (card, _store.AddStep(card, "step", prompt)!.Value);
    }

    [Fact]
    public void PhrasesGoAtTheEndOnePerLineInListOrder()
    {
        string text = Phrases.Add("do it\n", "C.", All);
        Assert.Equal("do it\n\nC.", text);
        text = Phrases.Add(text, "A.", All);
        text = Phrases.Add(text, "B.", All);
        Assert.Equal("do it\n\nA.\nB.\nC.", text);
        Assert.Equal(text, Phrases.Add(text, "B.", All));
        Assert.Equal("do it\n\nA.\nC.", Phrases.Remove(text, "B."));
        Assert.Equal("do it", Phrases.Remove("do it\r\n\r\nA.", "A."));
        Assert.Equal("A.", Phrases.Add("", "A.", All));
    }

    [Fact]
    public void AnEditedPhraseIsKept()
    {
        Assert.False(Phrases.IsIn("do it\n\nA. Now.", "A."));
        Assert.Equal("do it\n\nA. Now.", Phrases.Remove("do it\n\nA. Now.", "A."));
    }

    [Fact]
    public void PhrasesCanBeChangedMovedAndRemoved()
    {
        List<PhraseRecord> Live() => Phrases.Live(_store.Snapshot());
        Assert.Equal(4, Live().Count);
        Assert.All(Live(), p => Assert.False(p.OnByDefault));
        _store.MovePhrase(Live()[3].Id, up: true);
        Assert.StartsWith("Plan", Live()[2].Name);
        Assert.True(_store.EditPhrase(Live()[0].Id, "x", "one\r\ntwo", true));
        Assert.Equal("one two", Live()[0].Text);
        var gone = Live()[0].Id;
        _store.RemovePhrase(gone);
        Assert.False(_store.EditPhrase(gone, "x", "y", false));
        Assert.DoesNotContain(Live(), p => p.Id == gone);
        for (int i = 3; i < Limits.Phrases; i++) Assert.True(_store.AddPhrase($"n{i}", "t", false));
        Assert.False(_store.AddPhrase("full", "t", false));
        Assert.Equal(3 + Limits.Phrases - 3, new BoardStore(_store.Snapshot(), StoreRole.Hub).Snapshot().Phrases.Count(p => !p.Removed));
    }

    [Fact]
    public void TheQueueAsksOncePerRequest()
    {
        var (card, step) = Step();
        var queue = new PromptQueue();
        Assert.Empty(queue.Pending(_store.Snapshot()));
        _store.SetStepQueued(card, step, true);
        Assert.Equal(step, Assert.Single(queue.Pending(_store.Snapshot())).StepId);
        queue.Later(step);
        Assert.Empty(queue.Pending(_store.Snapshot()));
        Assert.Single(new PromptQueue().Pending(_store.Snapshot())); // after a restart
        _store.SetStepQueued(card, step, false);
        Assert.Empty(queue.Pending(_store.Snapshot()));
        _store.SetStepQueued(card, step, true);
        Assert.Single(queue.Pending(_store.Snapshot()));
    }

    [Fact]
    public void AQueuedPromptWaitsUntilItIsRunOrHasGone()
    {
        var (card, step) = Step();
        int Waiting() => PromptQueue.All(_store.Snapshot()).Count;
        _store.SetStepQueued(card, step, true);
        _store.SetStepDone(card, step, true);
        _store.SetStatus(card, CardStatus.Done, new DateOnly(2026, 12, 23));
        _store.EditStep(card, step, null, "newer");
        Assert.Equal("newer", Assert.Single(PromptQueue.All(_store.Snapshot())).Prompt);
        _store.MarkStepRun(card, step, DateTimeOffset.UtcNow);
        Assert.Equal(0, Waiting());

        _store.SetStepQueued(card, step, true);
        _store.EditStep(card, step, null, "");
        Assert.Equal(0, Waiting());
        _store.SetStepQueued(card, step, true); // no prompt
        Assert.Equal(0, Waiting());

        var (other, second) = Step();
        _store.SetStepQueued(other, second, true);
        _store.Delete(other);
        Assert.Equal(0, Waiting());
    }

    [Fact]
    public void ANewCardGetsTheLatestFolderOfItsCategory()
    {
        Step(folder: "C:\\one");
        var (card, _) = Step(folder: "C:\\two");
        Step(folder: "C:\\other", category: "Home");
        Step();
        string Folder(string category) => ProjectFolder.ForCategory(_store.Snapshot(), category);
        Assert.Equal("C:\\two", Folder(" work"));
        Assert.Equal("", Folder("new"));
        _store.SetFolder(card, "C:\\three");
        Assert.Equal("C:\\three", Folder("Work"));
        Assert.True(ProjectFolder.IsValid("C:\\three"));
        Assert.False(ProjectFolder.IsValid("https://example.com"));
        Assert.False(ProjectFolder.IsValid("three"));
    }

    [Fact]
    public void CopiesInheritTheFolderButNotTheRunState()
    {
        var task = _store.AddDaily(new CardRecord { Title = "daily", Folder = "C:\\daily" });
        _store.AddStep(task, "a", "p", daily: true);
        _store.ReplaceDailyCopies(new DateOnly(2026, 12, 23));
        var copy = _store.Snapshot().Cards.Single();
        Assert.Equal("C:\\daily", copy.Folder);

        _store.SetStepQueued(copy.Id, copy.Steps[0].Id, true);
        var file = BoardSerializer.Deserialize(BoardSerializer.Serialize(_store.Snapshot(), forExport: true),
            new HybridClock("a1b2c3d4"), _ => ResourceKind.Path, new());
        Assert.Equal(4, file.Phrases.Count);
        var other = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub);
        other.Import(file, cards: true, dailyTasks: false, schedule: false);
        Assert.Empty(PromptQueue.All(other.Snapshot())); // an import must not ask to run things
    }
}
