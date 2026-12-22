using System.Text.RegularExpressions;

namespace TaskBoard.Core;

/// <summary>
/// Checks a resource address by its text only, with the desktop's rules. The phone cannot use
/// Path.IsPathFullyQualified, because on Android that follows Unix paths.
/// </summary>
public static class ResourceAddress
{
    private static readonly Regex Variable = new(@"^%[^%\\/:*?""<>|]+%", RegexOptions.CultureInvariant);
    private static readonly Regex Rooted = new(@"^(?:[A-Za-z]:[\\/]|[\\/]{2})", RegexOptions.CultureInvariant);

    /// <summary>Trims the text and drops one pair of surrounding quotes.</summary>
    public static string Clean(string? value)
    {
        string text = (value ?? "").Trim();
        return text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1].Trim() : text;
    }

    /// <summary>An absolute http:// or https:// address without spaces.</summary>
    public static bool IsWeb(string? value)
    {
        string text = Clean(value);
        return text.Length > 0 && !text.Any(char.IsWhiteSpace)
            && Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>Has the shape of a full Windows path. Whether it exists is only found out on the PC.</summary>
    public static bool LooksLikePath(string? value)
    {
        string text = Clean(value);
        if (text.Length == 0 || IsWeb(text) || text.Any(c => c == '|' || char.IsControl(c))) return false;
        if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.IsFile;
        return Rooted.IsMatch(text) || Variable.IsMatch(text);
    }
}
