namespace TaskBoard.Core;

public sealed record Overwrite(Guid? CardId, string Title, string Field, string LostValue, bool ByDelete = false);

/// <summary>Changed holds the records of Document that differ from the local ones, so the store can number them.</summary>
public sealed record MergeResult(BoardDocument Document, HashSet<object> Changed, List<Overwrite> Log);

/// <summary>The one place conflicts are decided. Neither input is modified.</summary>
public static class BoardMerger
{
    private static readonly (string Name, Func<CardRecord, string> Show, Action<CardRecord, CardRecord> Copy)[] Groups =
    {
        ("title", c => c.Title, (to, from) => to.Title = from.Title),
        ("description", c => c.Description, (to, from) => to.Description = from.Description),
        ("category", c => c.Category, (to, from) => to.Category = from.Category),
        ("resources", c => string.Join("\n", c.Resources.Select(r => $"{r.Label} | {r.Url} | {r.Kind}")),
            (to, from) => to.Resources = from.Resources.ToList()),
        ("gitHub", c => c.GitHub, (to, from) => to.GitHub = from.GitHub),
        ("due", c => $"{c.DueDate:yyyy-MM-dd} {c.IsSameDay}",
            (to, from) => (to.DueDate, to.IsSameDay) = (from.DueDate, from.IsSameDay)),
        ("priority", c => c.Priority.ToString(), (to, from) => to.Priority = from.Priority),
        ("status", c => $"{c.Status} {c.CompletedDate:yyyy-MM-dd}",
            (to, from) => (to.Status, to.CompletedDate) = (from.Status, from.CompletedDate)),
        ("folder", c => c.Folder, (to, from) => to.Folder = from.Folder),
        ("place", c => c.Place is { } p ? $"{p.Column} {p.Priority} {p.Due:yyyy-MM-dd} {Steps.OrderText(p.Order)}" : "",
            (to, from) => to.Place = from.Place),
    };

    private static readonly (string Name, Func<StepRecord, string> Show, Action<StepRecord, StepRecord> Copy)[] StepGroups =
    {
        ("text", s => s.Text, (to, from) => to.Text = from.Text),
        ("done", s => s.Done ? "1" : "0", (to, from) => to.Done = from.Done),
        ("prompt", s => s.Prompt, (to, from) => to.Prompt = from.Prompt),
        ("order", s => Steps.OrderText(s.Order), (to, from) => to.Order = from.Order),
        ("run", s => s.LastRun?.ToString("O") ?? "", (to, from) => to.LastRun = from.LastRun),
        ("queue", s => s.Queued ? "1" : "0", (to, from) => to.Queued = from.Queued),
        ("version", s => s.Version, (to, from) => to.Version = from.Version),
        ("kind", s => s.Kind == StepKind.None ? "" : s.Kind.ToString(), (to, from) => to.Kind = from.Kind),
    };

    /// <param name="fromPc">Autoruns belong to the PC: a phone takes over what it says, and the PC takes nothing but requests.</param>
    public static MergeResult Merge(BoardDocument local, BoardDocument incoming, bool fromPc = false)
    {
        var changed = new HashSet<object>();
        var log = new List<Overwrite>();
        var result = new BoardDocument
        {
            DeviceId = local.DeviceId,
            DailyRun = local.DailyRun,
            Cards = Records(local.Cards, incoming.Cards, changed, log),
            DailyTasks = Records(local.DailyTasks, incoming.DailyTasks, changed, log),
            Categories = Categories(local.Categories, incoming.Categories, changed, log),
            Phrases = PhraseList(local.Phrases, incoming.Phrases, changed, log),
            Medications = Meds(local.Medications, incoming.Medications, changed),
            Doses = Doses(local.Doses, incoming.Doses, changed),
            Runs = fromPc ? Runs(local.Runs, incoming.Runs, changed) : local.Runs.ToList(),
            Asks = fromPc ? local.Asks.ToList() : Asks(local, incoming.Asks, changed),
            AutorunPhone = Told(local.AutorunPhone, incoming.AutorunPhone, fromPc, changed),
            DailyDays = Value(local.DailyDays, incoming.DailyDays,
                v => string.Join(",", v ?? new()), "dailyDays", changed, log),
            DailyTime = Value(local.DailyTime, incoming.DailyTime, v => v ?? "", "dailyTime", changed, log),
        };
        // A medication deleted with its history takes it along on every device, also what arrives later
        var gone = result.Medications.Where(m => m.HistoryRemoved).Select(m => m.Id).ToHashSet();
        foreach (var dose in result.Doses.Where(d => gone.Contains(d.MedId))) changed.Remove(dose);
        result.Doses.RemoveAll(d => gone.Contains(d.MedId));
        return new(result, changed, log);
    }

