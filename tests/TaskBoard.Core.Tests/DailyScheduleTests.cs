using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class DailyScheduleTests
{
    private static readonly TimeSpan Nine = new(9, 0, 0);

    [Fact]
    public void Classify_names_the_preset_that_fits_the_days()
    {
        Assert.Equal(DailyFrequency.Daily, DailySchedule.Classify(DailySchedule.AllDays()));
        Assert.Equal(DailyFrequency.Weekdays, DailySchedule.Classify(DailySchedule.WeekdaysOnly()));
        Assert.Equal(DailyFrequency.Weekly, DailySchedule.Classify([DayOfWeek.Sunday]));
        Assert.Equal(DailyFrequency.Custom, DailySchedule.Classify([DayOfWeek.Monday, DayOfWeek.Sunday]));
    }

    [Fact]
    public void Of_uses_the_defaults_until_something_is_set()
    {
        var store = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client);
        var (days, time) = DailySchedule.Of(store.Snapshot());
        Assert.Equal(7, days.Count);
        Assert.Equal(DailySchedule.DefaultTime, time);

        store.SetSchedule([DayOfWeek.Friday], DailySchedule.ToText(new TimeSpan(17, 5, 0)));
        (days, time) = DailySchedule.Of(store.Snapshot());
        Assert.Equal(new[] { DayOfWeek.Friday }, days);
        Assert.Equal(new TimeSpan(17, 5, 0), time);
    }

    [Fact]
    public void Setting_one_part_leaves_the_other_unstamped()
    {
        var store = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client);
        var before = store.Snapshot();
        store.SetSchedule(null, "09:00");
        var after = store.Snapshot();
        Assert.Equal("09:00", after.DailyTime.Value);
        Assert.Equal(before.DailyDays.Stamp, after.DailyDays.Stamp);
        Assert.Null(after.DailyDays.Value);

        store.SetSchedule([DayOfWeek.Monday], null);
        Assert.Equal(after.DailyTime.Stamp, store.Snapshot().DailyTime.Stamp);
        Assert.Equal(new[] { DayOfWeek.Monday }, store.Snapshot().DailyDays.Value);
    }

    [Fact]
    public void Last_occurrence_is_the_latest_scheduled_moment_already_passed()
    {
        var tuesday = new DateTime(2026, 12, 22, 8, 0, 0); // before 9:00
        Assert.Equal(new DateTime(2026, 12, 21, 9, 0, 0), DailySchedule.LastOccurrence(tuesday, DailySchedule.AllDays(), Nine));
        Assert.Equal(new DateTime(2026, 12, 22, 9, 0, 0),
            DailySchedule.LastOccurrence(tuesday.AddHours(2), DailySchedule.AllDays(), Nine));
    }
}
