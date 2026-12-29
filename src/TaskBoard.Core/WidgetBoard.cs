namespace TaskBoard.Core;

/// <summary>One card in the list of a home screen widget.</summary>
/// <param name="Steps">"2/5", or empty without steps.</param>
public sealed record WidgetCard(Guid Id, string Title, Priority Priority, string DateText, bool IsOverdue, string Steps)
{
    /// <summary>One sentence for screen readers.</summary>
    public string AccessibleText => $"{Title}. {Priority} priority. {DateText}." + (Steps.Length > 0 ? $" {Steps} steps done." : "");
}

/// <summary>What a home screen widget shows of one column.</summary>
/// <param name="Count">All cards of the column, also those that are not in <paramref name="Cards"/>.</param>
/// <param name="StaleText">"Last synced 27 Dec, 6:40 pm" when that is long ago, otherwise empty.</param>
public sealed record WidgetBoard(CardStatus Column, int Count, int Overdue, string StaleText, IReadOnlyList<WidgetCard> Cards)
{
    /// <summary>DONE only grows, so its list is cut off. The app has the rest.</summary>
    public const int DoneCards = 20;
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    public const int MinOpacity = 40, MaxOpacity = 100, OpacityStep = 10;

    public string Title => NameOf(Column);
    public string CountText => Count == 1 ? "1 card" : $"{Count} cards";
    public string OverdueText => Overdue == 0 ? "" : $"{Overdue} overdue";
    public string MoreText => Count > Cards.Count ? $"{Count - Cards.Count} more in the app" : "";

    public static string NameOf(CardStatus column) => column.ToString().ToUpperInvariant();

    /// <param name="lastSync">Null when the phone is not paired or has not synced yet.</param>
    public static WidgetBoard From(BoardDocument board, CardStatus column, DateOnly today, DateTimeOffset? lastSync, DateTimeOffset now)
    {
        var cards = SortRules.Column(board.Cards, column).Select(c => (Record: c, Shown: ViewModels.CardDisplay.From(c, today))).ToList();
        return new(column, cards.Count, cards.Count(c => c.Shown.IsOverdue),
            IsStale(lastSync, now) ? $"Last synced {TimeText.DayAndTime(lastSync!.Value)}" : "",
            cards.Take(column == CardStatus.Done ? DoneCards : int.MaxValue)
                .Select(c => new WidgetCard(c.Record.Id, c.Shown.Title, c.Shown.Priority, c.Shown.DateText, c.Shown.IsOverdue,
                    Core.Steps.Count(c.Record)))
                .ToList());
    }

    public static bool IsStale(DateTimeOffset? lastSync, DateTimeOffset now) => lastSync is { } at && now - at >= StaleAfter;

    /// <summary>When the widget next changes by itself: at midnight, for the dates, or when the last sync becomes too long ago.</summary>
    public static DateTimeOffset NextChange(DateTimeOffset now, TimeZoneInfo zone, DateTimeOffset? lastSync)
    {
        var midnight = TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(1);
        while (zone.IsInvalidTime(midnight)) midnight = midnight.AddMinutes(15); // some zones skip midnight when summer time starts
        var next = new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));
        return lastSync + StaleAfter is { } stale && stale > now && stale < next ? stale : next;
    }

    /// <summary>The nearest opacity that the setup screen offers.</summary>
    public static int Opacity(int percent) =>
        Math.Clamp((int)Math.Round(percent / (double)OpacityStep) * OpacityStep, MinOpacity, MaxOpacity);
}

/// <summary>What a tap on the widget, or on the notification about a run, opens. It travels to the app as a taskboard:// address.</summary>
/// <param name="Card">Null opens the column.</param>
/// <param name="Step">The step to open in the card.</param>
public sealed record WidgetLink(CardStatus Column, Guid? Card = null, bool IsNew = false, Guid? Step = null)
{
    private const string Start = "taskboard://widget/", New = "new";

    public static readonly WidgetLink NewCard = new(CardStatus.Todo, IsNew: true);

    public override string ToString() => Start + (IsNew ? New : Card is { } id ? $"{Column}/{id}{(Step is { } step ? $"/{step}" : "")}" : $"{Column}");

    /// <summary>Null when it is another kind of address.</summary>
    public static WidgetLink? Parse(string? url)
    {
        if (url is null || !url.StartsWith(Start, StringComparison.OrdinalIgnoreCase)) return null;
        string[] parts = url[Start.Length..].Split('/');
        if (parts is [New]) return NewCard;
        if (!Enum.TryParse<CardStatus>(parts[0], true, out var column) || !Enum.IsDefined(column)) return null;
        return parts.Length switch
        {
            1 => new(column),
            2 when Guid.TryParse(parts[1], out var id) => new(column, id),
            3 when Guid.TryParse(parts[1], out var id) && Guid.TryParse(parts[2], out var step) => new(column, id, Step: step),
            _ => null
        };
    }
}
