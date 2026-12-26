namespace TaskBoard.Core;

/// <summary>
/// Shared by PC and phone so both show the same order. Ordinal, so culture cannot change it. TODO, DOING and the daily
/// tasks are grouped by priority, and cards placed by hand keep their order within it. DONE has one free order.
/// </summary>
public static class SortRules
{
    public static IEnumerable<CardRecord> Column(IEnumerable<CardRecord> cards, CardStatus status)
    {
        var live = cards.Where(c => c.Deleted is null && c.Status == status).ToList();
        if (status != CardStatus.Done)
            return live.GroupBy(c => c.Priority).OrderBy(g => g.Key).SelectMany(g => Group(g, daily: false));
        // Newly completed cards go on top of the ones that were placed
        return live.Where(c => !IsPlaced(c, false)).OrderByDescending(c => c.CompletedDate)
            .ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id).Concat(Placed(live, false));
    }

    public static IEnumerable<CardRecord> Daily(IEnumerable<CardRecord> tasks) =>
        tasks.Where(c => c.Deleted is null).GroupBy(c => c.Priority).OrderBy(g => g.Key).SelectMany(g => Group(g, daily: true));

    /// <summary>
    /// The cards of one priority. One that was not placed by hand goes before the first that is due later, or at the end.
    /// Daily tasks have no due date.
    /// </summary>
    private static List<CardRecord> Group(IEnumerable<CardRecord> cards, bool daily)
    {
        var all = cards.ToList();
        var result = Placed(all, daily).ToList();
        var others = all.Where(c => !IsPlaced(c, daily));
        others = daily ? others.OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase)
            : others.OrderBy(c => c.DueDate).ThenBy(c => c.DailyRank ?? -1).ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase);
        foreach (var card in ((IOrderedEnumerable<CardRecord>)others).ThenBy(c => c.Id))
        {
            int at = daily ? -1 : result.FindIndex(c => c.DueDate > card.DueDate);
            result.Insert(at < 0 ? result.Count : at, card);
        }
        return result;
    }

    private static IEnumerable<CardRecord> Placed(IEnumerable<CardRecord> cards, bool daily) =>
        cards.Where(c => IsPlaced(c, daily)).OrderBy(c => c.Place!.Order).ThenBy(c => c.Id);

    /// <summary>
    /// A place counts only where it was given. After a move to another column, or outside DONE a new priority or due date,
    /// the card finds its own place again, also when that change came from another device.
    /// </summary>
    public static bool IsPlaced(CardRecord card, bool daily) => card.Place is { } place && place.Column == card.Status
        && (card.Status == CardStatus.Done || (place.Priority == card.Priority && (daily || place.Due == card.DueDate)));

    /// <summary>The nearest position where a card may go: outside DONE it stays with its own priority.</summary>
    /// <param name="others">The priorities of the other cards, as shown.</param>
    /// <param name="at">The wanted position among those others.</param>
    /// <param name="free">True for DONE.</param>
    public static int Allowed(IReadOnlyList<Priority> others, Priority own, int at, bool free) =>
        free ? Math.Clamp(at, 0, others.Count) : Math.Clamp(at, others.Count(p => p < own), others.Count(p => p <= own));
}
