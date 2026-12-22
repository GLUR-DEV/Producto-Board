namespace TaskBoard.Core;

public static class KnownCategories
{
    /// <summary>Offered in the card editors: the remembered ones plus any still used by a card or daily task.</summary>
    public static List<string> ForPicker(BoardDocument board) =>
        Sorted(board.Categories.Where(c => !c.Removed).Select(c => c.Name)
            .Concat(board.Cards.Concat(board.DailyTasks).Where(c => c.Deleted is null).Select(c => c.Category)));

    /// <summary>Only the remembered ones, which are the ones that can be removed.</summary>
    public static List<string> Stored(BoardDocument board) =>
        Sorted(board.Categories.Where(c => !c.Removed).Select(c => c.Name));

    private static List<string> Sorted(IEnumerable<string> names) =>
        names.Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}
