namespace TaskBoard.Core;

/// <summary>A saved phrase that can be added to the end of a prompt. The newest stamp wins, for the phrase as a whole.</summary>
public sealed class PhraseRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";

    /// <summary>One line.</summary>
    public string Text { get; set; } = "";

    /// <summary>Ticked from the start when a prompt is added to a step.</summary>
    public bool OnByDefault { get; set; }
    public int Order { get; set; }
    public string Stamp { get; set; } = "";
    public bool Removed { get; set; }
    public long? Seq { get; set; }

    public PhraseRecord Clone() => (PhraseRecord)MemberwiseClone();
}

public static class Phrases
{
    private static Guid StarterId(int number) => new(number, 0x5442, 0x5048, new byte[8]);

    /// <summary>The kinds that have a set phrase, in the order they are shown.</summary>
    public static readonly IReadOnlyList<StepKind> SetKinds = [StepKind.Scope, StepKind.Code, StepKind.Audit];

    private static readonly Dictionary<StepKind, Guid> SetIds = new()
        { [StepKind.Scope] = StarterId(5), [StepKind.Code] = StarterId(3), [StepKind.Audit] = StarterId(6) };

    /// <summary>The kind this phrase is tied to, or None for one of the person's own.</summary>
    public static StepKind KindOf(Guid id) => SetKinds.FirstOrDefault(k => SetIds[k] == id);

    /// <summary>The wording a set phrase starts with.</summary>
    public static string Original(StepKind kind) => kind switch
    {
        StepKind.Scope => "Only scope this version. Ask me about anything unclear and do not guess. Do not change any code until I approve the scope.",
        StepKind.Code => "Do not commit or push. Leave the changes for me to review.",
        StepKind.Audit => "Audit this project for bugs, security problems, and code that is hard to maintain. "
            + "List what you find by severity, with the file and line, and suggest a fix for each. Do not guess and do not change any code.",
        _ => ""
    };

    /// <summary>The phrase for steps of this kind, as the person left it. Null for None.</summary>
    public static PhraseRecord? Of(StepKind kind, BoardDocument board) =>
        SetIds.TryGetValue(kind, out var id) ? board.Phrases.Find(p => p.Id == id) : null;

    /// <summary>
    /// What the list starts with. The ids are fixed and there is no stamp, so two devices that both add these end up
    /// with one of each, and any edit or removal wins over them.
    /// </summary>
    internal static IEnumerable<PhraseRecord> Starters()
    {
        static PhraseRecord Starter(int number, string name, string text) =>
            new() { Id = StarterId(number), Name = name, Text = text, Order = number };
        yield return Starter(1, "Ask me before guessing", "Ask me about anything unclear before you start. Do not guess.");
        yield return Starter(2, "Run the tests when done", "Run the tests when you are done and fix anything that fails.");
        yield return Starter(4, "Plan first, no code changes", "Write a plan first. Do not change any code until I approve it.");
        foreach (var kind in SetKinds) yield return new() { Id = SetIds[kind], Name = kind.ToString(), Text = Original(kind) };
    }

    /// <summary>The set phrases, one for each kind.</summary>
    public static List<PhraseRecord> Set(BoardDocument board) => SetKinds.Select(k => Of(k, board)).OfType<PhraseRecord>().ToList();

    /// <summary>The person's own phrases that were not removed, in list order.</summary>
    public static List<PhraseRecord> Own(BoardDocument board) =>
        board.Phrases.Where(p => !p.Removed && KindOf(p.Id) == StepKind.None).OrderBy(p => p.Order).ThenBy(p => p.Id).ToList();

    /// <summary>All phrases in the order they have in a prompt: a set phrase goes before the person's own.</summary>
    public static List<PhraseRecord> InPrompt(BoardDocument board) => [.. Set(board), .. Own(board)];

    /// <summary>True when the phrase is a line of the prompt, unchanged.</summary>
    public static bool IsIn(string prompt, string phrase) => Lines(prompt).Exists(l => l.Trim() == phrase);

    /// <summary>
    /// Adds a phrase at the end: a blank line after the prompt, then one line for each phrase, in list order.
    /// </summary>
    /// <param name="all">The texts of all phrases, in list order.</param>
    public static string Add(string prompt, string phrase, IReadOnlyList<string> all)
    {
        if (IsIn(prompt, phrase)) return prompt;
        var lines = Lines(prompt.TrimEnd());
        int start = lines.Count;
        while (start > 0 && all.Contains(lines[start - 1].Trim())) start--;
        if (start == lines.Count) // no phrases yet
            return string.Join("\n", lines) is { Length: > 0 } text ? $"{text}\n\n{phrase}" : phrase;

        int rank = Rank(phrase), at = start;
        while (at < lines.Count && Rank(lines[at].Trim()) < rank) at++;
        lines.Insert(at, phrase);
        return string.Join("\n", lines);

        int Rank(string text)
        {
            for (int i = 0; i < all.Count; i++) if (all[i] == text) return i;
            return all.Count;
        }
    }

    /// <summary>Takes an unchanged phrase out again. An edited one is left, because it is the person's own text by then.</summary>
    public static string Remove(string prompt, string phrase)
    {
        var lines = Lines(prompt);
        int at = lines.FindLastIndex(l => l.Trim() == phrase);
        if (at < 0) return prompt;
        lines.RemoveAt(at);
        return string.Join("\n", lines).TrimEnd();
    }

    private static List<string> Lines(string prompt) =>
        prompt.Length == 0 ? new() : prompt.ReplaceLineEndings("\n").Split('\n').ToList();
}
