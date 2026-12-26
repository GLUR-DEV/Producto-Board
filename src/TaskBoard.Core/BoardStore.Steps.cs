namespace TaskBoard.Core;

/// <summary>Changes to the steps inside a card or daily task.</summary>
public sealed partial class BoardStore
{
    /// <summary>Adds a step at the end. Null when the text is empty, the card has gone or it is full.</summary>
    public Guid? AddStep(Guid cardId, string text, string prompt = "", bool daily = false,
        string version = "", StepKind kind = StepKind.None)
    {
        Guid? added = null;
        Commit(() =>
        {
            if (FindLive(cardId, daily) is not { } card || StepText(text).Length == 0) return false;
            var steps = Steps.Live(card);
            if (steps.Count >= Limits.Steps) return false;
            var step = new StepRecord
            {
                Text = StepText(text), Prompt = PromptText(prompt), Order = steps.Count == 0 ? 1 : steps[^1].Order + 1,
                Version = VersionText(version), Kind = kind
            };
            step.Stamps = StepRecord.Groups.ToDictionary(g => g, _ => _clock.Next());
            card.Steps.Add(step);
            card.Seq = ++_seq;
            added = step.Id;
            return true;
        });
        return added;
    }

    /// <summary>Null leaves that part as it is, so it does not replace an edit from another device. False if the step has gone.</summary>
    public bool EditStep(Guid cardId, Guid stepId, string? text, string? prompt, bool daily = false,
        string? version = null, StepKind? kind = null) =>
        ChangeStep(cardId, stepId, daily, (_, step) =>
        {
            bool changed = false;
            if (text is not null && StepText(text) is { Length: > 0 } newText && newText != step.Text)
            {
                step.Text = newText;
                step.Stamps["text"] = _clock.Next();
                changed = true;
            }
            if (prompt is not null && PromptText(prompt) is var newPrompt && newPrompt != step.Prompt)
            {
                step.Prompt = newPrompt;
                step.Stamps["prompt"] = _clock.Next();
                if (newPrompt.Length == 0) SetQueued(step, false); // nothing left to run
                changed = true;
            }
            if (version is not null && VersionText(version) is var newVersion && newVersion != step.Version)
            {
                step.Version = newVersion;
                step.Stamps["version"] = _clock.Next();
                changed = true;
            }
            if (kind is { } newKind && newKind != step.Kind)
            {
                step.Kind = newKind;
                step.Stamps["kind"] = _clock.Next();
                changed = true;
            }
            return changed;
        });

    public bool SetStepDone(Guid cardId, Guid stepId, bool done) =>
        ChangeStep(cardId, stepId, false, (_, step) =>
        {
            if (step.Done == done) return false;
            step.Done = done;
            step.Stamps["done"] = _clock.Next();
            return true;
        });

    /// <summary>A phone asks the PC to run the prompt, or either side takes that back. Only a step with a prompt can be queued.</summary>
    public bool SetStepQueued(Guid cardId, Guid stepId, bool queued) =>
        ChangeStep(cardId, stepId, false, (_, step) => (!queued || step.Prompt.Length > 0) && SetQueued(step, queued));

    /// <summary>The prompt was opened in Claude Code, which also takes it out of the queue.</summary>
    public bool MarkStepRun(Guid cardId, Guid stepId, DateTimeOffset at) =>
        ChangeStep(cardId, stepId, false, (_, step) =>
        {
            step.LastRun = at.ToUniversalTime();
            step.Stamps["run"] = _clock.Next();
            SetQueued(step, false);
            return true;
        });

    private bool SetQueued(StepRecord step, bool queued)
    {
        if (step.Queued == queued) return false;
        step.Queued = queued;
        step.Stamps["queue"] = _clock.Next();
        return true;
    }

    /// <summary>Remembers the project folder chosen when a prompt was run.</summary>
    public void SetFolder(Guid cardId, string folder) => Commit(() =>
    {
        folder = Limits.Cut(folder.Trim(), Limits.Folder);
        if (FindLive(cardId, false) is not { } card || card.Folder == folder) return false;
        card.Folder = folder;
        card.Stamps["folder"] = _clock.Next();
        card.Seq = ++_seq;
        return true;
    });

