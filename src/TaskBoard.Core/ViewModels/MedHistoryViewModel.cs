using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>One line of the history.</summary>
/// <param name="Heading">The day, on its first line.</param>
public sealed record HistoryRow(string Heading, Guid? EntryId, DoseKey? Key, string Time, string Name, string Detail, string State,
    bool IsMissed, int Color, MedShape Shape)
{
    public bool HasHeading => Heading.Length > 0;
    public string AccessibleText => $"{Name}, {Detail}, {Time}, {State}";
}

/// <summary>What was taken, skipped and missed, newest first, for all medication or one.</summary>
public sealed partial class MedHistoryViewModel : ObservableObject, IDisposable
{
    public const string All = "All medication";

    private readonly BoardStore _store;
    private readonly Action<Action> _onUi;
    private readonly TimeProvider _time;
    private readonly Func<PhoneNews>? _phone;
    private List<Guid?> _ids = [null];
    private bool _loading;

    [ObservableProperty] private IReadOnlyList<HistoryRow> _rows = [];
    [ObservableProperty] private IReadOnlyList<string> _filters = [All];
    [ObservableProperty] private int _filterIndex;
    [ObservableProperty] private string _summary = "";

    /// <param name="phone">Only on the PC, where answers from the phone can still be on their way.</param>
    public MedHistoryViewModel(BoardStore store, Action<Action> onUi, TimeProvider? time = null, Func<PhoneNews>? phone = null)
    {
        (_store, _onUi, _time, _phone) = (store, onUi, time ?? TimeProvider.System, phone);
        store.Changed += OnStoreChanged;
        Refresh();
    }

    private void OnStoreChanged(bool remote, long version) => _onUi(Refresh);

    partial void OnFilterIndexChanged(int value)
    {
        if (!_loading) Refresh();
    }

    public void Refresh()
    {
        var (meds, history) = _store.Medication();
        var (now, zone) = (_time.GetLocalNow(), _time.LocalTimeZone);
        var today = DateOnly.FromDateTime(now.DateTime);
        var byId = meds.ToDictionary(m => m.Id);
        var knownUntil = _phone?.Invoke().KnownUntil ?? DateTimeOffset.MaxValue;
        var oldest = today.AddDays(-MedSchedule.KeepDays); // the PC can hold older ones, for the stock
        var entries = history.Where(d => d is { Removed: false, State: not DoseState.Undone } && d.Day >= oldest)
            .Select(d => (Entry: d, Stored: true, Unsure: MedSchedule.IsUnsure(d, byId.GetValueOrDefault(d.MedId), knownUntil, zone)))
            // A phone that does not remind does not write these down
            .Concat(MedSchedule.Missing(meds, history, now, zone).Select(d => (Entry: new DoseRecord
            {
                Id = d.Key.RecordId, MedId = d.Med.Id, Day = d.Day, Due = d.Time.At, Name = d.Med.Name, Amount = d.Time.Amount,
                Unit = d.Med.Unit, Strength = d.Med.Strength, State = DoseState.Missed
            }, Stored: false, Unsure: d.Closes > knownUntil))).ToList();

        // Also medication that was removed but left its history. Its newest name counts.
        var names = entries.GroupBy(e => e.Entry.MedId)
            .Select(g => (Id: g.Key, Name: byId.GetValueOrDefault(g.Key)?.Name ?? g.MaxBy(e => e.Entry.Day).Entry.Name))
            .OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var chosen = FilterIndex >= 0 && FilterIndex < _ids.Count ? _ids[FilterIndex] : null;
        List<string> filters = [All, .. names.Select(n => n.Name)];
        _loading = true;
        try
        {
            _ids = [null, .. names.Select(n => (Guid?)n.Id)];
            if (!filters.SequenceEqual(Filters)) Filters = filters;
            FilterIndex = Math.Max(0, _ids.IndexOf(chosen));
        }
        finally { _loading = false; }
        chosen = _ids[FilterIndex];

        var shown = entries.Where(e => chosen is null || e.Entry.MedId == chosen).ToList();
        var rows = new List<HistoryRow>();
        foreach (var day in shown.GroupBy(e => e.Entry.Day).OrderByDescending(g => g.Key))
        {
            string heading = MedText.Day(day.Key, today);
            foreach (var (entry, stored, unsure) in day.OrderByDescending(e => e.Entry.Due ?? TimeOnly.FromDateTime((e.Entry.At ?? now).DateTime)))
            {
                var med = byId.GetValueOrDefault(entry.MedId);
                rows.Add(new(heading, stored ? entry.Id : null, entry.Due is { } due ? new(entry.MedId, entry.Day, due) : null,
                    entry.Due is { } at ? MedText.Time(at) : "As needed", entry.Name, MedText.Dose(entry.Amount, entry.Unit, entry.Strength),
                    unsure ? PhoneNews.NoAnswer : MedText.State(entry), entry.State == DoseState.Missed && !unsure, med?.Color ?? 0, med?.Shape ?? MedShape.Other));
                heading = "";
            }
        }
        if (!rows.SequenceEqual(Rows)) Rows = rows;

        var recent = shown.Where(e => !e.Unsure).Select(e => e.Entry).Where(d => d.Day > today.AddDays(-30)).ToList();
        int planned = recent.Count(d => d.Due is not null), taken = recent.Count(d => d.Due is not null && d.State == DoseState.Taken);
        int needed = recent.Count(d => d.Due is null && d.State == DoseState.Taken);
        var parts = new List<string>();
        if (planned > 0) parts.Add($"Taken {taken} of {planned} in the last 30 days");
        if (needed > 0) parts.Add(planned > 0 ? $"and {needed} as needed" : $"Taken {needed} as needed in the last 30 days");
        Summary = shown.Count == 0 ? "No history yet." : parts.Count == 0 ? "Nothing in the last 30 days." : string.Join(" ", parts) + ".";
    }

    public DoseEditorViewModel? CreateEditor(HistoryRow row) => DoseEditorViewModel.For(_store, row.EntryId, row.Key, _time);

    public void Dispose() => _store.Changed -= OnStoreChanged;
}