    private static bool Wins(string stamp, string value, string otherStamp, string otherValue)
    {
        int order = string.CompareOrdinal(stamp, otherStamp);
        // Equal stamps should not happen; the value tie-break keeps the result order independent
        return order > 0 || (order == 0 && string.CompareOrdinal(value, otherValue) > 0);
    }

    private static CardRecord Clone(CardRecord c)
    {
        var copy = new CardRecord
        {
            Id = c.Id, DailySourceId = c.DailySourceId, DailyRank = c.DailyRank, Deleted = c.Deleted, Seq = c.Seq,
            Stamps = new(c.Stamps), Steps = c.Steps.Select(s => s.Clone()).ToList()
        };
        foreach (var group in Groups) group.Copy(copy, c);
        return copy;
    }

    private static List<CardRecord> Records(List<CardRecord> local, List<CardRecord> incoming,
        HashSet<object> changed, List<Overwrite> log)
    {
        var all = local.Select(Clone).ToDictionary(c => c.Id);
        foreach (var theirs in incoming)
        {
            if (!all.TryGetValue(theirs.Id, out var mine))
            {
                var added = Clone(theirs);
                Limits.Apply(added);
                all[added.Id] = added;
                changed.Add(added);
                continue;
            }

            if (mine.Deleted is not null || theirs.Deleted is not null)
            {
                var live = mine.Deleted is null ? mine : theirs.Deleted is null ? theirs : null;
                if (live is not null) log.Add(new(live.Id, live.Title, "card", live.Description, true));
                string stamp = string.CompareOrdinal(mine.Deleted, theirs.Deleted) >= 0 ? mine.Deleted! : theirs.Deleted!;
                if (stamp == mine.Deleted) continue;
                var gone = new CardRecord { Id = mine.Id, Deleted = stamp, Seq = mine.Seq };
                all[gone.Id] = gone;
                changed.Remove(mine);
                changed.Add(gone);
                continue;
            }

            var next = Clone(theirs);
            Limits.Apply(next);
            string title = mine.Title;
            mine.DailySourceId ??= theirs.DailySourceId;
            mine.DailyRank ??= theirs.DailyRank;
            foreach (var (name, show, copy) in Groups)
            {
                string a = mine.Stamps.GetValueOrDefault(name, ""), b = next.Stamps.GetValueOrDefault(name, "");
                string before = show(mine), after = show(next);
                if (!Wins(b, after, a, before)) continue;
                if (before != after && name != "place") log.Add(new(mine.Id, title, name, before));
                copy(mine, next);
                if (b.Length > 0) mine.Stamps[name] = b;
                changed.Add(mine);
            }
            if (MergeSteps(mine, next, title, log)) changed.Add(mine);
        }
        return all.Values.ToList();
    }

