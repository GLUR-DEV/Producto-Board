using System.Text.RegularExpressions;

namespace TaskBoard.Core;

/// <summary>What a card shows about its Git repository. Read on the PC when needed; never saved or synced.</summary>
/// <param name="Branch">The branch checked out in the project folder, or the default branch on GitHub.</param>
/// <param name="Tag">The latest tag, or empty when there is none.</param>
/// <param name="Changed">Files with uncommitted changes. Null for GitHub, which cannot know.</param>
public sealed record RepoInfo(string Branch, string Tag, int? Changed)
{
    private static readonly Regex VersionTag = new(@"^[vV]?\d", RegexOptions.CultureInvariant);

    public bool FromGitHub => Changed is null;

    /// <summary>What follows the branch on a card, such as "  |  v1.3.1  |  4 changed".</summary>
    public string Rest => (Tag.Length > 0 ? $"  |  {Tag}" : "")
        + (Changed switch { null => "", 0 => "  |  no changes", int n => $"  |  {n} changed" });

    /// <summary>The lines in the card view.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            var lines = new List<string>
            {
                FromGitHub ? $"Default branch on GitHub: {Branch}" : $"Branch: {Branch}",
                $"Latest tag: {(Tag.Length > 0 ? Tag : "none")}"
            };
            if (Changed is int n) lines.Add($"Uncommitted changes: {(n == 0 ? "none" : n == 1 ? "1 file" : $"{n} files")}");
            return lines;
        }
    }

    /// <summary>Reads "git status --porcelain=v2 --branch". Null when that is not what the text is.</summary>
    public static RepoInfo? FromStatus(string status, string tag)
    {
        string commit = "", branch = "";
        int changed = 0;
        foreach (string line in LinesOf(status))
        {
            if (line.StartsWith("# branch.oid ")) commit = line[13..];
            else if (line.StartsWith("# branch.head ")) branch = line[14..];
            else if (!line.StartsWith('#')) changed++;
        }
        if (branch.Length == 0) return null;
        if (branch == "(detached)") branch = $"detached at {commit[..Math.Min(7, commit.Length)]}";
        return new(branch, tag.Trim(), changed);
    }

    /// <summary>
    /// Reads "git ls-remote --symref" with the newest version first. Null when there is no default branch.
    /// Tags like "nightly" only count when no tag looks like a version.
    /// </summary>
    public static RepoInfo? FromRemote(string refs)
    {
        const string head = "ref: refs/heads/", tag = "refs/tags/";
        string branch = "";
        var tags = new List<string>();
        foreach (string line in LinesOf(refs))
        {
            if (line.Split('\t') is not [var value, var name]) continue;
            if (name == "HEAD" && value.StartsWith(head)) branch = value[head.Length..];
            else if (name.StartsWith(tag) && !name.EndsWith("^{}")) tags.Add(name[tag.Length..]);
        }
        return branch.Length == 0 ? null : new(branch, tags.Find(t => VersionTag.IsMatch(t)) ?? tags.FirstOrDefault() ?? "", null);
    }

    private static string[] LinesOf(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
