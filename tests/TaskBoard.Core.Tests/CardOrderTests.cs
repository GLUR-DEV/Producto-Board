using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class CardOrderTests
{
    private static readonly DateOnly Today = new(2026, 12, 28);
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Hub);

    private Guid Add(string title, Priority priority = Priority.Medium, int due = 0, bool daily = false)
    {
        var card = new CardRecord { Title = title, Category = "C", Priority = priority, DueDate = Today.AddDays(due) };
        return daily ? _store.AddDaily(card) : _store.AddCard(card);
    }

    private static string Column(BoardStore store, CardStatus status = CardStatus.Todo) =>
        string.Join(" ", SortRules.Column(store.Snapshot().Cards, status).Select(c => c.Title));
    private string Column(CardStatus status = CardStatus.Todo) => Column(_store, status);
    private string Daily() => string.Join(" ", SortRules.Daily(_store.Snapshot().DailyTasks).Select(c => c.Title));

    private void Edit(Guid id, Action<CardRecord> change)
    {
        CardRecord Read() => _store.Snapshot().Cards.Single(c => c.Id == id);
        var after = Read();
        change(after);
        _store.Update(Read(), after);
    }

    [Fact]
    public void Without_moving_anything_the_order_is_priority_due_title()
    {
        Add("d", due: 2); Add("c", due: 1); Add("b", due: 1); Add("a", Priority.High, 9);
        Assert.Equal("a b c d", Column());
        Assert.All(_store.Snapshot().Cards, c => Assert.Null(c.Place));
    }

    [Fact]
    public void Cards_move_one_place_and_stop_at_the_edge_of_their_priority()
    {
        Add("h", Priority.High);
        var a = Add("a"); Add("b"); var c = Add("c");
        Add("l", Priority.Low);
        Assert.True(_store.MoveCard(c, up: true));
        Assert.Equal("h a c b l", Column());
        Assert.False(_store.MoveCard(a, up: true));
        Assert.True(_store.MoveCard(a, up: false));
        Assert.True(_store.MoveCard(a, up: false));
        Assert.False(_store.MoveCard(a, up: false));
        Assert.Equal("h c b a l", Column());
    }

    [Fact]
    public void A_card_dropped_among_another_priority_lands_at_the_nearest_allowed_place()
    {
        var h = Add("h", Priority.High);
        Add("a"); Add("b"); var c = Add("c");
        var l = Add("l", Priority.Low);
        Assert.True(_store.PlaceCard(c, h));
        Assert.Equal("h c a b l", Column());
        Assert.True(_store.PlaceCard(c, null));
        Assert.Equal("h a b c l", Column());
        Assert.False(_store.PlaceCard(c, l));   // where it is already
        Assert.False(_store.PlaceCard(c, Guid.NewGuid())); // the neighbour has gone
        Assert.Equal(Priority.Medium, _store.Snapshot().Cards.Single(x => x.Id == c).Priority);
    }

    [Fact]
    public void A_new_card_goes_before_the_first_that_is_due_later()
    {
        var a = Add("a", due: 1); Add("b", due: 5);
        _store.PlaceCard(a, null);      // b(5) a(1)
        Add("x", due: 3);
        Assert.Equal("x b a", Column());
        Add("y", due: 5);
        Assert.Equal("x b a y", Column());
    }

    [Fact]
    public void A_new_priority_or_due_date_places_a_card_again_for_good()
    {
        Add("a", due: 1); Add("b", due: 2); var c = Add("c", due: 3);
        _store.PlaceCard(c, _store.Snapshot().Cards[0].Id);
        Assert.Equal("c a b", Column());
        Edit(c, x => x.Title = "C");
        Assert.Equal("C a b", Column());
        Edit(c, x => x.Priority = Priority.Low);
        Assert.Equal("a b C", Column());
        Edit(c, x => x.Priority = Priority.Medium);
        Assert.Equal("a b C", Column());  // the old place does not come back
    }

    [Fact]
    public void Dropping_in_another_column_moves_the_card_to_that_place()
    {
        var a = Add("a"); var b = Add("b"); var c = Add("c");
        foreach (var id in new[] { a, b }) _store.SetStatus(id, CardStatus.Doing, Today);
        Assert.True(_store.PlaceCard(c, b, column: CardStatus.Doing, today: Today));
        Assert.Equal("a c b", Column(CardStatus.Doing));
        _store.SetStatus(c, CardStatus.Todo, Today);
        _store.SetStatus(c, CardStatus.Doing, Today);
        Assert.Equal("a b c", Column(CardStatus.Doing));
    }

    [Fact]
    public void Done_is_free_and_newly_completed_cards_go_on_top()
    {
        var a = Add("a", Priority.High); var b = Add("b", Priority.Low); var c = Add("c");
        _store.SetStatus(a, CardStatus.Done, Today);
        _store.SetStatus(b, CardStatus.Done, Today.AddDays(1));
        Assert.Equal("b a", Column(CardStatus.Done));
        Assert.True(_store.MoveCard(b, up: false));
        Assert.Equal("a b", Column(CardStatus.Done));
        _store.SetStatus(c, CardStatus.Done, Today);
        Assert.Equal("c a b", Column(CardStatus.Done));
        Edit(b, x => x.Priority = Priority.High);
        Assert.Equal("c a b", Column(CardStatus.Done));
    }

    [Fact]
    public void Only_the_moved_card_is_sent_once_the_others_have_a_place()
    {
        Add("a"); Add("b"); Add("c"); var d = Add("d");
        _store.MoveCard(d, up: true);
        long seen = _store.Snapshot().Cards.Max(c => c.Seq!.Value);
        _store.MoveCard(d, up: true);
        Assert.Equal("d", Assert.Single(_store.GetChangesSince(seen).Cards).Title);
        for (int i = 0; i < 200; i++) _store.MoveCard(d, up: i % 2 == 0); // runs out of fractions now and then
        Assert.Equal("a d b c", Column());
    }

    [Fact]
    public void The_order_survives_saving_and_reaches_the_other_device_both_ways()
    {
        var a = Add("a"); Add("b"); Add("c");
        _store.PlaceCard(a, null);
        var phone = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client);
        phone.MergeFrom(_store.GetChangesSince(0));
        Assert.Equal("b c a", Column(phone));
        phone.MoveCard(a, up: true);
        _store.MergeFrom(phone.GetChangesSince(0));
        Assert.Equal("b a c", Column());
        var saved = BoardSerializer.Deserialize(_store.ToJson(), new HybridClock("abcd1234"), _ => ResourceKind.Web, []);
        Assert.Equal("b a c", Column(new BoardStore(saved, StoreRole.Hub)));
    }

    [Fact]
    public void Moves_are_not_logged_as_conflicts()
    {
        var a = Add("a"); Add("b");
        var phone = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client);
        phone.MergeFrom(_store.GetChangesSince(0));
        phone.MoveCard(a, up: false);
        Assert.Empty(_store.MergeFrom(phone.GetChangesSince(0)));
        Assert.Equal("b a", Column());
    }

    [Fact]
    public void Daily_cards_are_added_in_the_order_of_the_daily_list()
    {
        Add("a", daily: true); Add("b", daily: true); var c = Add("c", daily: true);
        _store.ReplaceDailyCopies(Today);
        Assert.Equal("a b c", Column());
        Assert.True(_store.MoveCard(c, up: true, daily: true));
        Assert.True(_store.MoveCard(c, up: true, daily: true));
        Assert.Equal("c a b", Daily());
        Assert.Equal("a b c", Column());  // from the next run on
        _store.ReplaceDailyCopies(Today.AddDays(1));
        Assert.Equal("c a b", Column());
        _store.MoveCard(_store.Snapshot().Cards.First(x => x.Title == "b" && x.Deleted is null).Id, up: true);
        Assert.Equal("c b a", Column());
        _store.ReplaceDailyCopies(Today.AddDays(2));
        Assert.Equal("c a b", Column());
        Add("d", daily: true);
        Assert.Equal("c a b d", Daily());
    }
}
