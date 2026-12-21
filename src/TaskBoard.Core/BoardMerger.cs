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
    };

    public static MergeResult Merge(BoardDocument local, BoardDocument incoming)
    {
        var changed = new HashSet<object>();
        var log = new List<Overwrite>();
        var result = new BoardDocument
        {
            DeviceId = local.DeviceId,
            Cards = Records(local.Cards, incoming.Cards, changed, log),
            DailyTasks = Records(local.DailyTasks, incoming.DailyTasks, changed, log),
            Categories = Categories(local.Categories, incoming.Categories, changed, log),
            DailyDays = Value(local.DailyDays, incoming.DailyDays,
                v => string.Join(",", v ?? new()), "dailyDays", changed, log),
            DailyTime = Value(local.DailyTime, incoming.DailyTime, v => v ?? "", "dailyTime", changed, log),
        };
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
            Id = c.Id, DailySourceId = c.DailySourceId, Deleted = c.Deleted, Seq = c.Seq,
            Stamps = new(c.Stamps)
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
            foreach (var (name, show, copy) in Groups)
            {
                string a = mine.Stamps.GetValueOrDefault(name, ""), b = next.Stamps.GetValueOrDefault(name, "");
                string before = show(mine), after = show(next);
                if (!Wins(b, after, a, before)) continue;
                if (before != after) log.Add(new(mine.Id, title, name, before));
                copy(mine, next);
                if (b.Length > 0) mine.Stamps[name] = b;
                changed.Add(mine);
            }
        }
        return all.Values.ToList();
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
