namespace TaskBoard.Core;

/// <summary>The presets offered by the frequency drop-down in the settings.</summary>
public enum DailyFrequency
{
    Daily,
    Weekdays,
    Weekly,
    Custom
}

/// <summary>
/// The last scheduled moment that was dealt with, and the schedule it belonged to. Kept in the board file on the PC, so a
/// moment that passed while Task Board was closed is noticed later. Never synced or exported.
/// </summary>
/// <param name="At">Local wall clock time without a zone, so that travelling does not repeat a run.</param>
public sealed record DailyRun(DateTime At, List<DayOfWeek> Days, string Time);

/// <summary>
/// When the daily tasks are added to TODO: which weekdays, and at what time of day. Shared by the PC and
/// phone settings; only the PC runs it.
/// </summary>
public static class DailySchedule
{
    /// <summary>Default time of day: just past midnight (12:01 AM).</summary>
    public static readonly TimeSpan DefaultTime = new(0, 1, 0);

    /// <summary>A run later than this after its scheduled moment is reported as late.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);

    /// <summary>Monday first, the order the day boxes are shown in.</summary>
    public static readonly DayOfWeek[] Week =
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    };

    private static readonly DayOfWeek[] Workdays = Week.Take(5).ToArray();

    public static List<DayOfWeek> AllDays() => Week.ToList();

    public static List<DayOfWeek> WeekdaysOnly() => Workdays.ToList();

    /// <summary>The board's schedule, with the defaults for whatever was never set.</summary>
    public static (List<DayOfWeek> Days, TimeSpan Time) Of(BoardDocument board) =>
        (board.DailyDays.Value ?? AllDays(),
         ParseTime(board.DailyTime.Value));

    private static TimeSpan ParseTime(string? text) =>
        TimeSpan.TryParseExact(text, @"hh\:mm", null, out var time) ? time : DefaultTime;

    /// <summary>The way the board file holds the time: 24 hour hh:mm.</summary>
    public static string ToText(TimeSpan time) => time.ToString(@"hh\:mm");

    public static string ShortName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Mon",
        DayOfWeek.Tuesday => "Tue",
        DayOfWeek.Wednesday => "Wed",
        DayOfWeek.Thursday => "Thu",
        DayOfWeek.Friday => "Fri",
        DayOfWeek.Saturday => "Sat",
        _ => "Sun"
    };

    /// <summary>Which drop-down preset a set of ticked days corresponds to.</summary>
    public static DailyFrequency Classify(IEnumerable<DayOfWeek> days)
    {
        var set = days.ToHashSet();
        if (set.Count == 7) return DailyFrequency.Daily;
        if (set.Count == 5 && Workdays.All(set.Contains)) return DailyFrequency.Weekdays;
        if (set.Count == 1) return DailyFrequency.Weekly;
        return DailyFrequency.Custom;
    }

    /// <summary>The latest scheduled moment that is at or before <paramref name="now"/>, or null if there is none.</summary>
    public static DateTime? LastOccurrence(DateTime now, IReadOnlyCollection<DayOfWeek> days, TimeSpan time)
    {
        if (days.Count == 0) return null;
        for (int back = 0; back <= 7; back++)
        {
            var day = now.Date.AddDays(-back);
            if (!days.Contains(day.DayOfWeek)) continue;
            var at = day + time;
            if (at <= now) return at;
        }
        return null;
    }

    /// <summary>
    /// The scheduled moment that still has to be run, or null, and what to remember once that is done. Of several missed
    /// moments only the latest counts. A new schedule never makes up a moment that already passed.
    /// </summary>
    public static (DateTime? Due, DailyRun Next) Check(BoardDocument board, DateTime now)
    {
        now = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);
        var (days, time) = Of(board);
        var last = LastOccurrence(now, days, time);
        var next = new DailyRun(last ?? now, days, ToText(time));

        if (board.DailyRun is not { } run)
        {
            // A board from before 1.4.0: a run was missed if every daily card on it is older than the latest moment
            var copies = board.Cards.Where(c => c.Deleted is null && c.DailySourceId is not null).ToList();
            bool missed = last is { } moment && copies.Count > 0 && copies.All(c => c.DueDate < DateOnly.FromDateTime(moment));
            return (missed ? last : null, next);
        }
        // Written while the PC's clock was far ahead. Waiting for that date would stop the daily tasks.
        if (run.At > now.AddDays(1)) return (null, next);

        // By the schedule it was written under, so a moment missed just before a change is still made up
        if (LastOccurrence(now, run.Days, ParseTime(run.Time)) is { } at && at > run.At) return (at, next);
        bool same = run.Time == next.Time && run.Days.ToHashSet().SetEquals(next.Days);
        return (null, same ? run : next);
    }

    /// <summary>Plain-words description, for example "every weekday at 12:01 AM".</summary>
    public static string Describe(IReadOnlyCollection<DayOfWeek> days, TimeSpan time)
    {
        string when = Classify(days) switch
        {
            DailyFrequency.Daily => "every day",
            DailyFrequency.Weekdays => "every weekday",
            DailyFrequency.Weekly => "every " + days.First(),
            _ => "on " + string.Join(", ", Week.Where(days.Contains).Select(ShortName))
        };
        return $"{when} at {DateTime.Today.Add(time):h:mm tt}";
    }
}
