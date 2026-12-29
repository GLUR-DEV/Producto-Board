namespace TaskBoard.Core;

/// <summary>Changes to the saved phrases.</summary>
public sealed partial class BoardStore
{
    /// <summary>A removed starter stays in the board as removed, so it does not come back here.</summary>
    private static void AddStarterPhrases(BoardDocument document)
    {
        foreach (var starter in Phrases.Starters())
            if (!document.Phrases.Exists(p => p.Id == starter.Id)) document.Phrases.Add(starter);
        // Those of before 1.6.0 could be removed, renamed and on by default
        foreach (var phrase in document.Phrases.Where(p => Phrases.KindOf(p.Id) != StepKind.None)) Limits.Apply(phrase);
    }

    /// <summary>Adds a phrase at the end. False when it is incomplete or the list is full.</summary>
    public bool AddPhrase(string name, string text, bool onByDefault)
    {
        bool added = false;
        Commit(() =>
        {
            var live = Phrases.Own(_doc);
            var phrase = new PhraseRecord { Name = name, Text = text, OnByDefault = onByDefault };
            Limits.Apply(phrase);
            if (phrase.Name.Length == 0 || phrase.Text.Length == 0 || live.Count >= Limits.Phrases) return false;
            phrase.Order = live.Count == 0 ? 1 : live[^1].Order + 1;
            _doc.Phrases.Add(phrase);
            Touch(phrase);
            return added = true;
        });
        return added;
    }

    /// <summary>False when the phrase has gone. Of a set phrase only the text changes.</summary>
    public bool EditPhrase(Guid id, string name, string text, bool onByDefault)
    {
        bool found = false;
        Commit(() =>
        {
            if (_doc.Phrases.Find(p => p.Id == id && !p.Removed) is not { } phrase) return false;
            found = true;
            var next = new PhraseRecord { Id = id, Name = name, Text = text, OnByDefault = onByDefault };
            Limits.Apply(next);
            if (next.Name.Length == 0 || next.Text.Length == 0
                || (next.Name, next.Text, next.OnByDefault) == (phrase.Name, phrase.Text, phrase.OnByDefault)) return false;
            (phrase.Name, phrase.Text, phrase.OnByDefault) = (next.Name, next.Text, next.OnByDefault);
            Touch(phrase);
            return true;
        });
        return found;
    }

    /// <summary>Gives a set phrase its original wording.</summary>
    public void RestorePhrase(Guid id)
    {
        if (Phrases.KindOf(id) is var kind && kind != StepKind.None) EditPhrase(id, "", Phrases.Original(kind), false);
    }

    /// <summary>A set phrase cannot be removed.</summary>
    public void RemovePhrase(Guid id) => Commit(() =>
    {
        if (Phrases.KindOf(id) != StepKind.None) return false;
        if (_doc.Phrases.Find(p => p.Id == id && !p.Removed) is not { } phrase) return false;
        (phrase.Removed, phrase.Name, phrase.Text) = (true, "", "");
        Touch(phrase);
        return true;
    });

    /// <summary>Moves a phrase one place up or down. At either end nothing happens.</summary>
    public void MovePhrase(Guid id, bool up) => Commit(() =>
    {
        var live = Phrases.Own(_doc);
        int from = live.FindIndex(p => p.Id == id), to = from + (up ? -1 : 1);
        if (from < 0 || to < 0 || to >= live.Count) return false;
        (live[from], live[to]) = (live[to], live[from]);
        for (int i = 0; i < live.Count; i++)
        {
            if (live[i].Order == i + 1) continue;
            live[i].Order = i + 1;
            Touch(live[i]);
        }
        return true;
    });

    private void Touch(PhraseRecord phrase) => (phrase.Stamp, phrase.Seq) = (_clock.Next(), ++_seq);
}
