using System.Text.Json;

namespace TaskBoard.Core;

public enum MedShape { Tablet, Capsule, Liquid, Injection, Inhaler, Other }
public enum MedState { Active, Paused, Ended }

/// <summary>Undone means an answer was taken back while the dose could still be taken, so it counts as not answered.</summary>
public enum DoseState { Taken, Skipped, Missed, Undone }

/// <summary>One time of day. All times are on the phone's own clock.</summary>
/// <param name="Until">The dose can be taken until then. Null means the usual two hours. Earlier than At means the next day.</param>
/// <param name="From">Doses due before this moment do not count, so adding or changing a time never creates missed ones.</param>
public sealed record MedTime(TimeOnly At, TimeOnly? Until, decimal Amount, DateTimeOffset From = default);

/// <summary>A medication as the person entered it. Never changed in place, so snapshots can share it. The newest stamp wins, except that a removal always does.</summary>
public sealed record MedRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    /// <summary>What one piece is, such as "tablet". Doses and stock are counted in it.</summary>
    public string Unit { get; init; } = "tablet";
    /// <summary>Of one piece, such as "10 mg". Only shown.</summary>
    public string Strength { get; init; } = "";
    public string Instructions { get; init; } = "";
    /// <summary>Index in <see cref="MedLook.Colors"/>.</summary>
    public int Color { get; init; }
    public MedShape Shape { get; init; }
    public MedState State { get; init; }

    public bool AsNeeded { get; init; }
    /// <summary>For as needed.</summary>
    public decimal Amount { get; init; } = 1;
    public decimal? HoursApart { get; init; }
    public int? MaxPerDay { get; init; }

    public IReadOnlyList<DayOfWeek> Days { get; init; } = [];
    public IReadOnlyList<MedTime> Times { get; init; } = [];
    public DateOnly? Start { get; init; }
    public DateOnly? End { get; init; }

    public int RepeatMinutes { get; init; } = 10;
    public int RepeatCount { get; init; } = 3;

    /// <summary>What there was at StockFrom, plus refills since. Null when stock is not counted.</summary>
    public decimal? StockBase { get; init; }
    public DateTimeOffset StockFrom { get; init; }
    public int WarnDays { get; init; } = 7;

    public string Stamp { get; init; } = "";
    public bool Removed { get; init; }
    /// <summary>Its history went with it, on every device.</summary>
    public bool HistoryRemoved { get; init; }
    public long? Seq { get; init; }
}

/// <summary>
/// One answer, or a missed dose. It keeps the name and dose of that moment, so later changes to the medication do not
/// alter the past. A missed dose has no stamp, so any real answer from another device wins over it.
/// </summary>
public sealed record DoseRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid MedId { get; init; }
    public DateOnly Day { get; init; }
    /// <summary>Null for as needed.</summary>
    public TimeOnly? Due { get; init; }
    public string Name { get; init; } = "";
    public decimal Amount { get; init; }
    public string Unit { get; init; } = "";
    public string Strength { get; init; } = "";
    public DoseState State { get; init; }
    /// <summary>When it was taken, with the offset of that place.</summary>
    public DateTimeOffset? At { get; init; }
    public string Stamp { get; init; } = "";
    public bool Removed { get; init; }
    public long? Seq { get; init; }
}

/// <summary>Names one scheduled dose. The record of it gets an id made from this, so two devices that answer the same dose agree.</summary>
public readonly record struct DoseKey(Guid MedId, DateOnly Day, TimeOnly At)
{
    public override string ToString() => $"{MedId:N}|{Day:yyyyMMdd}|{At:HHmm}";

    public static DoseKey? Parse(string? text) =>
        text?.Split('|') is [var id, var day, var at] && Guid.TryParseExact(id, "N", out var med)
        && DateOnly.TryParseExact(day, "yyyyMMdd", out var date) && TimeOnly.TryParseExact(at, "HHmm", out var time)
            ? new(med, date, time) : null;

    public Guid RecordId =>
        new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ToString())).AsSpan(0, 16));
}

/// <summary>A dose that the schedule asks for, answered or not.</summary>
public sealed record Dose(MedRecord Med, MedTime Time, DateOnly Day, DateTimeOffset Due, DateTimeOffset Closes)
{
    public DoseKey Key => new(Med.Id, Day, Time.At);
}

