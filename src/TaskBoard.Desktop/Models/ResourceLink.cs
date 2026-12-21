using GitHubRepo = TaskBoard.Core.GitHubRepo;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace TaskBoard.Models;

/// <summary>
/// A labelled resource attached to a card: a web link or a file/folder path
/// (a card can hold up to <see cref="MaxPerCard"/>).
/// </summary>
public sealed class ResourceLink
{
    public const int MaxPerCard = 5;
    public const int MaxLabelLength = 24;
    public const int MaxUrlLength = 300;

    public string Label { get; set; } = "";

    /// <summary>An http:// or https:// address, or a file or folder path (the property keeps its 0.3.0 name).</summary>
    public string Url { get; set; } = "";

    public ResourceLink Clone() => new() { Label = Label, Url = Url };
}

/// <summary>What happened when a resource was opened.</summary>
internal enum OpenResult
{
    Opened,

    /// <summary>The person chose not to run a program or script.</summary>
    Declined,

    /// <summary>A file or folder that does not exist (or an undefined %VARIABLE%).</summary>
    NotFound,

    /// <summary>Windows or the browser could not open it.</summary>
    Failed
}

/// <summary>Helpers for resource addresses: web links and file or folder paths.</summary>
internal static partial class ResourceOpener
{
    /// <summary>File types that run code when opened. Clicking one asks for confirmation first.</summary>
    private static readonly HashSet<string> ProgramExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
        ".msi", ".msp", ".scr", ".cpl", ".hta", ".reg", ".lnk", ".url", ".pif", ".jar", ".appref-ms"
    };

    /// <summary>A path that starts with a %VARIABLE%, which can only be expanded when it is clicked.</summary>
    [GeneratedRegex(@"^%[^%\\/:*?""<>|]+%")]
    private static partial Regex LeadingVariable();

    /// <summary>Trims the text and removes one pair of surrounding quotes: "C:\My Folder" becomes C:\My Folder.</summary>
    public static string Clean(string? value)
    {
        string text = (value ?? "").Trim();
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
            text = text[1..^1].Trim();
        return text;
    }

    /// <summary>True for an absolute http:// or https:// address without spaces.</summary>
    public static bool IsValidUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsWhiteSpace)) return false;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>
    /// The full local path a value stands for, or null when it is not one. Accepts C:\folder\file, \\server\share,
    /// file:// addresses and %VARIABLE% forms. Only the text is checked: the disk is never touched, so a path
    /// to something that does not exist is still a path.
    /// </summary>
    public static string? ResolvePath(string? value)
    {
        string text = Clean(value);
        if (text.Length == 0) return null;

        if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsFile) return null;
            text = uri.LocalPath;
        }
        else if (text.Contains('%'))
        {
            text = Environment.ExpandEnvironmentVariables(text);
        }

        if (text.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
        return Path.IsPathFullyQualified(text) ? text : null;
    }

    /// <summary>
    /// True when the text looks like a full file or folder path. A path that starts with a %VARIABLE% that is not
    /// defined (yet) still counts; it is reported as not found when it is clicked.
    /// </summary>
    public static bool IsValidPath(string? value)
    {
        string text = Clean(value);
        if (ResolvePath(text) is not null) return true;
        return LeadingVariable().IsMatch(text) && text.IndexOfAny(Path.GetInvalidPathChars()) < 0;
    }

    /// <summary>True for a web link or a file/folder path: anything a resource can hold.</summary>
    public static bool IsValidTarget(string? value) => IsValidUrl(Clean(value)) || IsValidPath(value);

    /// <summary>True when the value is a file or folder path rather than a web link.</summary>
    public static bool IsPath(string? value) => !IsValidUrl(Clean(value)) && IsValidPath(value);

    /// <summary>True when the file would run code if opened (see <see cref="ProgramExtensions"/>).</summary>
    public static bool IsProgram(string path) => ProgramExtensions.Contains(Path.GetExtension(path));

    /// <summary>The text shown for a resource: its label, or its address when the label is empty.</summary>
    public static string DisplayText(ResourceLink link) =>
        string.IsNullOrWhiteSpace(link.Label) ? link.Url.Trim() : link.Label.Trim();

    /// <summary>
    /// Opens a web link in the default browser, or a file or folder with its default app (a folder opens in
    /// Explorer). A missing file or folder is only found out here, not when the card is saved.
    /// </summary>
    /// <param name="value">The stored address.</param>
    /// <param name="confirmProgram">Asked before a program or script is run; return false to cancel.</param>
    public static OpenResult TryOpen(string? value, Func<string, bool> confirmProgram)
    {
        string text = Clean(value);
        if (IsValidUrl(text)) return Start(text) ? OpenResult.Opened : OpenResult.Failed;
        if (!IsValidPath(text)) return OpenResult.Failed;

        string? path = ResolvePath(text);
        if (path is null) return OpenResult.NotFound;       // an undefined %VARIABLE%

        bool isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path)) return OpenResult.NotFound;

        if (!isFolder && IsProgram(path) && !confirmProgram(path)) return OpenResult.Declined;

        return Start(path) ? OpenResult.Opened : OpenResult.Failed;
    }

    /// <summary>Opens github.com/owner/repo in the default browser. Returns false if that failed.</summary>
    public static bool TryOpenRepo(string repo)
    {
        if (!GitHubRepo.IsValid(repo)) return false;
        return Start(GitHubRepo.ToUrl(repo));
    }

    private static bool Start(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
