namespace TaskBoard.Core;

/// <summary>An open VS Code window.</summary>
/// <param name="Open">What to open to bring the window forward: its folder or workspace file.</param>
/// <param name="Folders">The folders that are open in it.</param>
/// <param name="HasChat">A Claude Code chat is open in it, and a prompt can be put there.</param>
/// <param name="Pipe">Where DevAssist listens in this window, or null when it does not.</param>
public sealed record CodeWindow(string Open, IReadOnlyList<string> Folders, bool HasChat = false, string? Pipe = null)
{
    /// <summary>
    /// The windows that fit a project folder best: the same folder, else the nearest folder inside it, else the nearest
    /// one around it. More than one means that they fit equally well. A whole drive only fits itself.
    /// </summary>
    public static List<CodeWindow> Best(string folder, IEnumerable<CodeWindow> windows)
    {
        var ranked = windows.Select(w => (Window: w, Rank: w.Folders.Min(f => Rank(folder, f)))).Where(w => w.Rank is not null).ToList();
        var best = ranked.Min(w => w.Rank);
        return ranked.Where(w => w.Rank == best).Select(w => w.Window).ToList();
    }

    public static bool IsSame(string one, string two) => Rank(one, two) == 0;

    private const int Around = 1000; // after every folder inside, however deep

    /// <summary>0 is the same folder and higher is further away. Null does not fit.</summary>
    private static int? Rank(string wanted, string open)
    {
        string[] a = Parts(wanted), b = Parts(open);
        int shorter = Math.Min(a.Length, b.Length);
        if (shorter == 0 || !a.Take(shorter).SequenceEqual(b.Take(shorter), StringComparer.OrdinalIgnoreCase)) return null;
        if (a.Length == b.Length) return 0;
        if (shorter == 1) return null; // a whole drive
        return b.Length > a.Length ? b.Length - a.Length : Around + a.Length - b.Length;
    }

    private static string[] Parts(string path) =>
        path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
