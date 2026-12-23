using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

public enum MedProblem { None, Notifications, ExactAlarms }

/// <summary>What the phone's system allows for medication reminders.</summary>
public interface IMedSystem
{
    MedProblem Problem { get; }
    /// <summary>Asks for permission to notify, when Android still lets the app ask.</summary>
    Task AskAsync();
    /// <summary>Opens the Android setting that solves the problem.</summary>
    void Fix(MedProblem problem);
}

/// <summary>A dose in today's list.</summary>
/// <param name="EntryId">Null while there is no record of it.</param>
/// <param name="IsOpen">It can be taken now and has no answer.</param>
/// <param name="IsUnsure">On the PC: its time has passed, but the phone may have an answer that is not synced yet.</param>
public sealed record DoseRow(DoseKey? Key, Guid? EntryId, string Time, string Name, string Detail, string Note, string State,
    bool IsOpen, bool IsUpcoming, bool IsMissed, int Color, MedShape Shape, bool IsUnsure = false)
{
    public bool HasNote => Note.Length > 0;
    public bool HasState => State.Length > 0;
    public string AccessibleText => string.Join(", ", new[] { Name, Detail, Time, State }.Where(t => t.Length > 0));
}

public sealed record AsNeededRow(Guid Id, string Name, string Detail, string Note, int Color, MedShape Shape);

/// <summary>A medication in the list of all.</summary>
/// <param name="Heading">Shown above it when a new part of the list begins.</param>
public sealed record MedRow(Guid Id, string Heading, string Name, string Detail, string Note, string Stock, bool IsLow, bool IsPast, bool IsPaused,
    bool CountsStock, int Color, MedShape Shape)
{
    public bool HasHeading => Heading.Length > 0;
    public bool HasNote => Note.Length > 0;
    public bool HasStock => Stock.Length > 0;
}

/// <summary>What the PC knows of the phone, which is the one that reminds.</summary>
/// <param name="LastSync">When a phone last brought its changes. Null when none has.</param>
public sealed record PhoneNews(bool IsPaired, DateTimeOffset? LastSync)
{
    public const string NoAnswer = "No answer yet";

    /// <summary>Answers from before this moment are here. Without a phone nothing more will come.</summary>
    public DateTimeOffset KnownUntil => !IsPaired ? DateTimeOffset.MaxValue : LastSync ?? DateTimeOffset.MinValue;

    /// <summary>For the edit form.</summary>
    public string ReminderNote => IsPaired ? "Reminders come from your phone, after it syncs."
        : "No phone is paired with this PC, so nothing will remind you.";

    /// <summary>The same with the last sync, for today's list.</summary>
    public string Describe(DateTimeOffset now)
    {
        if (!IsPaired) return ReminderNote;
        if (LastSync is not { } last) return $"{ReminderNote} It has not synced yet.";
        last = last.ToOffset(now.Offset);
        string when = last.Date == now.Date ? "today" : MedText.Date(DateOnly.FromDateTime(last.DateTime));
        return $"{ReminderNote} Last synced {when} at {MedText.Time(last)}.";
    }
}

/// <summary>The medication screens: today's doses and the list of all, for both apps, and the reminder settings of the phone.</summary>
public sealed partial class MedsViewModel : ObservableObject, IDisposable
{
    private readonly BoardStore _store;
    // Null on the PC, which never reminds
    private readonly PhoneSettings? _settings;
    private readonly MedReminders? _reminders;
    private readonly IMedSystem? _system;
    private readonly Func<PhoneNews>? _phone; // null on the phone itself
    private readonly Action<Action> _onUi;
    private readonly TimeProvider _time;
    private bool _disposed, _loading;

