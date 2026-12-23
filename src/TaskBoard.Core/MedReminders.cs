using System.Text.Json;

namespace TaskBoard.Core;

/// <summary>One reminder, for every open dose that was due at the same time.</summary>
/// <param name="Id">Made from the time it was due, so a repeat replaces the one before.</param>
/// <param name="Lines">One for each medication.</param>
/// <param name="Keys">The doses its buttons answer.</param>
/// <param name="CanLater">False in the last minutes, when a later reminder would come too late.</param>
/// <param name="Look">Colour and shape, when it is about one medication.</param>
public sealed record MedNotice(int Id, string Title, string Text, IReadOnlyList<string> Lines, IReadOnlyList<DoseKey> Keys,
    bool CanLater, (int Color, MedShape Shape)? Look);

/// <summary>What the phone's system does for medication reminders.</summary>
public interface IMedNotifier
{
    /// <param name="alert">Sound, vibrate and show it on top. Otherwise only what is still showing is updated.</param>
    void ShowDue(MedNotice notice, bool alert);
    /// <summary>Removes the reminders with any other id.</summary>
    void KeepDue(IReadOnlySet<int> ids);
    /// <summary>Silent. Replaces the one before; without lines it is removed.</summary>
    void ShowMissed(string title, IReadOnlyList<string> lines);
    void ShowLow(Guid med, string title, string text);
    void ClearLow(Guid med);
    void ShowZoneChanged(string title, string text);
    /// <summary>Asks to be woken: on the minute for a reminder, and for tidying up. Null cancels.</summary>
    void SetAlarms(DateTimeOffset? reminder, DateTimeOffset? upkeep);
}

/// <summary>med-reminders.json on the phone: what the person was already told.</summary>
public sealed class ReminderState
{
    public sealed class Told
    {
        /// <summary>When the reminders start: the time it is due, or a later time chosen with Later.</summary>
        public DateTimeOffset Start { get; set; }
        public DateTimeOffset? Alerted { get; set; }
    }

    public Dictionary<string, Told> Doses { get; set; } = new();
    /// <summary>In the "Missed" notification, until it is swiped away or the dose gets an answer.</summary>
    public List<string> Missed { get; set; } = new();
    public HashSet<Guid> Low { get; set; } = new();
    public string? Zone { get; set; }

