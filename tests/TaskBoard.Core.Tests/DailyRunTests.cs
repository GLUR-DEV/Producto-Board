using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.Core.Tests;

public class DailyRunTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTime Now = Friday;
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Now, DateTimeKind.Utc));
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static readonly DateTime Friday = new(2026, 12, 25, 8, 0, 0);
    private readonly Clock _clock = new();
    private BoardStore _store;

    /// <summary>Weekdays at 9:00, first seen on Friday at 8:00, with one daily task.</summary>
    public DailyRunTests()
    {
        _store = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub, _clock);
        _store.SetSchedule(DailySchedule.WeekdaysOnly(), "09:00");
        _store.AddDaily(new CardRecord { Title = "A", Category = "C" });
    }

    private (DateTime At, int Added)? Run(DateTime now)
    {
        _clock.Now = now;
        return _store.RunDaily(now);
    }

    private List<CardRecord> Cards() => _store.Snapshot().Cards.Where(c => c.Deleted is null).ToList();

    /// <summary>Closes and opens the app: only what is in the board file is left.</summary>
    private void Restart()
    {
        var doc = BoardSerializer.Deserialize(_store.ToJson(), new HybridClock("abcd1234", _clock), _ => ResourceKind.Web, []);
        _store = new BoardStore(doc, StoreRole.Hub, _clock);
    }

    [Fact]
    public void Runs_once_at_the_set_time()
    {
        Assert.Null(Run(Friday.AddMinutes(59)));
        Assert.Equal((Friday.AddHours(1), 1), Run(Friday.AddHours(1)));
        Assert.Null(Run(Friday.AddHours(1).AddSeconds(15)));
        Restart();
        Assert.Null(Run(Friday.AddHours(5)));
        Assert.Single(Cards());
    }

    [Fact]
    public void A_run_missed_while_closed_is_made_up_on_a_later_day()
    {
        Restart();
        var saturday = Friday.AddDays(1);
        Assert.Equal((Friday.AddHours(1), 1), Run(saturday));
        Assert.Equal(DateOnly.FromDateTime(saturday), Cards().Single().DueDate);
        Assert.Null(Run(saturday.AddDays(1)));
        Assert.Equal((Friday.AddDays(3).AddHours(1), 1), Run(Friday.AddDays(3).AddHours(2)));
    }

    [Fact]
    public void Several_missed_runs_add_one_set()
    {
        Run(Friday.AddHours(1));
        Restart();
        Assert.Equal((Friday.AddDays(20).AddHours(1), 1), Run(Friday.AddDays(20).AddHours(2))); // a Thursday
        Assert.Single(Cards());
        Assert.Null(Run(Friday.AddDays(20).AddHours(3)));
    }

    [Theory]
    [InlineData(CardStatus.Todo)]
    [InlineData(CardStatus.Doing)]
    [InlineData(CardStatus.Done)]
    public void Old_cards_go_from_every_column_and_other_cards_stay(CardStatus column)
    {
        var own = _store.AddCard(new CardRecord { Title = "Own", Category = "C", IsSameDay = true });
        Run(Friday.AddHours(1));
        var old = Cards().Single(c => c.DailySourceId is not null).Id;
        _store.SetStatus(old, column, new DateOnly(2026, 12, 25));
        Run(Friday.AddDays(3).AddHours(1));
        Assert.DoesNotContain(Cards(), c => c.Id == old);
        Assert.Equal(CardStatus.Todo, Cards().Single(c => c.DailySourceId is not null).Status);
        Assert.Contains(Cards(), c => c.Id == own);
    }

    [Fact]
    public void The_card_of_a_deleted_task_goes_at_the_next_run_even_when_no_task_is_left()
    {
        Run(Friday.AddHours(1));
        _store.Delete(_store.Snapshot().DailyTasks.Single().Id, daily: true);
        Assert.Single(Cards());
        Assert.Equal(0, Run(Friday.AddDays(3).AddHours(1))!.Value.Added);
        Assert.Empty(Cards());
    }

    [Fact]
    public void A_new_schedule_does_not_make_up_a_time_that_passed()
    {
        Run(Friday.AddHours(1));
        _clock.Now = Friday.AddHours(6);
        _store.SetSchedule(DailySchedule.AllDays(), "13:00");
        Assert.Null(Run(Friday.AddHours(6)));
        Assert.NotNull(Run(Friday.AddDays(1).AddHours(5)));
    }

    [Fact]
    public void A_schedule_set_just_before_its_time_runs_even_when_first_checked_after_it()
    {
        Run(Friday.AddHours(1));
        _clock.Now = Friday.AddHours(6).AddSeconds(50);
        _store.SetSchedule(null, "14:01");
        Assert.NotNull(Run(Friday.AddHours(6).AddSeconds(65)));
    }

    [Fact]
    public void A_schedule_from_the_phone_counts_as_new_and_keeps_the_last_run()
    {
        Run(Friday.AddHours(1));
        var phone = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client, _clock);
        phone.MergeFrom(_store.GetChangesSince(0));
        Assert.Null(phone.Snapshot().DailyRun);
        _clock.Now = Friday.AddHours(6);
        phone.AddCategory("X");
        _store.MergeFrom(phone.GetChangesSince(0));
        Assert.NotNull(_store.Snapshot().DailyRun);
        Assert.Null(Run(Friday.AddHours(6)));
        phone.SetSchedule(null, "13:00");
        _store.MergeFrom(phone.GetChangesSince(0));
        Assert.Null(Run(Friday.AddHours(7)));
    }

    [Fact]
    public void A_run_missed_before_the_schedule_changed_is_still_made_up()
    {
        _clock.Now = Friday.AddHours(2);
        _store.SetSchedule(null, "17:00");
        Assert.Equal((Friday.AddHours(1), 1), Run(Friday.AddHours(2)));
        Assert.Null(Run(Friday.AddHours(3)));
        Assert.Equal((Friday.AddHours(9), 1), Run(Friday.AddHours(9)));
    }

    [Fact]
    public void A_wrong_clock_far_ahead_does_not_stop_later_runs()
    {
        Run(Friday.AddYears(3).AddHours(5));
        Assert.Null(Run(Friday));
        Assert.NotNull(Run(Friday.AddHours(1)));
    }

    [Fact]
    public void Turning_the_clock_back_an_hour_does_not_repeat_a_run()
    {
        Run(Friday.AddHours(1).AddMinutes(5));
        Assert.Null(Run(Friday.AddMinutes(5)));
        Assert.Null(Run(Friday.AddHours(1).AddMinutes(1)));
    }

    [Theory]
    [InlineData(24, true)]  // yesterday's card
    [InlineData(25, false)] // already added today
    public void A_board_from_before_1_4_0_is_judged_by_its_cards(int day, bool runs)
    {
        var doc = _store.Snapshot();
        doc.DailyRun = null;
        doc.Cards.Add(new CardRecord { Title = "A", DailySourceId = doc.DailyTasks[0].Id, DueDate = new(2026, 12, day) });
        _store = new BoardStore(doc, StoreRole.Hub, _clock);
        Assert.Equal(runs, Run(Friday.AddHours(3)) is not null);
        Assert.Null(Run(Friday.AddHours(4)));
    }

    [Fact]
    public void The_last_run_is_not_exported() =>
        Assert.DoesNotContain("dailyRun", BoardSerializer.Serialize(_store.Snapshot(), forExport: true));

    [Fact]
    public void Its_card_shows_daily_and_is_never_overdue()
    {
        Run(Friday.AddHours(1));
        var card = Cards().Single();
        var later = new DateOnly(2026, 12, 27);
        Assert.Equal(("Daily", false), (CardDisplay.From(card, later).DateText, CardDisplay.From(card, later).IsOverdue));
        _store.SetStatus(card.Id, CardStatus.Done, new DateOnly(2026, 12, 25));
        Assert.Equal("Done 25 Dec 2026", CardDisplay.From(Cards().Single(), later).DateText);
    }
}