/// <summary>When doses are due. Everything here is a pure calculation; nothing suggests a dose or a time.</summary>
public static class MedSchedule
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromHours(2);
    /// <summary>History is kept for a year.</summary>
    public const int KeepDays = 365;

    /// <summary>A time on the phone's clock as a real moment. One that the clock skips moves on; one that comes twice is the first.</summary>
    public static DateTimeOffset Instant(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(15);
        return new(local, zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local));
    }

    /// <summary>From this time to the medication's next one, around the clock. A window may not be longer.</summary>
    public static TimeSpan Gap(IEnumerable<TimeOnly> times, TimeOnly at) =>
        times.Where(t => t != at).Select(t => t - at).DefaultIfEmpty(TimeSpan.FromDays(1)).Min(); // TimeOnly subtracts around midnight

    private static DateTimeOffset Closes(MedRecord med, MedTime time, DateOnly day, DateTimeOffset due, TimeZoneInfo zone)
    {
        if (time.Until is not { } until)
        {
            var gap = Gap(med.Times.Select(t => t.At), time.At);
            return due + (gap < DefaultWindow ? gap : DefaultWindow);
        }
        var closes = Instant(until <= time.At ? day.AddDays(1) : day, until, zone);
        return closes > due ? closes : due.AddMinutes(15); // the whole window fell in an hour the clock skipped
    }

    /// <summary>What the schedule asks for from one day to another, both included, in no particular order.</summary>
    public static IEnumerable<Dose> Doses(MedRecord med, DateOnly from, DateOnly to, TimeZoneInfo zone)
    {
        if (med.Removed || med.AsNeeded || med.State != MedState.Active) yield break;
        if (med.Start > from) from = med.Start.Value;
        if (med.End < to) to = med.End.Value;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (!med.Days.Contains(day.DayOfWeek)) continue;
            foreach (var time in med.Times)
            {
                var due = Instant(day, time.At, zone);
                if (due >= time.From) yield return new(med, time, day, due, Closes(med, time, day, due, zone));
            }
        }
    }

    private static HashSet<Guid> Answered(IEnumerable<DoseRecord> history) =>
        history.Where(d => d.Due is not null && (d.Removed || d.State != DoseState.Undone)).Select(d => d.Id).ToHashSet();

    private static DateOnly Today(DateTimeOffset now, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

    /// <summary>Doses that can be taken now and have no answer, first due first.</summary>
    public static List<Dose> Open(IEnumerable<MedRecord> meds, IEnumerable<DoseRecord> history, DateTimeOffset now, TimeZoneInfo zone)
    {
        var (today, answered) = (Today(now, zone), Answered(history));
        return meds.SelectMany(m => Doses(m, today.AddDays(-1), today, zone))
            .Where(d => d.Due <= now && now < d.Closes && !answered.Contains(d.Key.RecordId))
            .OrderBy(d => d.Due).ThenBy(d => d.Med.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The first dose of a medication that is due later and has no answer yet, or null.</summary>
    public static Dose? Next(MedRecord med, IEnumerable<DoseRecord> history, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = Today(now, zone);
        if (med.Start > today) today = med.Start.Value;
        var answered = Answered(history.Where(d => d.MedId == med.Id));
        for (int ahead = 0; ahead <= 8; ahead++) // a week, and one more in case today's are answered
        {
            var day = today.AddDays(ahead);
            if (Doses(med, day, day, zone).Where(d => d.Due > now && !answered.Contains(d.Key.RecordId))
                    .MinBy(d => d.Due) is { } next) return next;
        }
        return null;
    }

    /// <summary>Doses whose time has passed without any record.</summary>
    public static List<Dose> Missing(IEnumerable<MedRecord> meds, IEnumerable<DoseRecord> history, DateTimeOffset now, TimeZoneInfo zone)
    {
        var (today, answered) = (Today(now, zone), Answered(history));
        var missing = new List<Dose>();
        foreach (var med in meds.Where(m => m.Times.Count > 0))
        {
            var oldest = today.AddDays(1 - KeepDays);
            var from = med.Times.Min(t => t.From);
            // A day early, because From may have been noted in another time zone
            var first = from.Year < 2000 ? oldest : DateOnly.FromDateTime(from.UtcDateTime).AddDays(-1);
            missing.AddRange(Doses(med, first > oldest ? first : oldest, today, zone)
                .Where(d => d.Closes <= now && !answered.Contains(d.Key.RecordId)));
        }
        return missing.OrderBy(d => d.Due).ToList();
    }

    /// <summary>
    /// For the PC: a missed dose that was only written down because its time passed, while the phone may know an answer that has not
    /// been synced yet. One that a person marked as missed has a stamp and is certain.
    /// </summary>
    public static bool IsUnsure(DoseRecord dose, MedRecord? med, DateTimeOffset knownUntil, TimeZoneInfo zone)
    {
        if (dose is not { State: DoseState.Missed, Stamp: "", Due: { } due }) return false;
        var at = Instant(dose.Day, due, zone);
        var closes = med?.Times.FirstOrDefault(t => t.At == due) is { } time ? Closes(med, time, dose.Day, at, zone) : at + DefaultWindow;
        return closes > knownUntil;
    }

    /// <summary>A medication that needs no more reminders: ended by hand, or its last day has passed.</summary>
    public static bool IsPast(MedRecord med, DateOnly today) => med.State == MedState.Ended || med.End < today;

    // ---- As needed ----------------------------------------------------------

    /// <summary>When the person's own limits allow the next one, or null when that is now. "Per day" counts any 24 hours.</summary>
    public static DateTimeOffset? NextAsNeeded(MedRecord med, IEnumerable<DoseRecord> history, DateTimeOffset now)
    {
        var taken = TakenTimes(med.Id, history).OrderDescending().ToList();
        DateTimeOffset? next = null;
        if (med.HoursApart is { } hours && taken.Count > 0) next = taken[0].AddHours((double)hours);
        if (med.MaxPerDay is { } max and > 0 && taken.Count >= max && taken[max - 1].AddDays(1) is var free && !(next > free)) next = free;
        return next > now ? next : null;
    }

    public static IEnumerable<DateTimeOffset> TakenTimes(Guid med, IEnumerable<DoseRecord> history) =>
        history.Where(d => d.MedId == med && d is { Removed: false, State: DoseState.Taken, At: not null }).Select(d => d.At!.Value);

    // ---- Stock --------------------------------------------------------------

    /// <summary>What is left, or null when stock is not counted. Worked out from the history, so corrections follow by themselves.</summary>
    public static decimal? Stock(MedRecord med, IEnumerable<DoseRecord> history) =>
        med.StockBase is { } start ? Math.Max(0, start - Used(med, history)) : null;

    /// <summary>Taken since the stock was last counted.</summary>
    internal static decimal Used(MedRecord med, IEnumerable<DoseRecord> history) => history
        .Where(d => d.MedId == med.Id && d is { Removed: false, State: DoseState.Taken } && d.At > med.StockFrom).Sum(d => d.Amount);

    /// <summary>
    /// Days after today that the stock lasts: 0 is for today only, -1 is not enough for today. Null when stock is not counted, when it is enough until the end date,
    /// or for as needed when there is no recent use to go by.
    /// </summary>
    public static int? DaysLeft(MedRecord med, IReadOnlyCollection<DoseRecord> history, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (Stock(med, history) is not { } left || med.State != MedState.Active) return null;
        var today = Today(now, zone);
        if (IsPast(med, today)) return null;
        if (med.AsNeeded)
        {
            if (left < med.Amount) return -1;
            decimal used = history.Where(d => d.MedId == med.Id && d is { Removed: false, State: DoseState.Taken } && d.At > now.AddDays(-30)).Sum(d => d.Amount);
            return used > 0 ? (int)Math.Min(9999, left / (used / 30)) : null;
        }
        var answered = Answered(history.Where(d => d.MedId == med.Id));
        var first = med.Start > today ? med.Start.Value : today;
        for (int days = 0; days < 400; days++)
        {
            var day = first.AddDays(days);
            if (day > med.End) return null;
            decimal need = Doses(med, day, day, zone).Where(d => d.Closes > now && !answered.Contains(d.Key.RecordId)).Sum(d => d.Time.Amount);
            if (need > left) return day.DayNumber - today.DayNumber - 1;
            left -= need;
        }
        return 400;
    }

    public static bool IsLow(MedRecord med, IReadOnlyCollection<DoseRecord> history, DateTimeOffset now, TimeZoneInfo zone) =>
        DaysLeft(med, history, now, zone) <= med.WarnDays;
}

/// <summary>The colours and shapes that tell medications apart. Paths are for a 24 by 24 square, filled even-odd.</summary>
public static class MedLook
{
    public static readonly IReadOnlyList<(string Name, string Hex)> Colors =
    [
        ("Blue", "#60A5FA"), ("Teal", "#2DD4BF"), ("Green", "#4ADE80"), ("Yellow", "#FACC15"),
        ("Orange", "#FB923C"), ("Red", "#F87171"), ("Pink", "#F472B6"), ("Purple", "#A78BFA")
    ];

    public static string Hex(int color) => Colors[Math.Clamp(color, 0, Colors.Count - 1)].Hex;

    public static string Path(MedShape shape) => shape switch
    {
        MedShape.Tablet => "M12,3 C17,3 21,7 21,12 C21,17 17,21 12,21 C7,21 3,17 3,12 C3,7 7,3 12,3 Z M6,11 L6,13 L18,13 L18,11 Z",
        MedShape.Capsule => "M7,7 L17,7 C19.8,7 22,9.2 22,12 C22,14.8 19.8,17 17,17 L7,17 C4.2,17 2,14.8 2,12 C2,9.2 4.2,7 7,7 Z M11.3,7 L11.3,17 L12.7,17 L12.7,7 Z",
        MedShape.Liquid => "M12,2 C12,2 5,11 5,15 C5,18.9 8.1,22 12,22 C15.9,22 19,18.9 19,15 C19,11 12,2 12,2 Z",
        MedShape.Injection => "M9,1 L15,1 L15,3 L13,3 L13,6 L16,6 L16,17 L13,17 L12.5,23 L11.5,23 L11,17 L8,17 L8,6 L11,6 L11,3 L9,3 Z M10,9 L10,10.2 L14,10.2 L14,9 Z M10,12 L10,13.2 L14,13.2 L14,12 Z",
        MedShape.Inhaler => "M6,2 L14,2 L14,13 L20,13 L20,21 L6,21 Z M8,4 L8,9 L12,9 L12,4 Z",
        _ => "M9,3 L15,3 L15,9 L21,9 L21,15 L15,15 L15,21 L9,21 L9,15 L3,15 L3,9 L9,9 Z"
    };
}

internal static class MedRules
{
    private static string Line(string? text, int max) => Limits.Cut((text ?? "").ReplaceLineEndings(" ").Trim(), max).Trim();
    private static decimal Amount(decimal amount) => Math.Clamp(amount, 0, Limits.MedAmount);

    /// <summary>Makes a record from a file, another device or an editor safe to use.</summary>
    public static MedRecord Clean(MedRecord med)
    {
        if (med.Removed) return new() { Id = med.Id, Removed = true, HistoryRemoved = med.HistoryRemoved, Stamp = med.Stamp ?? "", Seq = med.Seq };
        return med with
        {
            Name = Line(med.Name, Limits.MedName),
            Unit = Line(med.Unit, Limits.MedUnit) is { Length: > 0 } unit ? unit : "piece",
            Strength = Line(med.Strength, Limits.MedStrength),
            Instructions = Limits.Cut((med.Instructions ?? "").Trim(), Limits.MedInstructions),
            Color = Math.Clamp(med.Color, 0, MedLook.Colors.Count - 1),
            Shape = Enum.IsDefined(med.Shape) ? med.Shape : MedShape.Other,
            State = Enum.IsDefined(med.State) ? med.State : MedState.Paused,
            Amount = Amount(med.Amount),
            HoursApart = med.HoursApart is { } hours ? Math.Clamp(hours, 0, 24 * 7) : null,
            MaxPerDay = med.MaxPerDay is { } max ? Math.Clamp(max, 1, 99) : null,
            Days = (med.Days ?? []).Where(d => Enum.IsDefined(d)).Distinct().Order().ToList(),
            Times = (med.Times ?? []).Where(t => t is not null).Select(t => t with { At = Minute(t.At), Until = t.Until is { } u ? Minute(u) : null, Amount = Amount(t.Amount) })
                .DistinctBy(t => t.At).OrderBy(t => t.At).Take(Limits.MedTimes).ToList(),
            RepeatMinutes = Math.Clamp(med.RepeatMinutes, 1, 60),
            RepeatCount = Math.Clamp(med.RepeatCount, 0, 12),
            StockBase = med.StockBase is { } stock ? Math.Clamp(stock, -Limits.MedStock, Limits.MedStock) : null,
            WarnDays = Math.Clamp(med.WarnDays, 1, 90),
            Stamp = med.Stamp ?? "",
            HistoryRemoved = false
        };
        static TimeOnly Minute(TimeOnly t) => new(t.Hour, t.Minute);
    }

    public static DoseRecord Clean(DoseRecord dose) => dose with
    {
        Name = dose.Removed ? "" : Line(dose.Name, Limits.MedName),
        Unit = dose.Removed ? "" : Line(dose.Unit, Limits.MedUnit),
        Strength = dose.Removed ? "" : Line(dose.Strength, Limits.MedStrength),
        Amount = Amount(dose.Amount),
        State = Enum.IsDefined(dose.State) ? dose.State : DoseState.Missed,
        Stamp = dose.Stamp ?? ""
    };

    /// <summary>For the tie-break of equal stamps.</summary>
    public static string Show(MedRecord med) => JsonSerializer.Serialize(med with { Seq = null });
    public static string Show(DoseRecord dose) => JsonSerializer.Serialize(dose with { Seq = null });
}
