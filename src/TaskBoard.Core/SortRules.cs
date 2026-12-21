namespace TaskBoard.Core;

/// <summary>Shared by PC and phone so both show the same order. Ordinal, so culture cannot change it.</summary>
public static class SortRules
{
    public static IEnumerable<CardRecord> Column(IEnumerable<CardRecord> cards, CardStatus status)
    {
        var live = cards.Where(c => c.Deleted is null && c.Status == status);
        var first = status == CardStatus.Done
            ? live.OrderByDescending(c => c.CompletedDate)
            : live.OrderBy(c => c.Priority).ThenBy(c => c.DueDate);
        return first.ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id);
    }

    public static IEnumerable<CardRecord> Daily(IEnumerable<CardRecord> tasks) =>
        tasks.Where(c => c.Deleted is null)
            .OrderBy(c => c.Priority)
            .ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Id);
}