    /// <summary>"Meds", with the number of doses waiting for an answer.</summary>
    [ObservableProperty] private string _buttonText = "Meds";
    [ObservableProperty] private string _today = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private IReadOnlyList<DoseRow> _doses = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAsNeeded))] private IReadOnlyList<AsNeededRow> _asNeeded = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMeds))] private IReadOnlyList<MedRow> _meds = [];
    /// <summary>Why nothing is listed for today.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasEmptyText))] private string _emptyText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasWarning))] private string _warning = "";
    [ObservableProperty] private bool _showsOffNote;
    /// <summary>This phone has medication that was added elsewhere, and the person has not said yet whether it should remind.</summary>
    [ObservableProperty] private bool _needsChoice;
    [ObservableProperty] private bool _remindersOn;
    [ObservableProperty] private TimeSpan? _refillTime;
    /// <summary>On the PC: where reminders come from, and when the phone last synced.</summary>
    [ObservableProperty] private string _phoneNote = "";

    public MedsViewModel(BoardStore store, PhoneSettings settings, MedReminders reminders, IMedSystem system, Action<Action> onUi,
        TimeProvider? time = null)
    {
        (_store, _settings, _reminders, _system, _onUi, _time) = (store, settings, reminders, system, onUi, time ?? TimeProvider.System);
        store.Changed += OnStoreChanged;
        Refresh();
    }

    /// <summary>For the PC.</summary>
    /// <param name="phone">Read at every refresh.</param>
    public MedsViewModel(BoardStore store, Func<PhoneNews> phone, Action<Action> onUi, TimeProvider? time = null)
    {
        (_store, _phone, _onUi, _time) = (store, phone, onUi, time ?? TimeProvider.System);
        store.Changed += OnStoreChanged;
        Refresh();
    }

    public bool HasAsNeeded => AsNeeded.Count > 0;
    public bool HasMeds => Meds.Count > 0;
    public bool HasEmptyText => EmptyText.Length > 0;
    public bool HasWarning => Warning.Length > 0;

    private DateTimeOffset Now => _time.GetLocalNow();
    private TimeZoneInfo Zone => _time.LocalTimeZone;

    private void OnStoreChanged(bool remote, long version) => _onUi(Refresh);

    /// <summary>Also call it now and then while the app shows, because doses become due by themselves.</summary>
    public void Refresh()
    {
        if (_disposed) return;
        var (meds, history) = _store.Medication();
        var now = Now;
        var today = DateOnly.FromDateTime(now.DateTime);

        int open = MedSchedule.Open(meds, history, now, Zone).Count;
        ButtonText = open == 0 ? "Meds" : $"Meds {open}";
        Today = MedText.Day(today, today);

        var phone = _phone?.Invoke();
        PhoneNote = phone?.Describe(now) ?? "";
        var rows = TodayRows(meds, history, now, today, phone?.KnownUntil ?? DateTimeOffset.MaxValue);
        if (!rows.SequenceEqual(Doses)) Doses = rows;
        var scheduled = rows.FindAll(r => r.Key is not null);
        int done = scheduled.Count(r => r.EntryId is not null && !r.IsMissed && !r.IsUnsure);
        Summary = scheduled.Count == 0 ? "" : $"{done} of {scheduled.Count} done";

        var needed = meds.Where(m => m.AsNeeded && m.State == MedState.Active && !(m.Start > today) && !MedSchedule.IsPast(m, today))
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .Select(m => new AsNeededRow(m.Id, m.Name, MedText.Dose(m.Amount, m.Unit, m.Strength), AsNeededNote(m, history, now), m.Color, m.Shape)).ToList();
        if (!needed.SequenceEqual(AsNeeded)) AsNeeded = needed;

        var all = MedRows(meds, history, now, today);
        if (!all.SequenceEqual(Meds)) Meds = all;
        EmptyText = meds.Count == 0 ? $"No medication yet. Add one with {(_phone is null ? "+" : "Add medication")}." : rows.Count == 0 ? "Nothing planned today." : "";

        if (_reminders is null || _settings is null || _system is null) return;
        bool reminding = _reminders.IsOn;
        bool scheduledMeds = meds.Exists(m => m is { AsNeeded: false, State: MedState.Active } && !MedSchedule.IsPast(m, today));
        NeedsChoice = _settings.MedReminders is null && meds.Count > 0;
        ShowsOffNote = !reminding && scheduledMeds && !NeedsChoice;
        Warning = !reminding || !scheduledMeds ? "" : _system.Problem switch
        {
            MedProblem.Notifications => "Reminders can't be shown, because Android blocks this app's medication notifications.",
            MedProblem.ExactAlarms => "Reminders may be late, because Android does not allow this app exact alarms.",
            _ => ""
        };
        _loading = true;
        try
        {
            RemindersOn = reminding;
            RefillTime = TimeOnly.TryParseExact(_settings.RefillTime, "HH:mm", out var refill) ? refill.ToTimeSpan() : new TimeSpan(10, 0, 0);
        }
        finally { _loading = false; }
    }

    private List<DoseRow> TodayRows(List<MedRecord> meds, List<DoseRecord> history, DateTimeOffset now, DateOnly today, DateTimeOffset knownUntil)
    {
        var rows = new List<(DateTimeOffset At, DoseRow Row)>();
        var byId = meds.ToDictionary(m => m.Id);
        var entries = history.Where(d => d is { Removed: false, State: not DoseState.Undone }
            // One from last night that was taken after midnight also belongs to today
            && (d.Day == today || (d.Day == today.AddDays(-1) && d.At is { } at && DateOnly.FromDateTime(at.DateTime) == today))).ToList();
        foreach (var entry in entries)
        {
            var med = byId.GetValueOrDefault(entry.MedId);
            bool unsure = MedSchedule.IsUnsure(entry, med, knownUntil, Zone);
            var at = entry.Due is { } due ? MedSchedule.Instant(entry.Day, due, Zone) : entry.At ?? now;
            rows.Add((at, new(entry.Due is { } t ? new DoseKey(entry.MedId, entry.Day, t) : null, entry.Id, MedText.Time(at), entry.Name,
                MedText.Dose(entry.Amount, entry.Unit, entry.Strength), "",
                unsure ? PhoneNews.NoAnswer : MedText.State(entry), false, false,
                entry.State == DoseState.Missed && !unsure, med?.Color ?? 0, med?.Shape ?? MedShape.Other, unsure)));
        }

        // A removed entry of a closed dose stays away
        var known = history.Where(d => d.Removed || d.State != DoseState.Undone).Select(d => d.Id).ToHashSet();
        foreach (var dose in meds.SelectMany(m => MedSchedule.Doses(m, today.AddDays(-1), today, Zone)))
        {
            if (known.Contains(dose.Key.RecordId) || (dose.Day < today && dose.Closes <= now)) continue;
            bool isOpen = dose.Due <= now && now < dose.Closes, over = dose.Closes <= now, unsure = over && dose.Closes > knownUntil;
            rows.Add((dose.Due, new(dose.Key, null, MedText.Time(dose.Due), dose.Med.Name,
                MedText.Dose(dose.Time.Amount, dose.Med.Unit, dose.Med.Strength), over ? "" : dose.Med.Instructions,
                unsure ? PhoneNews.NoAnswer : over ? "Missed" : isOpen || dose.Time.Until is not null ? $"until {MedText.Time(dose.Closes)}" : "",
                isOpen, !isOpen && !over, over && !unsure, dose.Med.Color, dose.Med.Shape, unsure)));
        }
        return rows.OrderBy(r => r.At).ThenBy(r => r.Row.Name, StringComparer.OrdinalIgnoreCase).Select(r => r.Row).ToList();
    }

    private string AsNeededNote(MedRecord med, List<DoseRecord> history, DateTimeOffset now)
    {
        var taken = MedSchedule.TakenTimes(med.Id, history).Order().ToList();
        if (taken.Count == 0) return "Not taken yet";
        string note = $"Last {When(taken[^1], now)}";
        return MedSchedule.NextAsNeeded(med, history, now) is { } next ? $"{note}, next from {When(next, now)}" : note;
    }

    /// <summary>The time, with the day when that is not today.</summary>
    private static string When(DateTimeOffset at, DateTimeOffset now)
    {
        at = at.ToOffset(now.Offset);
        return at.Date == now.Date ? MedText.Time(at) : $"{MedText.Date(DateOnly.FromDateTime(at.DateTime))} {MedText.Time(at)}";
    }

    private List<MedRow> MedRows(List<MedRecord> meds, List<DoseRecord> history, DateTimeOffset now, DateOnly today)
    {
        var rows = new List<MedRow>();
        foreach (var part in meds.GroupBy(m => MedSchedule.IsPast(m, today)).OrderBy(g => g.Key))
            foreach (var med in part.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
            {
                bool first = rows.Count == 0 || rows[^1].IsPast != part.Key;
                var next = MedSchedule.Next(med, history, now, Zone);
                string note = part.Key ? "" : med.State == MedState.Paused ? "Paused"
                    : med.Start > today ? $"Starts {MedText.Date(med.Start.Value)}"
                    : next is null ? "" : $"Next {When(next.Due, now)}";
                if (!part.Key && med.End is { } end) note += $"{(note.Length > 0 ? ", " : "")}{(note.Length > 0 ? "last" : "Last")} day {MedText.Date(end)}";
                rows.Add(new(med.Id, first && part.Key ? "Past medication" : "", med.Name,
                    Detail(med), note,
                    part.Key ? "" : MedText.Stock(med, history, now, Zone), !part.Key && MedSchedule.IsLow(med, history, now, Zone), part.Key,
                    med.State == MedState.Paused, med.StockBase is not null, med.Color, med.Shape));
            }
        return rows;
    }

    private static string Detail(MedRecord med)
    {
        if (med.AsNeeded) return $"{MedText.Dose(med.Amount, med.Unit, med.Strength)}, as needed";
        // With different amounts there is no single dose to show
        bool same = med.Times.Select(t => t.Amount).Distinct().Count() == 1;
        return same ? $"{MedText.Dose(med.Times[0].Amount, med.Unit, med.Strength)}, {MedText.Schedule(med)}" : MedText.Schedule(med);
    }

    /// <summary>The person looked at today's list, so the "Missed" notification has done its work.</summary>
    public void Seen() => _reminders?.MissedSeen();

    // ---- Answers ------------------------------------------------------------

    /// <summary>A question to ask before recording this dose as taken, or null.</summary>
    public static string? AskFirst(DoseRow row) => row.IsUpcoming ? $"This is due at {row.Time}. Record it as taken now?" : null;

    /// <summary>False when it has an answer already, for example from the notification.</summary>
    public bool Answer(DoseRow row, DoseState state) => row.Key is { } key && _store.RecordDose(key, state, state == DoseState.Taken ? Now : null);

    /// <summary>A question to ask before recording another as-needed dose, or null. It never forbids one.</summary>
    public string? AskFirst(Guid asNeeded)
    {
        var (meds, history) = _store.Medication();
        if (meds.Find(m => m.Id == asNeeded) is not { } med) return null;
        if (MedSchedule.NextAsNeeded(med, history, Now) is { } next)
            return $"By the limits you entered, the next one is from {When(next, Now)}. Record one as taken now anyway?";
        var last = MedSchedule.TakenTimes(med.Id, history).Order().LastOrDefault();
        return last > Now.AddMinutes(-5) && last <= Now ? $"You recorded one at {MedText.Time(last.ToOffset(Now.Offset))}. Record another?" : null;
    }

    public bool TakeAsNeeded(Guid med) => _store.RecordAsNeeded(med, Now);

    // ---- The list -----------------------------------------------------------

    public void Pause(Guid med) => _store.SetMedState(med, MedState.Paused);
    public void Resume(Guid med) => _store.SetMedState(med, MedState.Active);
    public void End(Guid med) => _store.SetMedState(med, MedState.Ended);
    public void Remove(Guid med, bool history) => _store.RemoveMedication(med, history);

    /// <summary>False when the text is not a usable number.</summary>
    public bool Refill(Guid med, string? text)
    {
        if (!MedText.TryNumber(text, Limits.MedStock, out decimal amount) || amount <= 0) return false;
        _store.Refill(med, amount);
        return true;
    }

    /// <summary>An editor for a new medication (null) or an existing one. Null when that one has gone.</summary>
    public MedEditorViewModel? CreateEditor(Guid? id)
    {
        if (id is null) return new(_store, null, _time);
        return _store.Medication().Meds.Find(m => m.Id == id) is { } med ? new(_store, med, _time) : null;
    }

    public DoseEditorViewModel? CreateDoseEditor(DoseRow row) => DoseEditorViewModel.For(_store, row.EntryId, row.Key, _time);
    public DoseEditorViewModel? CreateDoseEditor(Guid asNeeded) => DoseEditorViewModel.ForNew(_store, asNeeded, _time);

    // ---- Reminders ----------------------------------------------------------

    /// <summary>Call after a medication was added. The phone that adds the first one reminds; others ask.</summary>
    public async Task AddedAsync()
    {
        if (_settings is { MedReminders: null } && _store.Medication().Meds.Count == 1) await SetRemindersAsync(true);
        else if (_reminders is { IsOn: true } && _system is { Problem: MedProblem.Notifications }) await _system.AskAsync();
        Refresh();
    }

    public async Task SetRemindersAsync(bool on)
    {
        if (_reminders is null || _system is null) return;
        _reminders.SetOn(on);
        if (on && _system.Problem == MedProblem.Notifications) await _system.AskAsync();
        Refresh();
    }

    public void FixProblem() => _system?.Fix(_system.Problem);

    partial void OnRemindersOnChanged(bool value)
    {
        if (!_loading) _ = SetRemindersAsync(value);
    }

    partial void OnRefillTimeChanged(TimeSpan? value)
    {
        if (_loading || _settings is null || value is not { } time) return;
        _settings.RefillTime = DailySchedule.ToText(time);
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        _reminders?.Run();
    }

    public void Dispose()
    {
        _disposed = true;
        _store.Changed -= OnStoreChanged;
    }
}
