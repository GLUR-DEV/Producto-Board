using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TaskBoard.Core.ViewModels;

/// <summary>One time of day in the editor. A new one starts empty, because the app never suggests a time.</summary>
public sealed partial class MedTimeRow : ObservableObject
{
    [ObservableProperty] private TimeSpan? _at;
    [ObservableProperty] private bool _hasUntil;
    [ObservableProperty] private TimeSpan? _until;
    [ObservableProperty] private string _amount = "";
}

/// <summary>Adds or edits a medication. Everything is on one page; the less used parts are folded.</summary>
public sealed partial class MedEditorViewModel : ObservableObject
{
    public const string OwnUnitChoice = "Other...";
    public static readonly IReadOnlyList<int> RepeatMinuteChoices = [5, 10, 15, 30];
    public static readonly IReadOnlyList<int> RepeatCountChoices = [0, 1, 3, 6];

    private readonly BoardStore _store;
    private readonly TimeProvider? _time;
    private readonly MedRecord? _before;
    private readonly string _firstState, _firstStock;

    [ObservableProperty] private string _name = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOwnUnit), nameof(StockCaption))] private string _unitChoice = "tablet";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StockCaption))] private string _ownUnit = "";
    [ObservableProperty] private string _strength = "";
    [ObservableProperty] private string _instructions = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LookSummary))] private int _color;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LookSummary))] private MedShape _shape;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsScheduled))] private bool _asNeeded;
    [ObservableProperty] private string _amount = "";
    [ObservableProperty] private string _hoursApart = "";
    [ObservableProperty] private string _maxPerDay = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PeriodSummary))] private bool _hasStart;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PeriodSummary))] private DateTime? _start;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PeriodSummary))] private bool _hasEnd;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PeriodSummary))] private DateTime? _end;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(RepeatSummary))] private int _repeatMinutes = 10;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RepeatSummary))] private int _repeatCount = 3;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StockSummary))] private bool _countsStock;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StockSummary))] private string _stock = "";
    [ObservableProperty] private string _warnDays = "7";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _error = "";

    public MedEditorViewModel(BoardStore store, MedRecord? before, TimeProvider? time = null)
    {
        (_store, _before, _time) = (store, before, time);
        var today = (time ?? TimeProvider.System).GetLocalNow().Date;
        (Start, End) = (today, today);
        Days = DailySchedule.Week.Select(d => new ScheduleDay(d) { IsOn = before is null || before.AsNeeded || before.Days.Contains(d) }).ToList();
        if (before is null) Times.Add(new());
        else
        {
            (Name, Strength, Instructions, Color, Shape, AsNeeded) =
                (before.Name, before.Strength, before.Instructions, before.Color, before.Shape, before.AsNeeded);
            if (MedText.Units.Contains(before.Unit)) UnitChoice = before.Unit;
            else (UnitChoice, OwnUnit) = (OwnUnitChoice, before.Unit);
            if (AsNeeded) Amount = MedText.Number(before.Amount);
            (HoursApart, MaxPerDay) = (before.HoursApart is { } h ? MedText.Number(h) : "", before.MaxPerDay?.ToString() ?? "");
            foreach (var t in before.Times)
                Times.Add(new() { At = t.At.ToTimeSpan(), HasUntil = t.Until is not null, Until = t.Until?.ToTimeSpan(), Amount = MedText.Number(t.Amount) });
            if (Times.Count == 0) Times.Add(new());
            if (before.Start is { } start) (HasStart, Start) = (true, start.ToDateTime(TimeOnly.MinValue));
            if (before.End is { } end) (HasEnd, End) = (true, end.ToDateTime(TimeOnly.MinValue));
            (RepeatMinutes, RepeatCount, WarnDays) = (before.RepeatMinutes, before.RepeatCount, before.WarnDays.ToString());
            if (MedSchedule.Stock(before, store.Medication().History) is { } left) (CountsStock, Stock) = (true, MedText.Number(left));
        }
        (_firstState, _firstStock) = (StateText(), Stock);
    }

    public bool IsNew => _before is null;

    /// <summary>A fresh editor with what another device saved, or null when the medication has gone.</summary>
    public MedEditorViewModel? Newer() =>
        _store.Medication().Meds.Find(m => m.Id == _before?.Id) is { } med ? new(_store, med, _time) : null;
    public IReadOnlyList<string> UnitChoices { get; } = [.. MedText.Units, OwnUnitChoice];
    public IReadOnlyList<ScheduleDay> Days { get; }
    public ObservableCollection<MedTimeRow> Times { get; } = [];

    public bool IsOwnUnit => UnitChoice == OwnUnitChoice;
    public bool IsScheduled => !AsNeeded;
    public bool CanAddTime => Times.Count < Limits.MedTimes;
    public bool HasError => Error.Length > 0;
    public bool HasChanges => StateText() != _firstState;
    private string Unit => IsOwnUnit ? OwnUnit.Trim() : UnitChoice;

    // Shown on the folded parts, so what is set can be seen without opening them
    public string LookSummary => $"{MedLook.Colors[Color].Name}, {Shape.ToString().ToLowerInvariant()}";
    public string PeriodSummary => (HasStart ? Start : null, HasEnd ? End : null) switch
    {
        (null, null) => "No dates",
        ({ } s, null) => $"From {Date(s)}",
        (null, { } e) => $"Until {Date(e)}",
        ({ } s, { } e) => $"{Date(s)} to {Date(e)}"
    };
    public string RepeatSummary => RepeatCount == 0 ? "Only the last call" : $"Every {RepeatMinutes} minutes, {(RepeatCount == 1 ? "once" : $"{RepeatCount} times")}";
    public string StockSummary => CountsStock ? Stock.Trim().Length > 0 ? $"{Stock.Trim()} left" : "Counted" : "Not counted";
    public string StockCaption => $"How many you have now ({(Unit.Length == 0 ? "pieces" : Unit)})";

    private static string Date(DateTime date) => MedText.Date(DateOnly.FromDateTime(date));

    [RelayCommand]
    private void ToggleDay(ScheduleDay day) => day.IsOn = !day.IsOn;

    /// <summary>Adds an empty time with the amount of the first one.</summary>
    [RelayCommand]
    private void AddTime()
    {
        if (!CanAddTime) return;
        Times.Add(new() { Amount = Times.Count > 0 ? Times[0].Amount : "" });
        OnPropertyChanged(nameof(CanAddTime));
    }

    [RelayCommand]
    private void RemoveTime(MedTimeRow row)
    {
        Times.Remove(row);
        OnPropertyChanged(nameof(CanAddTime));
    }

    /// <summary>
    /// What a change on another device would lose here. Not the stamp, what is left and when the times began to count: those also
    /// change without anyone editing, and saving keeps them.
    /// </summary>
    private static string Content(MedRecord med) => MedRules.Show(med with
    {
        Stamp = "", StockFrom = default, StockBase = med.StockBase is null ? null : 0, Times = med.Times.Select(t => t with { From = default }).ToList()
    });

    /// <param name="replace">Saves over a change that another device made since this editor was opened.</param>
    public SaveResult Save(bool replace = false)
    {
        Error = "";
        if (Name.Trim().Length == 0) return Fail("Please enter a name.");
        if (Unit.Length == 0) return Fail("Please enter the unit, such as patch.");

        decimal amount = 1;
        decimal? hours = null;
        int? max = null;
        var times = new List<MedTime>();
        var days = Days.Where(d => d.IsOn).Select(d => d.Day).ToList();
        if (AsNeeded)
        {
            if (!TryAmount(Amount, out amount)) return Fail("Enter the amount per dose, such as 1, 0.5 or 2.25.");
            if (HoursApart.Trim().Length > 0)
            {
                if (!MedText.TryNumber(HoursApart, 24 * 7, out decimal h) || h <= 0) return Fail("Enter the hours apart as a number, such as 4 or 6.5, or leave it empty.");
                hours = h;
            }
            if (MaxPerDay.Trim().Length > 0)
            {
                if (!int.TryParse(MaxPerDay.Trim(), out int m) || m is < 1 or > 99) return Fail("Enter the most per day as a whole number, or leave it empty.");
                max = m;
            }
        }
        else
        {
            if (days.Count == 0) return Fail("Choose at least one day.");
            if (Times.Count == 0) return Fail("Add at least one time.");
            foreach (var row in Times)
            {
                if (row.At is not { } at) return Fail("Choose the time for every dose.");
                string shown = MedText.Time(TimeOnly.FromTimeSpan(at));
                if (!TryAmount(row.Amount, out decimal each)) return Fail($"Enter the amount for {shown}, such as 1, 0.5 or 2.25.");
                if (row.HasUntil && row.Until is null) return Fail($"Choose until when the {shown} dose can be taken, or remove that.");
                times.Add(new(TimeOnly.FromTimeSpan(at), row.HasUntil ? TimeOnly.FromTimeSpan(row.Until!.Value) : null, each));
            }
            if (times.GroupBy(t => t.At).FirstOrDefault(g => g.Count() > 1) is { } twice) return Fail($"{MedText.Time(twice.Key)} is in the list twice.");
            foreach (var time in times.Where(t => t.Until is not null))
            {
                if (time.Until == time.At) return Fail($"The {MedText.Time(time.At)} dose must be possible for longer than a moment.");
                if (time.Until!.Value - time.At > MedSchedule.Gap(times.Select(t => t.At), time.At))
                    return Fail($"The {MedText.Time(time.At)} dose can't be taken until {MedText.Time(time.Until.Value)}, because the next one is due before that.");
            }
        }

        DateOnly? start = HasStart && Start is { } s ? DateOnly.FromDateTime(s) : null, end = HasEnd && End is { } e ? DateOnly.FromDateTime(e) : null;
        if (end < start) return Fail("The end date is before the start date.");

        decimal stock = 0;
        int warn = _before?.WarnDays ?? 7;
        if (CountsStock)
        {
            if (!MedText.TryNumber(Stock, Limits.MedStock, out stock)) return Fail("Enter how many you have now, such as 28.");
            if (!int.TryParse(WarnDays.Trim(), out warn) || warn is < 1 or > 90) return Fail("Enter a number of days from 1 to 90 for the refill warning.");
        }
        bool newStock = CountsStock && (_before?.StockBase is null || Stock.Trim() != _firstStock);

        var current = _before is null ? null : _store.Medication().Meds.Find(m => m.Id == _before.Id);
        if (!replace && current is not null && Content(current) != Content(_before!)) return SaveResult.ChangedElsewhere;

        var med = (_before ?? new MedRecord()) with
        {
            // Not in this editor, so one that was paused elsewhere stays paused
            State = current?.State ?? _before?.State ?? MedState.Active,
            Name = Name.Trim(), Unit = Unit, Strength = Strength.Trim(), Instructions = Instructions.Trim(), Color = Color, Shape = Shape,
            AsNeeded = AsNeeded, Amount = amount, HoursApart = hours, MaxPerDay = max, Days = AsNeeded ? [] : days, Times = times,
            Start = start, End = end, RepeatMinutes = RepeatMinutes, RepeatCount = RepeatCount,
            StockBase = CountsStock ? stock : null, WarnDays = warn
        };
        if (_store.SaveMedication(med, IsNew, newStock ? stock : null)) return SaveResult.Saved;
        return IsNew ? Fail($"You can add up to {Limits.Meds} medications.") : SaveResult.DeletedElsewhere;
    }

    private static bool TryAmount(string text, out decimal amount) => MedText.TryNumber(text, Limits.MedAmount, out amount) && amount > 0;

    private SaveResult Fail(string message)
    {
        Error = message;
        return SaveResult.Invalid;
    }

    private string StateText() => JsonSerializer.Serialize(new object?[]
    {
        Name, UnitChoice, OwnUnit, Strength, Instructions, Color, Shape, AsNeeded, Amount, HoursApart, MaxPerDay,
        Days.Select(d => d.IsOn), Times.Select(t => new { t.At, t.HasUntil, t.Until, t.Amount }),
        HasStart ? Start : null, HasEnd ? End : null, RepeatMinutes, RepeatCount, CountsStock, Stock, WarnDays
    });
}
