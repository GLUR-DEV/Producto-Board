using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class StepsTests
{
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Hub);
    private readonly Guid _card;

    public StepsTests() => _card = _store.AddCard(new CardRecord { Title = "card" });

    private CardRecord Card => _store.Snapshot().Cards.Single(c => c.Id == _card);
    private string Order => string.Join("", Steps.Live(Card).Select(s => s.Text));
    private Guid Add(string text, string prompt = "") => _store.AddStep(_card, text, prompt)!.Value;

    [Fact]
    public void AddsTicksEditsAndDeletes()
    {
        var id = Add(" one\r\ntwo ", "a\r\nb ");
        Assert.Equal("one two", Steps.Live(Card)[0].Text);
        Assert.Equal("a\nb", Steps.Live(Card)[0].Prompt);
        Assert.True(_store.SetStepDone(_card, id, true));
        Assert.Equal("1/1 step", Steps.Progress(Card));
        Assert.True(_store.EditStep(_card, id, "x", null));
        Assert.Equal(("x", "a\nb"), (Steps.Live(Card)[0].Text, Steps.Live(Card)[0].Prompt));
        Assert.True(_store.DeleteStep(_card, id));
        Assert.Equal("", Steps.Progress(Card));
        Assert.False(_store.EditStep(_card, id, "y", null));
    }

    [Fact]
    public void RefusesEmptyTextAndMoreThanTheLimit()
    {
        Assert.Null(_store.AddStep(_card, "  "));
        for (int i = 0; i < Limits.Steps; i++) Add("s");
        Assert.Null(_store.AddStep(_card, "one too many"));
    }

    [Fact]
    public void MovesKeepWorkingHoweverOften()
    {
        Add("a");
        Add("b");
        var c = Add("c");
        _store.MoveStep(_card, c, up: false);
        Assert.Equal("abc", Order);
        for (int i = 0; i < 200; i++) // halves the gap until there is no room left
        {
            _store.MoveStep(_card, Steps.Live(Card)[2].Id, up: true);
            Assert.Equal(i % 2 == 0 ? "acb" : "abc", Order);
        }
        _store.MoveStep(_card, Steps.Live(Card)[1].Id, up: true);
        Assert.Equal("bac", Order);
    }

    [Fact]
    public void ADraggedStepLandsBeforeAnotherOrAtTheEnd()
    {
        Guid a = Add("a"), b = Add("b"), c = Add("c"), d = Add("d");
        _store.PlaceStep(_card, d, a);
        Assert.Equal("dabc", Order);
        _store.PlaceStep(_card, d, c);
        Assert.Equal("abdc", Order);
        _store.PlaceStep(_card, a, null);
        Assert.Equal("bdca", Order);

        // Dropped where it was, or before one that has gone: nothing changes and nothing is sent
        long version = _store.Version;
        _store.PlaceStep(_card, d, c);
        _store.PlaceStep(_card, d, d);
        _store.PlaceStep(_card, a, null);
        _store.PlaceStep(_card, a, Guid.NewGuid());
        Assert.Equal(("bdca", version), (Order, _store.Version));
        for (int i = 0; i < 200; i++) _store.PlaceStep(_card, Steps.Live(Card)[2].Id, Steps.Live(Card)[1].Id);
        Assert.Equal("bdca", Order);
        _store.DeleteStep(_card, b);
        Assert.False(_store.PlaceStep(_card, b, null));
    }

    [Fact]
    public void ADragOnlyRestampsTheStepThatMoved()
    {
        Guid a = Add("a"), b = Add("b"), c = Add("c");
        string Stamp(Guid id) => Card.Steps.Single(s => s.Id == id).Stamps["order"];
        var (first, second, third) = (Stamp(a), Stamp(b), Stamp(c));
        _store.PlaceStep(_card, c, b);
        Assert.Equal((first, second), (Stamp(a), Stamp(b)));
        Assert.NotEqual(third, Stamp(c));
    }

    [Fact]
    public void EditingTheCardKeepsItsSteps()
    {
        Add("a");
        // The editors know nothing of steps, so theirs are empty
        Assert.True(_store.Update(new CardRecord { Id = _card, Title = "card" }, new CardRecord { Id = _card, Title = "new" }));
        Assert.Equal(("new", "a"), (Card.Title, Order));
    }

    [Fact]
    public void DailyCopiesStartUnticked()
    {
        var task = _store.AddDaily(new CardRecord { Title = "daily" });
        _store.AddStep(task, "a", "prompt", daily: true);
        _store.ReplaceDailyCopies(new DateOnly(2026, 12, 23));
        CardRecord Copy() => _store.Snapshot().Cards.Single(c => c.DailySourceId == task && c.Deleted is null);
        var first = Copy();
        Assert.Equal("prompt", Assert.Single(first.Steps).Prompt);
        _store.SetStepDone(first.Id, first.Steps[0].Id, true);
        _store.ReplaceDailyCopies(new DateOnly(2026, 12, 24));
        Assert.Equal("0/1 step", Steps.Progress(Copy()));
        Assert.Equal("1 step", Steps.Progress(_store.Snapshot().DailyTasks[0], daily: true));
    }

    [Fact]
    public void StepsAreSavedAndDeletedOnesAreNotExported()
    {
        Add("keep", "p");
        _store.DeleteStep(_card, Add("gone"));
        BoardDocument Load(string json) =>
            BoardSerializer.Deserialize(json, new HybridClock("a1b2c3d4"), _ => ResourceKind.Path, new());
        var saved = Load(_store.ToJson()).Cards[0];
        Assert.Equal(2, saved.Steps.Count);
        Assert.Equal("p", Steps.Live(saved)[0].Prompt);
        Assert.Single(Load(BoardSerializer.Serialize(_store.Snapshot(), forExport: true)).Cards[0].Steps);
        Assert.Empty(Load("""{"version":4,"cards":[{"title":"old","dueDate":"2026-12-23"}]}""").Cards[0].Steps);
    }
}
