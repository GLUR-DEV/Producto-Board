using System.Globalization;
using System.Text.RegularExpressions;

namespace TaskBoard.Core;

/// <summary>
/// How medication is put into words. Times always show AM or PM in English, because some languages leave it out and
/// 8:00 could then be either.
/// </summary>
public static partial class MedText
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// <summary>The units offered; the person can also type another.</summary>
    public static readonly IReadOnlyList<string> Units = ["tablet", "capsule", "ml", "drop", "puff", "unit"];

    public static string Time(TimeOnly time) => time.ToString("h:mm tt", Plain);
    public static string Time(DateTimeOffset time) => time.ToString("h:mm tt", Plain);
    public static string Date(DateOnly day) => day.ToString("ddd d MMM", Plain);
    public static string Number(decimal number) => number.ToString("0.###", Plain);

    public static string Day(DateOnly day, DateOnly today) => (today.DayNumber - day.DayNumber) switch
    {
        0 => $"Today, {Date(day)}",
        1 => $"Yesterday, {Date(day)}",
        _ => day.Year == today.Year ? Date(day) : day.ToString("ddd d MMM yyyy", Plain)
    };

    /// <summary>For example "2 tablets". A unit the person typed is left as it is.</summary>
    public static string Amount(decimal amount, string unit) =>
        $"{Number(amount)} {(amount > 1 && unit is ("tablet" or "capsule" or "drop" or "puff" or "unit" or "piece") ? unit + "s" : unit)}";

    /// <summary>For example "2 tablets (10 mg each)".</summary>
    public static string Dose(decimal amount, string unit, string strength) =>
        Amount(amount, unit) + (strength.Length == 0 ? "" : amount > 1 ? $" ({strength} each)" : $" ({strength})");

    public static string State(DoseRecord dose) => dose.State switch
    {
        DoseState.Taken => dose.At is { } at ? $"Taken {Time(at)}" : "Taken",
        DoseState.Skipped => "Skipped",
        _ => "Missed"
    };

    /// <summary>
    /// Reads an amount with a point or a comma. At most two decimals, or three after a zero, so that "1,000" is refused
    /// instead of being read as one.
    /// </summary>
    public static bool TryNumber(string? text, decimal max, out decimal number)
    {
        number = 0;
        string clean = (text ?? "").Trim().Replace(',', '.');
        return Digits().IsMatch(clean) && decimal.TryParse(clean, NumberStyles.AllowDecimalPoint, Plain, out number) && number <= max;
    }

    [GeneratedRegex(@"^(\d{1,5}(\.\d{1,2})?|0?\.\d{1,3})$")]
    private static partial Regex Digits();

    /// <summary>
    /// Reads a typed time: "8 am", "8:30pm" or "20:30". One that could be morning or evening, such as "8" or "8:30", is refused
    /// instead of guessed.
    /// </summary>
    public static bool TryTime(string? text, out TimeOnly time)
    {
        time = default;
        if (TypedTime().Match((text ?? "").Trim()) is not { Success: true } match) return false;
        int hour = int.Parse(match.Groups["h"].Value, Plain), minute = match.Groups["m"].Success ? int.Parse(match.Groups["m"].Value, Plain) : 0;
        if (minute > 59) return false;
        if (match.Groups["half"].Success)
        {
            if (hour is < 1 or > 12) return false;
            hour = hour % 12 + (char.ToLowerInvariant(match.Groups["half"].Value[0]) == 'p' ? 12 : 0);
        }
        else if (!match.Groups["m"].Success || hour is (> 0 and < 13) or > 23) return false;
        time = new(hour, minute);
        return true;
    }

    [GeneratedRegex(@"^(?<h>\d{1,2})([:.](?<m>\d{2}))?\s*((?<half>[ap])\.?(m\.?)?)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TypedTime();

    /// <summary>For example "8:00 AM and 8:00 PM, every weekday".</summary>
    public static string Schedule(MedRecord med)
    {
        if (med.AsNeeded) return "As needed";
        if (med.Times.Count == 0 || med.Days.Count == 0) return "No times";
        string times = Join(med.Times.Select(t => Time(t.At)).ToList());
        string days = DailySchedule.Classify(med.Days) switch
        {
            DailyFrequency.Daily => "every day",
            DailyFrequency.Weekdays => "every weekday",
            DailyFrequency.Weekly => $"every {med.Days[0]}",
            _ => string.Join(", ", DailySchedule.Week.Where(med.Days.Contains).Select(DailySchedule.ShortName))
        };
        return $"{times}, {days}";
    }

    /// <summary>What is left and until when, or an empty text when stock is not counted.</summary>
    public static string Stock(MedRecord med, IReadOnlyCollection<DoseRecord> history, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (MedSchedule.Stock(med, history) is not { } left) return "";
        string text = $"{Amount(left, med.Unit)} left";
        if (MedSchedule.DaysLeft(med, history, now, zone) is not { } days) return text;
        if (days < 0) return $"{text}, not enough for {(med.AsNeeded ? "a dose" : "today")}";
        if (days >= 400) return $"{text}, enough for over a year";
        if (days == 0 && !med.AsNeeded) return $"{text}, enough for today";
        return med.AsNeeded ? $"{text}, about {days} {(days == 1 ? "day" : "days")} at recent use"
            : $"{text}, enough until {Date(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime).AddDays(days))}";
    }

    public static string Join(IReadOnlyList<string> parts) =>
        parts.Count < 2 ? string.Concat(parts) : $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}";
}
