using System.Text.RegularExpressions;

namespace TaskBoard.Core;

/// <summary>Helpers for the optional "owner/repo" GitHub field. Shared by the desktop and phone editors.</summary>
public static class GitHubRepo
{
    private static readonly Regex Pattern = new(
        @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/(?!\.{1,2}\z)[A-Za-z0-9._-]{1,100}\z",
        RegexOptions.CultureInvariant);

    public static bool IsValid(string? value) => !string.IsNullOrEmpty(value) && Pattern.IsMatch(value);

    public static string ToUrl(string repo) => "https://github.com/" + repo;
}