    /// <summary>Moves a step one place up or down. At either end nothing happens.</summary>
    public bool MoveStep(Guid cardId, Guid stepId, bool up, bool daily = false) =>
        ChangeStep(cardId, stepId, daily, (card, step) =>
        {
            var steps = Steps.Live(card);
            int from = steps.IndexOf(step), to = from + (up ? -1 : 1);
            if (to < 0 || to >= steps.Count) return false;
            Place(steps, from, to);
            return true;
        });

    /// <summary>
    /// Moves a step to just before another one, or to the end when <paramref name="before"/> is null. It names the neighbour
    /// instead of a number, because steps can come and go on another device while one is dragged. Nothing happens when that one has gone.
    /// </summary>
    public bool PlaceStep(Guid cardId, Guid stepId, Guid? before, bool daily = false) =>
        ChangeStep(cardId, stepId, daily, (card, step) =>
        {
            var steps = Steps.Live(card);
            int from = steps.IndexOf(step), to = before is null ? steps.Count : steps.FindIndex(s => s.Id == before);
            if (to < 0) return false;
            if (to > from) to--; // the step leaves its own place first
            if (to == from) return false;
            Place(steps, from, to);
            return true;
        });

    /// <summary>Gives the step an order between its new neighbours, so the others keep theirs.</summary>
    private void Place(List<StepRecord> steps, int from, int to)
    {
        var step = steps[from];
        steps.RemoveAt(from);
        steps.Insert(to, step);
        double? before = to > 0 ? steps[to - 1].Order : null, after = to < steps.Count - 1 ? steps[to + 1].Order : null;
        double order = before is null ? after!.Value - 1 : after is null ? before.Value + 1 : (before.Value + after.Value) / 2;
        if ((before is null || order > before) && (after is null || order < after)) SetOrder(step, order);
        else // no room between the neighbours: number them all again
            for (int i = 0; i < steps.Count; i++) SetOrder(steps[i], i + 1);
    }

    public bool DeleteStep(Guid cardId, Guid stepId, bool daily = false) =>
        ChangeStep(cardId, stepId, daily, (card, step) =>
        {
            card.Steps[card.Steps.IndexOf(step)] = new() { Id = step.Id, Deleted = _clock.Next() };
            return true;
        });

    private void SetOrder(StepRecord step, double order)
    {
        if (step.Order == order) return;
        step.Order = order;
        step.Stamps["order"] = _clock.Next();
    }

    private CardRecord? FindLive(Guid id, bool daily) =>
        (daily ? _doc.DailyTasks : _doc.Cards).Find(c => c.Id == id && c.Deleted is null);

    /// <summary>True when the step was found, even if nothing changed.</summary>
    private bool ChangeStep(Guid cardId, Guid stepId, bool daily, Func<CardRecord, StepRecord, bool> change)
    {
        bool found = false;
        Commit(() =>
        {
            if (FindLive(cardId, daily) is not { } card
                || card.Steps.Find(s => s.Id == stepId && s.Deleted is null) is not { } step) return false;
            found = true;
            if (!change(card, step)) return false;
            card.Seq = ++_seq;
            return true;
        });
        return found;
    }

    /// <summary>A copied card gets fresh stamps for its steps, none of the deleted ones, and nothing waiting to run.</summary>
    private void RestampSteps(CardRecord card)
    {
        card.Steps.RemoveAll(s => s.Deleted is not null);
        foreach (var step in card.Steps)
        {
            step.Queued = false;
            step.Stamps = StepRecord.Groups.ToDictionary(g => g, _ => _clock.Next());
        }
    }

    /// <summary>A step is one line.</summary>
    private static string StepText(string? text) =>
        Limits.Cut((text ?? "").ReplaceLineEndings(" ").Trim(), Limits.StepText);

    private static string VersionText(string text) => StepPrompt.IsVersion(text.Trim()) ? text.Trim() : "";

    private static string PromptText(string? text) =>
        Limits.Cut((text ?? "").ReplaceLineEndings("\n").Trim(), Limits.Prompt);
}