    public static ReminderState Load(string path)
    {
        try { return JsonSerializer.Deserialize<ReminderState>(File.ReadAllText(path)) ?? new(); }
        // Starting again only risks reminding once more
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private string? _saved;

    public void Save(string path)
    {
        string text = JsonSerializer.Serialize(this);
        if (text == _saved) return; // most changes to the board are not about medication
        try
        {
            File.WriteAllText(path + ".tmp", text);
            File.Move(path + ".tmp", path, true);
            _saved = text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Decides which medication reminders show, when they sound, and when the phone must wake the app next. It works from the
/// board, the clock and what was told before, so it can run at any moment: after an alarm, a change, a sync or a restart.
/// </summary>
public sealed class MedReminders : IDisposable
{
    public static readonly TimeSpan Snooze = TimeSpan.FromMinutes(15), LastCall = TimeSpan.FromMinutes(15),
        ShortWindow = TimeSpan.FromMinutes(30), BeforeClosing = TimeSpan.FromMinutes(5);

    private readonly object _gate = new();
    private readonly BoardStore _store;
    private readonly PhoneSettings _settings;
    private readonly IMedNotifier _notifier;
    private readonly TimeProvider _time;
    private readonly string _path;
    private readonly ReminderState _state;
    private bool _running, _again;

    public MedReminders(BoardStore store, PhoneSettings settings, IMedNotifier notifier, string statePath, TimeProvider? time = null)
    {
        (_store, _settings, _notifier, _path, _time) = (store, settings, notifier, statePath, time ?? TimeProvider.System);
        _state = ReminderState.Load(statePath);
        store.Changed += OnStoreChanged;
    }

    public bool IsOn => _settings.MedReminders == true;

    private void OnStoreChanged(bool remote, long version) => Run();

    // ---- When a dose is reminded of -----------------------------------------

    /// <summary>The last call, or null when the window is too short for one.</summary>
    public static DateTimeOffset? LastCallAt(Dose dose) => dose.Closes - dose.Due >= ShortWindow ? dose.Closes - LastCall : null;

    /// <summary>Every moment at which a dose sounds while it has no answer.</summary>
    public static List<DateTimeOffset> Alerts(Dose dose, DateTimeOffset start)
    {
        var last = LastCallAt(dose) is { } call && call > start ? call : (DateTimeOffset?)null;
        var alerts = new List<DateTimeOffset> { start };
        for (int i = 1; i <= dose.Med.RepeatCount; i++)
        {
            var at = start.AddMinutes(i * dose.Med.RepeatMinutes);
            if (at >= (last?.AddMinutes(-2) ?? dose.Closes)) break; // not twice within moments
            alerts.Add(at);
        }
        if (last is { } l) alerts.Add(l);
        return alerts;
    }

    /// <summary>When Later reminds again: in 15 minutes, or just before closing. Null when that has passed.</summary>
    public static DateTimeOffset? LaterAt(Dose dose, DateTimeOffset now)
    {
        var latest = dose.Closes - BeforeClosing;
        if (now >= latest) return null;
        return now + Snooze < latest ? now + Snooze : latest;
    }

    // ---- The person's answers -----------------------------------------------

    /// <summary>A button on a reminder. Doses that already have an answer keep it.</summary>
    public void Answer(IEnumerable<DoseKey> keys, DoseState state)
    {
        var now = _time.GetLocalNow();
        foreach (var key in keys) _store.RecordDose(key, state, state == DoseState.Taken ? now : null);
        Run(); // also when nothing changed, so a button on an old reminder removes it
    }

    public void Later(IEnumerable<DoseKey> keys)
    {
        lock (_gate)
        {
            var now = _time.GetLocalNow();
            var chosen = keys.ToHashSet();
            foreach (var dose in Open(now).Where(d => chosen.Contains(d.Key)))
                if (LaterAt(dose, now) is { } at) _state.Doses[dose.Key.ToString()] = new() { Start = at };
        }
        Run();
    }

    /// <summary>The "Missed" notification was swiped away, or its doses were seen in the app.</summary>
    public void MissedSeen()
    {
        lock (_gate)
        {
            if (_state.Missed.Count == 0) return;
            _state.Missed.Clear();
        }
        Run();
    }

    /// <summary>Turns reminders on this phone on or off.</summary>
    public void SetOn(bool on)
    {
        if (on && !IsOn) _store.SettleMissed(); // what was missed before is history, not news
        _settings.MedReminders = on;
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Run();
    }

    // ---- The work -----------------------------------------------------------

    private List<Dose> Open(DateTimeOffset now)
    {
        var (meds, history) = _store.Medication();
        return MedSchedule.Open(meds, history, now, _time.LocalTimeZone);
    }

    /// <param name="restarted">The phone restarted or the app was updated, which removed what was showing: sound again.</param>
    public void Run(bool restarted = false)
    {
        lock (_gate)
        {
            if (_running) { _again = true; return; } // settling changes the board, which calls this again
            _running = true;
            try
            {
                do
                {
                    _again = false;
                    RunOnce(restarted);
                    restarted = false;
                } while (_again);
            }
            finally { _running = false; }
        }
    }

    private void RunOnce(bool restarted)
    {
        if (!IsOn)
        {
            _notifier.KeepDue(new HashSet<int>());
            _notifier.ShowMissed("", []);
            foreach (var med in _state.Low) _notifier.ClearLow(med);
            _notifier.SetAlarms(null, null);
            if (_state.Doses.Count + _state.Missed.Count + _state.Low.Count == 0) return;
            (_state.Doses, _state.Missed, _state.Low) = (new(), new(), new());
            _state.Save(_path);
            return;
        }

        var (now, zone) = (_time.GetLocalNow(), _time.LocalTimeZone);
        var missed = _store.SettleMissed();
        _again = false; // only that change: everything below reads the board anew
        var (meds, history) = _store.Medication();
        var open = MedSchedule.Open(meds, history, now, zone);

        ShowDue(open, now, restarted);
        ShowMissed(missed, history, now);
        bool waiting = ShowLow(meds, history, now, zone);
        CheckZone(meds, now, zone);

        var alerts = open.SelectMany(d => Alerts(d, Start(d)).Where(a => a > now))
            .Concat(meds.Select(m => MedSchedule.Next(m, history, now, zone)).OfType<Dose>().Select(d => d.Due));
        // The Later button goes just before closing, and the reminder turns into "Missed" at closing
        var upkeep = open.SelectMany(d => new[] { d.Closes - BeforeClosing, d.Closes }).Where(t => t > now).ToList();
        if (waiting) upkeep.Add(NextRefillTime(now, zone));
        _notifier.SetAlarms(alerts.Select(a => (DateTimeOffset?)a).Min(), upkeep.Select(a => (DateTimeOffset?)a).Min());
        _state.Save(_path);
    }

    private DateTimeOffset Start(Dose dose) => _state.Doses.GetValueOrDefault(dose.Key.ToString())?.Start ?? dose.Due;

    private void ShowDue(List<Dose> open, DateTimeOffset now, bool restarted)
    {
        // An answer keeps what was told until the dose closes, so taking the answer back does not sound at once
        foreach (string old in _state.Doses.Keys.ToList())
            if (DoseKey.Parse(old) is not { } key || key.Day < DateOnly.FromDateTime(now.DateTime).AddDays(-2)) _state.Doses.Remove(old);

        var showing = new HashSet<int>();
        foreach (var group in open.Where(d => Start(d) <= now).GroupBy(d => d.Due))
        {
            bool alert = restarted;
            foreach (var dose in group)
            {
                string key = dose.Key.ToString();
                if (!_state.Doses.TryGetValue(key, out var told)) _state.Doses[key] = told = new() { Start = dose.Due };
                alert |= told.Alerted is not { } before || Alerts(dose, told.Start).Exists(a => a <= now && a > before);
            }
            if (alert)
                foreach (var dose in group) _state.Doses[dose.Key.ToString()].Alerted = now;
            var notice = Notice(group.ToList(), now);
            showing.Add(notice.Id);
            _notifier.ShowDue(notice, alert);
        }
        _notifier.KeepDue(showing);
    }

    private static MedNotice Notice(List<Dose> doses, DateTimeOffset now)
    {
        var first = doses[0];
        int id = (int)(first.Due.ToUnixTimeSeconds() / 60);
        bool later = doses.Exists(d => LaterAt(d, now) is not null);
        var keys = doses.ConvertAll(d => d.Key);
        bool last = doses.Exists(d => LastCallAt(d) <= now);
        string prefix = last ? "Last call: " : "";
        static string What(Dose d) => $"{d.Med.Name}, {MedText.Dose(d.Time.Amount, d.Med.Unit, d.Med.Strength)}";
        static string Until(Dose d) => $"until {MedText.Time(d.Closes)}";

        if (doses.Count == 1)
        {
            string text = $"Due {MedText.Time(first.Due)}, can be taken {Until(first)}";
            if (first.Med.Instructions.Length > 0) text += $"\n{first.Med.Instructions}";
            return new(id, prefix + What(first), text, [], keys, later, (first.Med.Color, first.Med.Shape));
        }
        return new(id, $"{prefix}{doses.Count} medications due", $"Due {MedText.Time(first.Due)}",
            doses.ConvertAll(d => $"{What(d)}, {Until(d)}"), keys, later, null);
    }

    private void ShowMissed(List<DoseKey> added, List<DoseRecord> history, DateTimeOffset now)
    {
        _state.Missed.AddRange(added.Select(k => k.ToString()));
        var byId = history.Where(d => d is { Removed: false, State: DoseState.Missed }).ToDictionary(d => d.Id);
        // One that got an answer after all leaves the list
        _state.Missed = _state.Missed.Distinct().Where(k => DoseKey.Parse(k) is { } key && byId.ContainsKey(key.RecordId)).ToList();
        var today = DateOnly.FromDateTime(now.DateTime);
        var lines = _state.Missed.Select(k => byId[DoseKey.Parse(k)!.Value.RecordId])
            .OrderByDescending(d => d.Day).ThenByDescending(d => d.Due)
            .Select(d => $"{d.Name}, {MedText.Dose(d.Amount, d.Unit, d.Strength)}, {MedText.Time(d.Due!.Value)}{(d.Day == today ? "" : $" on {MedText.Date(d.Day)}")}")
            .ToList();
        _notifier.ShowMissed(lines.Count == 1 ? $"Missed: {lines[0]}" : $"{lines.Count} doses missed", lines);
    }

    // ---- Refills ------------------------------------------------------------

    private TimeOnly RefillTime => TimeOnly.TryParseExact(_settings.RefillTime, "HH:mm", out var time) ? time : new(10, 0);

    private DateTimeOffset NextRefillTime(DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(now.DateTime);
        var at = MedSchedule.Instant(today, RefillTime, zone);
        return at > now ? at : MedSchedule.Instant(today.AddDays(1), RefillTime, zone);
    }

    /// <summary>Tells once about each medication that runs low, at the chosen time of day. True while it must look again.</summary>
    private bool ShowLow(List<MedRecord> meds, List<DoseRecord> history, DateTimeOffset now, TimeZoneInfo zone)
    {
        var low = meds.Where(m => MedSchedule.IsLow(m, history, now, zone)).ToList();
        foreach (var id in _state.Low.Where(id => !low.Exists(m => m.Id == id)).ToList())
        {
            _state.Low.Remove(id); // refilled, so it may be told again later
            _notifier.ClearLow(id);
        }
        // Tidying up can run a little late, and the phone may have been off at that time
        var at = MedSchedule.Instant(DateOnly.FromDateTime(now.DateTime), RefillTime, zone);
        if (now >= at && now < at.AddHours(1))
            foreach (var med in low.Where(m => _state.Low.Add(m.Id)))
                _notifier.ShowLow(med.Id, $"Refill soon: {med.Name}", MedText.Stock(med, history, now, zone));
        return meds.Exists(m => m is { StockBase: not null, State: MedState.Active } && !MedSchedule.IsPast(m, DateOnly.FromDateTime(now.DateTime))
            && !_state.Low.Contains(m.Id));
    }

    // ---- Travel -------------------------------------------------------------

    private void CheckZone(List<MedRecord> meds, DateTimeOffset now, TimeZoneInfo zone)
    {
        string? before = _state.Zone;
        _state.Zone = zone.Id;
        if (before is null || before == zone.Id) return;
        // Many places have a name of their own for the same time
        try { if (TimeZoneInfo.FindSystemTimeZoneById(before).GetUtcOffset(now) == zone.GetUtcOffset(now)) return; }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        if (!meds.Exists(m => m is { State: MedState.Active, AsNeeded: false } && !MedSchedule.IsPast(m, DateOnly.FromDateTime(now.DateTime)))) return;
        _notifier.ShowZoneChanged("Time zone changed",
            $"It is now {MedText.Time(now)} here. Your medication reminders follow this time, so please check that your times still suit you.");
    }

    public void Dispose() => _store.Changed -= OnStoreChanged;
}
