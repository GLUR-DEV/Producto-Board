using System.Text.Json;
using System.Text.Json.Nodes;

namespace TaskBoard.Core;

public enum StoreRole { Hub, Client }

/// <summary>The one owner of the board. Thread safe; Changed is raised outside the lock.</summary>
public sealed partial class BoardStore
{
    private static readonly Dictionary<string, string[]> Fields = new()
    {
        ["title"] = new[] { "Title" }, ["description"] = new[] { "Description" },
        ["category"] = new[] { "Category" }, ["resources"] = new[] { "Resources" },
        ["gitHub"] = new[] { "GitHub" }, ["due"] = new[] { "DueDate", "IsSameDay" },
        ["priority"] = new[] { "Priority" }, ["status"] = new[] { "Status", "CompletedDate" },
        ["folder"] = new[] { "Folder" },
    };

    private readonly object _gate = new();
    private readonly StoreRole _role;
    private readonly HybridClock _clock;
    private readonly TimeProvider _time;
    private BoardDocument _doc;
    private long _seq, _version;

    /// <summary>Arguments: whether the change came from another device, and the new version.</summary>
    public event Action<bool, long>? Changed;

    public BoardStore(BoardDocument document, StoreRole role, TimeProvider? time = null)
    {
        _doc = Copy(document);
        _role = role;
        _time = time ?? TimeProvider.System;
        _clock = new HybridClock(_doc.DeviceId, time);
        foreach (var c in _doc.Cards.Concat(_doc.DailyTasks))
        {
            foreach (string? s in c.AllStamps()) _clock.Observe(s);
            _seq = Math.Max(_seq, c.Seq ?? 0);
        }
        foreach (var c in _doc.Categories) { _clock.Observe(c.Stamp); _seq = Math.Max(_seq, c.Seq ?? 0); }
        foreach (var p in _doc.Phrases) { _clock.Observe(p.Stamp); _seq = Math.Max(_seq, p.Seq ?? 0); }
        foreach (var m in _doc.Medications) { _clock.Observe(m.Stamp); _seq = Math.Max(_seq, m.Seq ?? 0); }
        foreach (var d in _doc.Doses) { _clock.Observe(d.Stamp); _seq = Math.Max(_seq, d.Seq ?? 0); }
        foreach (var r in _doc.Runs) { _clock.Observe(r.Stamp); _seq = Math.Max(_seq, r.Seq ?? 0); }
        foreach (var a in _doc.Asks) { _clock.Observe(a.Stamp); _seq = Math.Max(_seq, a.Seq ?? 0); }
        _clock.Observe(_doc.AutorunPhone.Stamp);
        _seq = Math.Max(_seq, _doc.AutorunPhone.Seq ?? 0);
        AddStarterPhrases(_doc);
        _clock.Observe(_doc.DailyDays.Stamp);
        _clock.Observe(_doc.DailyTime.Stamp);
        _seq = Math.Max(_seq, Math.Max(_doc.DailyDays.Seq ?? 0, _doc.DailyTime.Seq ?? 0));
        RepairDuplicateIds(_doc.Cards);
        RepairDuplicateIds(_doc.DailyTasks);
    }

    /// <summary>
    /// Boards saved before v1.0.7 can hold a deleted daily copy and a live one under one id.
    /// The deletion keeps the id; the live card gets a new one, derived so every load agrees.
    /// </summary>
    private void RepairDuplicateIds(List<CardRecord> list)
    {
        foreach (var same in list.GroupBy(c => c.Id).Where(g => g.Count() > 1).ToList())
        {
            var ordered = same.OrderBy(c => c.Deleted is null).ThenByDescending(c => c.Deleted, StringComparer.Ordinal)
                .ToList();
            foreach (var extra in ordered.Skip(1))
            {
                if (extra.Deleted is not null) { list.Remove(extra); continue; }
                byte[] key = System.Text.Encoding.UTF8.GetBytes($"{extra.Id}{extra.Stamps.GetValueOrDefault("title")}");
                extra.Id = new Guid(System.Security.Cryptography.SHA256.HashData(key).AsSpan(0, 16));
                extra.Seq = ++_seq;
            }
        }
    }

    public static BoardDocument CreateEmpty() => new() { DeviceId = Guid.NewGuid().ToString("N")[..8] };

