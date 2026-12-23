namespace TaskBoard.Core;

/// <summary>The folder on the PC in which a card's prompts are run.</summary>
public static class ProjectFolder
{
    public const string Invalid = "Use a full folder path (like C:\\Code\\project).";

    /// <summary>Only the text is checked. Whether the folder exists is found out on the PC when a prompt is run.</summary>
    public static bool IsValid(string? value) =>
        ResourceAddress.LooksLikePath(value) && !ResourceAddress.Clean(value).StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    /// <summary>For a new card: the folder set most recently on a card in the same category, or empty.</summary>
    public static string ForCategory(BoardDocument board, string? category)
    {
        string name = (category ?? "").Trim();
        if (name.Length == 0) return "";
        return board.Cards.Concat(board.DailyTasks)
            .Where(c => c.Deleted is null && c.Folder.Length > 0 && c.Category.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            .MaxBy(c => c.Stamps.GetValueOrDefault("folder", ""), StringComparer.Ordinal)?.Folder ?? "";
    }
}
