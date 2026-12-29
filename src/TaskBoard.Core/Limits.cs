namespace TaskBoard.Core;

public static class Limits
{
    public const int Title = 80, Category = 30, GitHub = 140, Label = 24, Address = 300, Resources = 5;

    /// <summary>Steps is checked when one is added. A merge may go over it, so that no device loses a step.</summary>
    public const int Steps = 50, StepText = 200, Prompt = 10_000;
    public const int Folder = 260, Phrases = 20, PhraseName = 30, PhraseText = 500;
    public const int Meds = 50, MedTimes = 12, MedName = 60, MedUnit = 20, MedStrength = 30, MedInstructions = 300, MedAmount = 9999, MedStock = 99_999;

    public static string Cut(string? text, int max)
    {
        text ??= "";
        if (text.Length <= max) return text;
        // Never split a surrogate pair
        return text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }

    public static void Apply(PhraseRecord phrase)
    {
        static string Line(string? text, int max) => Cut((text ?? "").ReplaceLineEndings(" ").Trim(), max).Trim();
        if (Core.Phrases.KindOf(phrase.Id) is var kind && kind != StepKind.None)
        {
            // A set phrase always exists, and only its text can differ. Every device works this out the same way, so it needs no new stamp.
            string text = phrase.Removed ? "" : Line(phrase.Text, PhraseText);
            (phrase.Name, phrase.Text) = (kind.ToString(), text.Length > 0 ? text : Core.Phrases.Original(kind));
            (phrase.Removed, phrase.OnByDefault, phrase.Order) = (false, false, 0);
            phrase.Stamp ??= "";
            return;
        }
        phrase.Name = phrase.Removed ? "" : Line(phrase.Name, PhraseName);
        phrase.Text = phrase.Removed ? "" : Line(phrase.Text, PhraseText);
        phrase.Stamp ??= "";
    }

    public static void Apply(CardRecord card)
    {
        bool gone = card.Deleted is not null;
        card.Title = gone ? "" : Cut(card.Title, Title);
        card.Description = gone ? "" : card.Description ?? "";
        card.Category = gone ? "" : Cut(card.Category, Category);
        card.GitHub = gone ? "" : Cut(card.GitHub, GitHub);
        card.Folder = gone ? "" : Cut(card.Folder, Folder);
        if (gone) (card.Place, card.DailyRank) = (null, null);
        card.Stamps ??= new();
        // A null stamp counts as a missing one
        foreach (var key in card.Stamps.Where(s => s.Value is null).Select(s => s.Key).ToList())
            card.Stamps.Remove(key);
        card.Resources = gone ? new() : (card.Resources ?? new())
            .Where(r => r is not null)
            .Take(Resources)
            .Select(r => r with { Label = Cut(r.Label, Label), Url = Cut(r.Url, Address) })
            .ToList();
        card.Steps = gone ? new() : (card.Steps ?? new()).Where(s => s is not null).DistinctBy(s => s.Id).ToList();
        foreach (var step in card.Steps)
        {
            bool removed = step.Deleted is not null;
            step.Text = removed ? "" : Cut(step.Text, StepText);
            step.Prompt = removed ? "" : Cut(step.Prompt, Prompt);
            if (removed || !StepPrompt.IsVersion(step.Version ??= "")) step.Version = "";
            if (removed || !Enum.IsDefined(step.Kind)) step.Kind = StepKind.None;
            step.Stamps ??= new();
            foreach (var key in step.Stamps.Where(s => s.Value is null).Select(s => s.Key).ToList())
                step.Stamps.Remove(key);
        }
    }
}
