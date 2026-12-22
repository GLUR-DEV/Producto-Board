using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TaskBoard.Core.ViewModels;

/// <summary>One weekday box of the schedule.</summary>
public sealed partial class ScheduleDay(DayOfWeek day) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AccessibleText))] private bool _isOn;

    public DayOfWeek Day => day;
    public string ShortName => DailySchedule.ShortName(day);
    public string AccessibleText => $"{day}, {(IsOn ? "on" : "off")}";
}

/// <summary>The daily schedule part of Settings. Same presets and rules as the desktop's Settings; the PC runs the schedule.</summary>
public sealed partial class ScheduleViewModel : ObservableObject, IDisposable
{
    private readonly BoardStore _store;
    private readonly Action<Action> _onUi;
    private List<DayOfWeek> _loadedDays = [];
    private TimeSpan _loadedTime;
    private bool _updating; // true while the code (not the person) changes the preset or the days

    [ObservableProperty] private DailyFrequency _frequency;
    [ObservableProperty] private TimeSpan? _time;
    [ObservableProperty] private string _message = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _error = "";

    /// <param name="onUi">Runs an action on the UI thread. Tests pass a direct call.</param>
    public ScheduleViewModel(BoardStore store, Action<Action> onUi)
    {
        (_store, _onUi) = (store, onUi);
        Load();
        store.Changed += OnStoreChanged;
    }

    /// <summary>Monday first.</summary>
    public IReadOnlyList<ScheduleDay> Days { get; } = DailySchedule.Week.Select(d => new ScheduleDay(d)).ToList();
    public bool HasError => Error.Length > 0;
    public bool HasChanges => DaysChanged || TimeChanged;

    private List<DayOfWeek> Ticked => Days.Where(d => d.IsOn).Select(d => d.Day).ToList();
    private bool DaysChanged => !Ticked.ToHashSet().SetEquals(_loadedDays);
    private bool TimeChanged => Time is { } time && time != _loadedTime;

    // Another device's change is shown at once, unless this one is being edited
    private void OnStoreChanged(bool remote, long version) => _onUi(() =>
    {
        if (HasChanges) return;
        var (days, time) = (_loadedDays, _loadedTime);
        Load();
        if (time != _loadedTime || !days.SequenceEqual(_loadedDays)) Message = ""; // "Saved" would describe the old one
    });

    private void Load()
    {
        var (days, time) = DailySchedule.Of(_store.Snapshot());
        bool newDays = !days.ToHashSet().SetEquals(_loadedDays) || DaysChanged;
        (_loadedDays, _loadedTime) = (days, time);
        _updating = true;
        try
        {
            Time = time;
            if (newDays)
            {
                Tick(days);
                Frequency = DailySchedule.Classify(days);
            }
        }
        finally { _updating = false; }
    }

    private void Tick(IReadOnlyCollection<DayOfWeek> days)
    {
        foreach (var day in Days) day.IsOn = days.Contains(day.Day);
    }

    /// <summary>Choosing a preset fills in the days. Custom leaves them as they are.</summary>
    partial void OnFrequencyChanged(DailyFrequency value)
    {
        if (_updating) return;
        switch (value)
        {
            case DailyFrequency.Daily: Tick(DailySchedule.AllDays()); break;
            case DailyFrequency.Weekdays: Tick(DailySchedule.WeekdaysOnly()); break;
            case DailyFrequency.Weekly when Ticked.Count != 1: Tick([DayOfWeek.Monday]); break;
        }
        Edited();
    }

    partial void OnTimeChanged(TimeSpan? value)
    {
        if (!_updating) Edited();
    }

    /// <summary>Weekly always has exactly one day, so tapping another moves it there. Otherwise the preset becomes Custom.</summary>
    [RelayCommand]
    private void ToggleDay(ScheduleDay day)
    {
        if (Frequency == DailyFrequency.Weekly) Tick([day.Day]);
        else
        {
            day.IsOn = !day.IsOn;
            _updating = true;
            try { Frequency = DailyFrequency.Custom; }
            finally { _updating = false; }
        }
        Edited();
    }

    private void Edited()
    {
        if (!HasChanges) Load(); // back to where it was: catch up with anything another device changed meanwhile
        (Error, Message) = ("", HasChanges ? "Not saved yet." : "");
    }

    [RelayCommand]
    private void Save()
    {
        if (Ticked.Count == 0)
        {
            (Error, Message) = ("Tick at least one day for the daily tasks.", "");
            return;
        }
        // Only what was changed here, so the other part keeps what another device set
        _store.SetSchedule(DaysChanged ? Ticked : null,
            TimeChanged ? DailySchedule.ToText(Time!.Value) : null);
        Load();
        (Error, Message) = ("", $"Saved. Daily tasks are added {DailySchedule.Describe(_loadedDays, _loadedTime)}.");
    }

    public void Dispose() => _store.Changed -= OnStoreChanged;
}
