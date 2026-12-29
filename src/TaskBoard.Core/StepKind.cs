using System.Text.RegularExpressions;

namespace TaskBoard.Core;

/// <summary>What the prompt of a step on a card with a GitHub repository is for. It decides the phrase that is added.</summary>
public enum StepKind { None, Scope, Code, Audit }

/// <summary>The version and prompt of a step on a card with a GitHub repository.</summary>
public static class StepPrompt
{
    public const string VersionError = "Use a version like 1.4 or 1.4.1, or leave it empty.";

    /// <summary>In the order they are offered.</summary>
    public static readonly IReadOnlyList<StepKind> Kinds = [StepKind.Scope, StepKind.Code, StepKind.Audit, StepKind.None];

    private static readonly Regex Version = new(@"^[0-9]{1,5}(\.[0-9]{1,5}){1,2}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Titled = new(@"^([0-9.]+) - (.*)\z", RegexOptions.CultureInvariant);
    private static readonly Regex OnlyVersion = new(@"^[0-9.]+( -?)?\z", RegexOptions.CultureInvariant);

    /// <summary>Two or three numbers. Empty is not valid here; it stands for no version.</summary>
    public static bool IsVersion(string text) => Version.IsMatch(text);

    /// <summary>The version of the last step that has one, or empty.</summary>
    public static string LastVersion(CardRecord card) => Steps.Live(card).FindLast(s => s.Version.Length > 0)?.Version ?? "";

    public static string FirstLine(string version, string text) =>
        version.Length == 0 ? text : text.Length == 0 ? version : $"{version} - {text}";

    /// <summary>The version and text, then the phrase of this kind and those that are on by default.</summary>
    public static string Create(BoardDocument board, string version, string text, StepKind kind)
    {
        var phrases = Phrases.InPrompt(board);
        var own = Phrases.Of(kind, board);
        string prompt = FirstLine(version, text);
        foreach (var phrase in phrases.Where(p => p.OnByDefault || p.Id == own?.Id))
            prompt = Phrases.Add(prompt, phrase.Text, phrases.Select(p => p.Text).ToList());
        return prompt;
    }

    /// <summary>Takes a first line apart again. Null while its version is half typed or its text is still missing.</summary>
    public static (string Version, string Text)? ReadFirstLine(string line)
    {
        line = line.TrimStart();
        if (OnlyVersion.IsMatch(line.TrimEnd())) return null;
        if (Titled.Match(line) is not { Success: true } match) return ("", line.Trim());
        string version = match.Groups[1].Value, text = match.Groups[2].Value.Trim();
        return IsVersion(version) && text.Length > 0 ? (version, text) : null;
    }
}