    /// <summary>Same rules as for cards, step by step. Only replaced words are logged, not ticks and moves.</summary>
    private static bool MergeSteps(CardRecord mine, CardRecord theirs, string title, List<Overwrite> log)
    {
        bool changed = false;
        foreach (var next in theirs.Steps)
        {
            int at = mine.Steps.FindIndex(s => s.Id == next.Id);
            if (at < 0)
            {
                mine.Steps.Add(next);
                changed = true;
                continue;
            }

            var step = mine.Steps[at];
            if (step.Deleted is not null || next.Deleted is not null)
            {
                if (string.CompareOrdinal(step.Deleted, next.Deleted) >= 0) continue;
                if (step.Deleted is null)
                    log.Add(new(mine.Id, title, "step", step.Prompt.Length > 0 ? $"{step.Text}\n{step.Prompt}" : step.Text));
                mine.Steps[at] = new() { Id = step.Id, Deleted = next.Deleted };
                changed = true;
                continue;
            }

            foreach (var (name, show, copy) in StepGroups)
            {
                string a = step.Stamps.GetValueOrDefault(name, ""), b = next.Stamps.GetValueOrDefault(name, "");
                string before = show(step), after = show(next);
                if (!Wins(b, after, a, before)) continue;
                if (before != after && name is ("text" or "prompt")) log.Add(new(mine.Id, title, $"step {name}", before));
                copy(step, next);
                if (b.Length > 0) step.Stamps[name] = b;
                changed = true;
            }
        }
        return changed;
    }

    private static List<CategoryRecord> Categories(List<CategoryRecord> local, List<CategoryRecord> incoming,
        HashSet<object> changed, List<Overwrite> log)
    {
        static CategoryRecord Copy(CategoryRecord c) =>
            new() { Name = c.Name, Stamp = c.Stamp, Removed = c.Removed, Seq = c.Seq };
        static string Show(CategoryRecord c) => $"{(c.Removed ? 1 : 0)}{c.Name}";

        var all = new Dictionary<string, CategoryRecord>(StringComparer.OrdinalIgnoreCase);
        void Add(CategoryRecord source, bool isIncoming)
        {
            bool found = all.TryGetValue(source.Name, out var mine);
            if (found && !Wins(source.Stamp, Show(source), mine!.Stamp, Show(mine))) return;
            var next = Copy(source);
            if (found)
            {
                next.Seq = mine!.Seq;
                changed.Remove(mine);
                if (Show(mine) != Show(next))
                    log.Add(new(null, mine.Name, "category", mine.Removed ? "removed" : mine.Name));
            }
            all[next.Name] = next;
            if (isIncoming) changed.Add(next);
        }
        foreach (var c in local) Add(c, false);
        foreach (var c in incoming) Add(c, true);
        return all.Values.ToList();
    }

    private static List<PhraseRecord> PhraseList(List<PhraseRecord> local, List<PhraseRecord> incoming,
        HashSet<object> changed, List<Overwrite> log)
    {
        static string Show(PhraseRecord p) => $"{(p.Removed ? 1 : 0)}{(p.OnByDefault ? 1 : 0)}{p.Order:d10}{p.Name}\n{p.Text}";

        var all = local.Select(p => p.Clone()).ToList();
        foreach (var theirs in incoming)
        {
            int at = all.FindIndex(p => p.Id == theirs.Id);
            var mine = at < 0 ? null : all[at];
            if (mine is not null && !Wins(theirs.Stamp, Show(theirs), mine.Stamp, Show(mine))) continue;
            var next = theirs.Clone();
            next.Seq = mine?.Seq;
            if (mine is null) all.Add(next);
            else all[at] = next;
            if (mine is not null) changed.Remove(mine);
            changed.Add(next);
            if (mine is { Removed: false } && mine.Text != next.Text) log.Add(new(null, mine.Name, "phrase", mine.Text));
        }
        return all;
    }

    // Medication is not logged, because the log on the PC would show the names