    /// <summary>Phone only: take the PC's time, so a wrong phone clock does not decide conflicts.</summary>
    public void CorrectClock(DateTimeOffset serverUtc) => _clock.CorrectTo(serverUtc);

    /// <summary>Phone only: empties the board but keeps this device's id, so the PC still knows the phone.</summary>
    public void Clear() => Commit(() =>
    {
        _doc = new BoardDocument { DeviceId = _doc.DeviceId };
        AddStarterPhrases(_doc);
        return true;
    });

    /// <summary>
    /// Phone only: numbers already sent to the PC are not used again. The record with the highest one may have gone from
    /// the board, and a change with a lower number would never be sent.
    /// </summary>
    internal void ContinueAfter(long lastPushedSeq) { lock (_gate) _seq = Math.Max(_seq, lastPushedSeq); }

    public long Version { get { lock (_gate) return _version; } }
    public BoardDocument Snapshot() { lock (_gate) return CopyDocument(); }
    public string ToJson() { lock (_gate) return BoardSerializer.Serialize(_doc); }

    public Guid AddCard(CardRecord card) => Add(card, false);
    public Guid AddDaily(CardRecord task) => Add(task, true);

    /// <summary>Stamps only what differs from the snapshot. False if the card was deleted meanwhile.</summary>
    public bool Update(CardRecord snapshot, CardRecord edited, bool daily = false)
    {
        bool alive = false;
        Commit(() =>
        {
            var list = daily ? _doc.DailyTasks : _doc.Cards;
            int i = list.FindIndex(c => c.Id == snapshot.Id && c.Deleted is null);
            if (i < 0) return false;
            alive = true;
            JsonObject Node(CardRecord c) => JsonSerializer.SerializeToNode(c)!.AsObject();
            JsonObject before = Node(snapshot), after = Node(edited), current = Node(list[i]);
            var stamped = new List<string>();
            foreach (var (group, names) in Fields)
            {
                if (names.All(n => JsonNode.DeepEquals(before[n], after[n]))) continue;
                foreach (string n in names) current[n] = after[n]?.DeepClone();
                stamped.Add(group);
            }
            if (stamped.Count == 0) return false;
            var next = current.Deserialize<CardRecord>()!;
            Limits.Apply(next);
            foreach (string group in stamped) next.Stamps[group] = _clock.Next();
            DropOldPlace(next, daily);
            next.Seq = ++_seq;
            list[i] = next;
            return true;
        });
        return alive;
    }

    public void SetStatus(Guid id, CardStatus status, DateOnly today) => Commit(() =>
    {
        var card = _doc.Cards.Find(c => c.Id == id && c.Deleted is null);
        if (card is null || card.Status == status) return false;
        ChangeStatus(card, status, today);
        card.Seq = ++_seq;
        return true;
    });

    public void Delete(Guid id, bool daily = false) =>
        Commit(() => Tombstone(daily ? _doc.DailyTasks : _doc.Cards, id));

    /// <summary>
    /// PC only: runs the daily tasks if a scheduled moment has passed since the last run, however long ago. The new cards
    /// and the record of the run are saved together, so a crash can neither repeat nor lose a run.
    /// </summary>
    /// <returns>The scheduled moment and the number of cards added, or null when nothing was due.</returns>
    public (DateTime At, int Added)? RunDaily(DateTime now)
    {
        (DateTime, int)? result = null;
        Commit(() =>
        {
            var (due, next) = DailySchedule.Check(_doc, now);
            if (due is null && next == _doc.DailyRun) return false;
            _doc.DailyRun = next;
            if (due is not { } at) return true;
            ReplaceCopies(DateOnly.FromDateTime(now));
            result = (at, _doc.DailyTasks.Count(t => t.Deleted is null));
            return true;
        });
        return result;
    }

    /// <summary>
    /// After a change to the schedule, in the same commit: a moment of the new schedule that already passed is not made up.
    /// One that was missed under the old schedule stays due.
    /// </summary>
    private void TrackSchedule()
    {
        if (_role != StoreRole.Hub) return;
        var (due, next) = DailySchedule.Check(_doc, _time.GetLocalNow().DateTime);
        if (due is null) _doc.DailyRun = next;
    }

