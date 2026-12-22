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
/// When the daily tasks are added to TODO: which weekdays, and at what time of day. Shared by the PC and
/// phone settings; only the PC runs it.
/// </summary>
public static class DailySchedule
{
    /// <summary>Default time of day: just past midnight (12:01 AM).</summary>
    public static readonly TimeSpan DefaultTime = new(0, 1, 0);

    /// <summary>
    /// A scheduled moment is only acted on if it was noticed this soon after it passed. Later than that means
    /// the app was not running (or the PC was asleep) at that time, and that run is skipped.
    /// </summary>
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
         TimeSpan.TryParseExact(board.DailyTime.Value, @"hh\:mm", null, out var time) ? time : DefaultTime);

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