    private static List<MedRecord> Meds(List<MedRecord> local, List<MedRecord> incoming, HashSet<object> changed)
    {
        var all = local.ToDictionary(m => m.Id);
        foreach (var next in incoming.Select(MedRules.Clean))
        {
            var mine = all.GetValueOrDefault(next.Id);
            MedRecord winner;
            if (mine is null) winner = next;
            else if (mine.Removed || next.Removed) // removing wins over any edit, and taking the history along is final
                winner = MedRules.Clean((mine.Removed && (!next.Removed || string.CompareOrdinal(mine.Stamp, next.Stamp) >= 0) ? mine : next) with
                    { HistoryRemoved = mine.HistoryRemoved || next.HistoryRemoved });
            else winner = Wins(next.Stamp, MedRules.Show(next), mine.Stamp, MedRules.Show(mine)) ? next : mine;
            winner = winner with { Seq = mine?.Seq };
            if (mine is not null && MedRules.Show(winner) == MedRules.Show(mine)) continue;
            all[winner.Id] = winner;
            changed.Add(winner);
        }
        return all.Values.ToList();
    }

    private static List<DoseRecord> Doses(List<DoseRecord> local, List<DoseRecord> incoming, HashSet<object> changed)
    {
        var all = local.ToDictionary(d => d.Id);
        foreach (var theirs in incoming.Select(MedRules.Clean))
        {
            var mine = all.GetValueOrDefault(theirs.Id);
            if (mine is not null && !Wins(theirs.Stamp, MedRules.Show(theirs), mine.Stamp, MedRules.Show(mine))) continue;
            var next = theirs with { Seq = mine?.Seq };
            all[next.Id] = next;
            changed.Add(next);
        }
        return all.Values.ToList();
    }

    private static List<RunRecord> Runs(List<RunRecord> local, List<RunRecord> incoming, HashSet<object> changed)
    {
        var all = local.ToDictionary(r => r.StepId);
        foreach (var next in incoming.Select(RunRules.Clean))
        {
            if (all.GetValueOrDefault(next.StepId)?.Stamp == next.Stamp) continue;
            all[next.StepId] = next with { Seq = null };
            changed.Add(all[next.StepId]);
        }
        return all.Values.ToList();
    }

    private static List<RunAsk> Asks(BoardDocument local, List<RunAsk> incoming, HashSet<object> changed)
    {
        var all = local.Asks.ToDictionary(a => a.StepId);
        foreach (var next in incoming)
        {
            // Sent again, because the phone did not hear that it arrived
            if (local.Runs.Exists(r => r.StepId == next.StepId && r.Handled.Contains(next.Id))) continue;
            if (all.TryGetValue(next.StepId, out var mine) && string.CompareOrdinal(next.Stamp, mine.Stamp) <= 0) continue;
            all[next.StepId] = next with { Seq = null };
            changed.Add(all[next.StepId]);
        }
        return all.Values.ToList();
    }

    private static Stamped<bool> Told(Stamped<bool> mine, Stamped<bool> theirs, bool fromPc, HashSet<object> changed)
    {
        if (!fromPc || theirs.Stamp.Length == 0 || theirs.Stamp == mine.Stamp) return mine;
        var result = new Stamped<bool> { Value = theirs.Value, Stamp = theirs.Stamp };
        changed.Add(result);
        return result;
    }

    private static Stamped<T> Value<T>(Stamped<T> mine, Stamped<T> theirs, Func<T?, string> show,
        string field, HashSet<object> changed, List<Overwrite> log)
    {
        bool take = Wins(theirs.Stamp, show(theirs.Value), mine.Stamp, show(mine.Value));
        var source = take ? theirs : mine;
        var result = new Stamped<T> { Value = source.Value, Stamp = source.Stamp, Seq = mine.Seq };
        if (take)
        {
            changed.Add(result);
            if (mine.Stamp.Length > 0 && show(mine.Value) != show(theirs.Value))
                log.Add(new(null, "Daily schedule", field, show(mine.Value)));
        }
        return result;
    }
}
