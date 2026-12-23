using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>Corrects one entry of the history: taken, skipped or missed, and when it was taken. Also records an earlier as-needed dose.</summary>
public sealed partial class DoseEditorViewModel : ObservableObject
{
    private readonly BoardStore _store;
    private readonly TimeProvider _time;
    private readonly Guid? _entry, _asNeeded;
    private readonly DoseKey? _key;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsTaken))] private DoseState _state;
    [ObservableProperty] private DateTime? _date;
    [ObservableProperty] private TimeSpan? _at;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _error = "";

    private DoseEditorViewModel(BoardStore store, TimeProvider time, Guid? entry, DoseKey? key, Guid? asNeeded, string title, string subtitle,
        DoseState state, DateTimeOffset at)
    {
        (_store, _time, _entry, _key, _asNeeded, Title, Subtitle) = (store, time, entry, key, asNeeded, title, subtitle);
        (_state, _date, _at) = (state, at.Date, new TimeSpan(at.Hour, at.Minute, 0));
    }

    public string Title { get; }
    public string Subtitle { get; }
    public bool IsTaken => State == DoseState.Taken;
    /// <summary>An as-needed dose was taken or was not there at all.</summary>
    public bool CanChooseState => _asNeeded is null && _key is not null;
    public bool CanRemove => _entry is not null;
    public bool HasError => Error.Length > 0;

    partial void OnDateChanged(DateTime? value) => Error = "";
    partial void OnAtChanged(TimeSpan? value) => Error = "";
    partial void OnStateChanged(DoseState value) => Error = "";

    /// <summary>For a line of today's list or the history. Null when it has gone.</summary>
    internal static DoseEditorViewModel? For(BoardStore store, Guid? entryId, DoseKey? key, TimeProvider time)
    {
        var (meds, history) = store.Medication();
        var now = time.GetLocalNow();
        if (entryId is { } id)
        {
            if (history.Find(d => d.Id == id && !d.Removed) is not { } entry) return null;
            key = entry.Due is { } t ? new(entry.MedId, entry.Day, t) : null;
            return new(store, time, id, key, null, $"{entry.Name}, {MedText.Dose(entry.Amount, entry.Unit, entry.Strength)}",
                Planned(entry.Day, entry.Due), entry.State, entry.At ?? Suggest(entry.Day, entry.Due));
        }
        if (key is not { } dose || meds.Find(m => m.Id == dose.MedId) is not { } med) return null;
        decimal amount = med.Times.FirstOrDefault(t => t.At == dose.At)?.Amount ?? 0;
        return new(store, time, null, key, null, $"{med.Name}, {MedText.Dose(amount, med.Unit, med.Strength)}",
            Planned(dose.Day, dose.At), DoseState.Taken, Suggest(dose.Day, dose.At));

        string Planned(DateOnly day, TimeOnly? due) =>
            due is { } at ? $"Due {MedText.Date(day)} at {MedText.Time(at)}" : "As needed";
        // Late the same day it was probably just taken. For an older one, the time it was due is the best start.
        DateTimeOffset Suggest(DateOnly day, TimeOnly? due)
        {
            var planned = MedSchedule.Instant(day, due ?? TimeOnly.MinValue, time.LocalTimeZone);
            return now - planned < TimeSpan.FromDays(1) ? now : planned;
        }
    }

    internal static DoseEditorViewModel? ForNew(BoardStore store, Guid asNeeded, TimeProvider time) =>
        store.Medication().Meds.Find(m => m.Id == asNeeded) is { } med
            ? new(store, time, null, null, asNeeded, $"{med.Name}, {MedText.Dose(med.Amount, med.Unit, med.Strength)}", "As needed",
                DoseState.Taken, time.GetLocalNow())
            : null;

    public SaveResult Save()
    {
        DateTimeOffset? at = null;
        if (IsTaken)
        {
            if (Date is not { } date || At is not { } time) return Fail("Choose the day and time it was taken.");
            var now = _time.GetLocalNow();
            at = MedSchedule.Instant(DateOnly.FromDateTime(date), TimeOnly.FromTimeSpan(time), _time.LocalTimeZone);
            if (at > now) return Fail("That time is still to come.");
            if (at < now.AddDays(-MedSchedule.KeepDays)) return Fail("History is kept for one year.");
        }
        bool saved = _asNeeded is { } med ? _store.RecordAsNeeded(med, at!.Value)
            : _entry is { } id ? _store.EditDose(id, State, at)
            : _key is { } key && _store.RecordDose(key, State, at, onlyIfOpen: false);
        return saved ? SaveResult.Saved : SaveResult.DeletedElsewhere;
    }

    public void Remove()
    {
        if (_entry is { } id) _store.RemoveDose(id);
    }

    private SaveResult Fail(string message)
    {
        Error = message;
        return SaveResult.Invalid;
    }
}