    /// <summary>The daily run: removes the old copies in every column and adds fresh ones.</summary>
    public void ReplaceDailyCopies(DateOnly today) => Commit(() => ReplaceCopies(today));

    private bool ReplaceCopies(DateOnly today)
    {
        var tasks = SortRules.Daily(_doc.DailyTasks).ToList();
        bool ordered = tasks.Exists(t => SortRules.IsPlaced(t, daily: true));
        // Also those of a daily task that was deleted since
        var old = _doc.Cards.Where(c => c.Deleted is null && c.DailySourceId is not null).Select(c => c.Id).ToList();
        foreach (var id in old) Tombstone(_doc.Cards, id);
        for (int i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i];
            var card = Copy(task);
            card.Id = Guid.NewGuid();
            card.DailyRank = ordered ? i : null;
            (card.DueDate, card.IsSameDay, card.Status, card.CompletedDate, card.DailySourceId) =
                (today, true, CardStatus.Todo, null, task.Id);
            foreach (var step in card.Steps) (step.Done, step.LastRun) = (false, null);
            Insert(_doc.Cards, card);
        }
        return tasks.Count > 0 || old.Count > 0;
    }

    /// <summary>Null leaves that part as it is, so an edit to one never overwrites the other.</summary>
    public void SetSchedule(IEnumerable<DayOfWeek>? days, string? time) => Commit(() =>
    {
        var list = days?.Distinct().Order().ToList();
        bool changed = false;
        if (list is not null && (_doc.DailyDays.Value is not { } old || !old.SequenceEqual(list)))
        {
            _doc.DailyDays = new() { Value = list, Stamp = _clock.Next(), Seq = ++_seq };
            changed = true;
        }
        if (time is not null && _doc.DailyTime.Value != time)
        {
            _doc.DailyTime = new() { Value = time, Stamp = _clock.Next(), Seq = ++_seq };
            changed = true;
        }
        if (changed) TrackSchedule();
        return changed;
    });

    public void AddCategory(string name) => Commit(() => SetCategory(name, false));
    public void RemoveCategory(string name) => Commit(() => SetCategory(name, true));

    /// <summary>File > Import. Cards and daily tasks arrive as copies; the schedule replaces yours.</summary>
    public void Import(BoardDocument file, bool cards, bool dailyTasks, bool schedule)
    {
        Commit(() =>
        {
            var newIds = new Dictionary<Guid, Guid>();
            if (dailyTasks)
                foreach (var task in file.DailyTasks.Where(t => t.Deleted is null))
                {
                    var copy = Copy(task);
                    copy.Id = Guid.NewGuid();
                    newIds[task.Id] = copy.Id;
                    Insert(_doc.DailyTasks, copy);
                    SetCategory(copy.Category, false);
                }
            if (cards)
                foreach (var source in file.Cards.Where(c => c.Deleted is null))
                {
                    var card = Copy(source);
                    card.Id = Guid.NewGuid();
                    if (card.DailySourceId is Guid old)
                        card.DailySourceId = newIds.TryGetValue(old, out var id) ? id
                            : _doc.DailyTasks.Any(t => t.Id == old && t.Deleted is null) ? old : null;
                    Insert(_doc.Cards, card);
                    SetCategory(card.Category, false);
                }
            return cards || dailyTasks;
        });
        if (schedule && file.DailyDays.Value is { } days && file.DailyTime.Value is { } time)
            SetSchedule(days, time);
    }

    public List<Overwrite> MergeFrom(BoardDocument incoming)
    {
        var log = new List<Overwrite>();
        Commit(() =>
        {
            var result = BoardMerger.Merge(_doc, incoming, fromPc: _role == StoreRole.Client);
            _doc = result.Document;
            log = result.Log;
            foreach (var c in _doc.Cards.Concat(_doc.DailyTasks))
            {
                foreach (string? s in c.AllStamps()) _clock.Observe(s);
                if (_role == StoreRole.Hub && result.Changed.Contains(c)) c.Seq = ++_seq;
            }
            foreach (var c in _doc.Categories)
            {
                _clock.Observe(c.Stamp);
                if (_role == StoreRole.Hub && result.Changed.Contains(c)) c.Seq = ++_seq;
            }
            foreach (var p in _doc.Phrases)
            {
                _clock.Observe(p.Stamp);
                if (_role == StoreRole.Hub && result.Changed.Contains(p)) p.Seq = ++_seq;
            }
            for (int i = 0; i < _doc.Medications.Count; i++)
            {
                var m = _doc.Medications[i];
                _clock.Observe(m.Stamp);
                if (_role == StoreRole.Hub && result.Changed.Contains(m)) _doc.Medications[i] = m with { Seq = ++_seq };
            }
            for (int i = 0; i < _doc.Doses.Count; i++)
            {
                var d = _doc.Doses[i];
                _clock.Observe(d.Stamp);
                if (_role == StoreRole.Hub && result.Changed.Contains(d)) _doc.Doses[i] = d with { Seq = ++_seq };
            }
            if (result.Changed.Contains(_doc.DailyDays) || result.Changed.Contains(_doc.DailyTime)) TrackSchedule();
            foreach (var r in _doc.Runs) _clock.Observe(r.Stamp);
            foreach (var a in _doc.Asks) _clock.Observe(a.Stamp);
            _clock.Observe(_doc.AutorunPhone.Stamp);
            bool pruned = Prune();
            _clock.Observe(_doc.DailyDays.Stamp);
            _clock.Observe(_doc.DailyTime.Stamp);
            if (_role == StoreRole.Hub && result.Changed.Contains(_doc.DailyDays)) _doc.DailyDays.Seq = ++_seq;
            if (_role == StoreRole.Hub && result.Changed.Contains(_doc.DailyTime)) _doc.DailyTime.Seq = ++_seq;
            return result.Changed.Count > 0 || pruned;
        }, remote: true);
        return log;
    }

    public BoardDocument GetChangesSince(long seq)
    {
        var all = Snapshot();
        all.Cards.RemoveAll(c => !(c.Seq > seq));
        all.DailyTasks.RemoveAll(c => !(c.Seq > seq));
        all.Categories.RemoveAll(c => !(c.Seq > seq));
        all.Phrases.RemoveAll(p => !(p.Seq > seq));
        all.Medications.RemoveAll(m => !(m.Seq > seq));
        all.Doses.RemoveAll(d => !(d.Seq > seq));
        // Runs are only told by the PC, and phones do not hear what other phones ask
        all.Runs.Clear();
        all.AutorunPhone = new();
        all.Asks.RemoveAll(a => !(a.Seq > seq));
        if (!(all.DailyDays.Seq > seq)) all.DailyDays = new();
        if (!(all.DailyTime.Seq > seq)) all.DailyTime = new();
        all.DailyRun = null;
        return all;
    }

    private static T Copy<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value))!;

    private void Commit(Func<bool> change, bool remote = false)
    {
        long version;
        lock (_gate)
        {
            if (!change()) return;
            PruneRuns();
            version = ++_version;
        }
        Changed?.Invoke(remote, version);
    }

    private Guid Add(CardRecord source, bool daily)
    {
        var card = Copy(source);
        card.Id = Guid.NewGuid();
        Commit(() => { Insert(daily ? _doc.DailyTasks : _doc.Cards, card); return true; });
        return card.Id;
    }

    private void Insert(List<CardRecord> list, CardRecord card)
    {
        (card.Deleted, card.Place) = (null, null);
        Limits.Apply(card);
        card.Stamps = CardRecord.Groups.ToDictionary(g => g, _ => _clock.Next());
        RestampSteps(card);
        card.Seq = ++_seq;
        list.Add(card);
    }

    private bool Tombstone(List<CardRecord> list, Guid id)
    {
        int i = list.FindIndex(c => c.Id == id && c.Deleted is null);
        if (i < 0) return false;
        list[i] = new() { Id = id, Deleted = _clock.Next(), Seq = ++_seq };
        return true;
    }

    private bool SetCategory(string name, bool removed)
    {
        name = Limits.Cut(name.Trim(), Limits.Category);
        if (name.Length == 0) return false;
        int i = _doc.Categories.FindIndex(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0 ? _doc.Categories[i].Removed == removed : removed) return false;
        var next = new CategoryRecord { Name = name, Removed = removed, Stamp = _clock.Next(), Seq = ++_seq };
        if (i >= 0) _doc.Categories[i] = next; else _doc.Categories.Add(next);
        return true;
    }
}
