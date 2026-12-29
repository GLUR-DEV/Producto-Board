namespace TaskBoard.Core;

/// <summary>Changes to medication and its history. Medication and dose records are never changed in place, so copies can share them.</summary>
public sealed partial class BoardStore
{
    private DateTimeOffset LocalNow => _time.GetLocalNow();
    private DateOnly Today => DateOnly.FromDateTime(LocalNow.DateTime);

    /// <summary>Medication that was not removed, and the history, without copying the whole board.</summary>
    public (List<MedRecord> Meds, List<DoseRecord> History) Medication()
    {
        lock (_gate) return (_doc.Medications.Where(m => !m.Removed).ToList(), _doc.Doses.ToList());
    }

    /// <summary>For the settings of the PC, which only say that there is something: the medication, also what was deleted but left its history.</summary>
    public int MedicationCount()
    {
        lock (_gate)
            return _doc.Medications.Where(m => !m.Removed).Select(m => m.Id).Union(_doc.Doses.Where(d => !d.Removed).Select(d => d.MedId)).Count();
    }

    /// <summary>Adds a medication, or changes the one with this id. False when it was removed meanwhile or the list is full.</summary>
    /// <param name="newStock">What there is now, when the person entered it. Otherwise the count goes on as it was.</param>
    public bool SaveMedication(MedRecord edited, bool isNew, decimal? newStock = null)
    {
        bool saved = false;
        Commit(() =>
        {
            var before = _doc.Medications.Find(m => m.Id == edited.Id);
            if (isNew ? before is not null || _doc.Medications.Count(m => !m.Removed) >= Limits.Meds : before is not { Removed: false }) return false;
            saved = true;
            if (before is not null) Settle([before]); // what was missed under the old times stays as it was
            var next = edited with
            {
                Times = edited.Times.Select(t => t with { From = FromNow(before, t.At) }).ToList(),
                StockBase = edited.StockBase is null ? null : newStock ?? before?.StockBase,
                StockFrom = newStock is null && before is not null ? before.StockFrom : LocalNow
            };
            Put(next);
            return true;
        });
        return saved;
    }

    /// <summary>A time counts from now on. When its dose can be taken at this moment, that one still counts.</summary>
    private DateTimeOffset FromNow(MedRecord? before, TimeOnly at)
    {
        if (before is null) return LocalNow;
        return MedSchedule.Open([before], _doc.Doses, LocalNow, _time.LocalTimeZone).Find(d => d.Time.At == at)?.Due ?? LocalNow;
    }

    /// <summary>Pauses, ends or resumes. Resuming one whose end date has passed also takes that date away.</summary>
    public void SetMedState(Guid id, MedState state) => Commit(() =>
    {
        if (FindMed(id) is not { } med || (med.State == state && !MedSchedule.IsPast(med, Today))) return false;
        Settle([med]);
        var next = med with { State = state };
        if (state == MedState.Active)
            next = next with { End = med.End < Today ? null : med.End, Times = med.Times.Select(t => t with { From = LocalNow }).ToList() };
        Put(next);
        return true;
    });

    /// <summary>Adds what the person got to the stock.</summary>
    public void Refill(Guid id, decimal amount) => Commit(() =>
    {
        if (FindMed(id) is not { StockBase: { } stock } med || amount <= 0) return false;
        // Less than nothing is left when more was taken than was counted. The refill then starts from zero, as shown.
        decimal over = Math.Max(0, MedSchedule.Used(med, _doc.Doses) - stock);
        Put(med with { StockBase = stock + over + amount });
        return true;
    });

    /// <summary>Removes a medication from the list, on every device. Its history stays unless <paramref name="history"/> is true.</summary>
    public void RemoveMedication(Guid id, bool history) => Commit(() =>
    {
        if (FindMed(id) is not { } med) return false;
        if (!history) Settle([med]);
        Drop(med, history);
        return true;
    });

    /// <summary>Everything about medication, on every device, also history that was kept earlier.</summary>
    public void RemoveAllMedication() => Commit(() =>
    {
        var all = _doc.Medications.FindAll(m => !m.HistoryRemoved);
        foreach (var med in all) Drop(med, history: true);
        return all.Count > 0;
    });

    private void Drop(MedRecord med, bool history)
    {
        Put(new MedRecord { Id = med.Id, Removed = true, HistoryRemoved = history });
        if (history) _doc.Doses.RemoveAll(d => d.MedId == med.Id);
    }

    // ---- Doses --------------------------------------------------------------

    /// <summary>
    /// Answers a scheduled dose. With <paramref name="onlyIfOpen"/> nothing happens when it already has an answer, so a
    /// button that is pressed twice or late cannot change one. A missed dose counts as not answered.
    /// </summary>
    public bool RecordDose(DoseKey key, DoseState state, DateTimeOffset? at, bool onlyIfOpen = true)
    {
        bool recorded = false;
        Commit(() =>
        {
            var now = _doc.Doses.Find(d => d.Id == key.RecordId);
            if (onlyIfOpen && now is { Removed: false, State: DoseState.Taken or DoseState.Skipped }) return false;
            var med = FindMed(key.MedId);
            if (now is not { Removed: false } or { State: DoseState.Undone })
            {
                if (med?.Times.FirstOrDefault(t => t.At == key.At) is not { } time) return false;
                now = Entry(med, time.Amount) with { Id = key.RecordId, Day = key.Day, Due = key.At };
            }
            Put(now with { State = state, At = state == DoseState.Taken ? at ?? LocalNow : null });
            return recorded = true;
        });
        return recorded;
    }

    /// <summary>Records one that was taken as needed.</summary>
    public bool RecordAsNeeded(Guid med, DateTimeOffset at)
    {
        bool recorded = false;
        Commit(() =>
        {
            if (FindMed(med) is not { AsNeeded: true } found) return false;
            Put(Entry(found, found.Amount) with { Day = DateOnly.FromDateTime(at.DateTime), State = DoseState.Taken, At = at });
            return recorded = true;
        });
        return recorded;
    }

    /// <summary>Corrects an entry of the history.</summary>
    public bool EditDose(Guid id, DoseState state, DateTimeOffset? at)
    {
        bool found = false;
        Commit(() =>
        {
            if (_doc.Doses.Find(d => d.Id == id && !d.Removed) is not { } dose) return false;
            found = true;
            at = state == DoseState.Taken ? at ?? dose.At ?? LocalNow : null;
            // One that was only written down because its time passed has no stamp. Confirming it makes it the person's answer.
            if ((dose.State, dose.At) == (state, at) && dose.Stamp.Length > 0) return false;
            // An as-needed one belongs to the day on which it was taken
            Put(dose with { State = state, At = at, Day = dose.Due is null && at is { } taken ? DateOnly.FromDateTime(taken.DateTime) : dose.Day });
            return true;
        });
        return found;
    }

    /// <summary>Takes an entry out of the history. When its dose can still be taken, it is waiting for an answer again.</summary>
    public void RemoveDose(Guid id) => Commit(() =>
    {
        if (_doc.Doses.Find(d => d.Id == id && !d.Removed) is not { } dose) return false;
        bool again = dose.Due is { } due && FindMed(dose.MedId) is { } med
            && MedSchedule.Doses(med, dose.Day, dose.Day, _time.LocalTimeZone).Any(d => d.Time.At == due && d.Closes > LocalNow);
        Put(again ? dose with { State = DoseState.Undone, At = null } : MedRules.Clean(dose with { Removed = true, At = null }));
        return true;
    });

    /// <summary>Writes down the doses whose time has passed without an answer. Returns them.</summary>
    public List<DoseKey> SettleMissed()
    {
        var added = new List<DoseKey>();
        Commit(() =>
        {
            added = Settle(_doc.Medications);
            return Prune() || added.Count > 0;
        });
        return added;
    }

    private List<DoseKey> Settle(IReadOnlyList<MedRecord> meds)
    {
        var missing = MedSchedule.Missing(meds, _doc.Doses, LocalNow, _time.LocalTimeZone);
        foreach (var dose in missing)
        {
            var entry = Entry(dose.Med, dose.Time.Amount) with
                { Id = dose.Key.RecordId, Day = dose.Day, Due = dose.Time.At, State = DoseState.Missed, Seq = ++_seq };
            int at = _doc.Doses.FindIndex(d => d.Id == entry.Id);
            // Without a stamp any answer from another device wins. Over an answer that was taken back it needs one.
            if (at < 0) _doc.Doses.Add(entry);
            else _doc.Doses[at] = entry with { Stamp = _clock.Next() };
        }
        return missing.ConvertAll(d => d.Key);
    }

    private static DoseRecord Entry(MedRecord med, decimal amount) =>
        new() { MedId = med.Id, Name = med.Name, Amount = amount, Unit = med.Unit, Strength = med.Strength };

    /// <summary>Forgets history older than a year. Every device does this by itself, so nothing about it is synced.</summary>
    private bool Prune()
    {
        var oldest = Today.AddDays(-MedSchedule.KeepDays);
        // The stock is worked out from the history, so before entries go the count starts anew. Only the phone does this: the PC may
        // not know yet what was taken lately, so it keeps the entries that a count still needs.
        if (_role == StoreRole.Client)
            foreach (var med in _doc.Medications.Where(m => m is { Removed: false, StockBase: not null } && m.StockFrom < LocalNow.AddDays(-300)).ToList())
                Put(med with { StockBase = MedSchedule.Stock(med, _doc.Doses), StockFrom = LocalNow });
        var counted = _role == StoreRole.Client ? []
            : _doc.Medications.Where(m => m is { Removed: false, StockBase: not null }).ToDictionary(m => m.Id, m => m.StockFrom);
        return _doc.Doses.RemoveAll(d => d.Day < oldest && !(counted.TryGetValue(d.MedId, out var from) && d.At > from)) > 0;
    }

    private MedRecord? FindMed(Guid id) => _doc.Medications.Find(m => m.Id == id && !m.Removed);

    private void Put(MedRecord med)
    {
        med = MedRules.Clean(med) with { Stamp = _clock.Next(), Seq = ++_seq };
        int at = _doc.Medications.FindIndex(m => m.Id == med.Id);
        if (at < 0) _doc.Medications.Add(med);
        else _doc.Medications[at] = med;
    }

    private void Put(DoseRecord dose)
    {
        dose = MedRules.Clean(dose) with { Stamp = _clock.Next(), Seq = ++_seq };
        int at = _doc.Doses.FindIndex(d => d.Id == dose.Id);
        if (at < 0) _doc.Doses.Add(dose);
        else _doc.Doses[at] = dose;
    }

    /// <summary>A year of history would make every copy of the board slow, so these records are shared instead of copied.</summary>
    private BoardDocument CopyDocument()
    {
        var (meds, doses, runs, asks) = (_doc.Medications, _doc.Doses, _doc.Runs, _doc.Asks);
        (_doc.Medications, _doc.Doses, _doc.Runs, _doc.Asks) = ([], [], [], []);
        try
        {
            var copy = Copy(_doc);
            (copy.Medications, copy.Doses, copy.Runs, copy.Asks) = (meds.ToList(), doses.ToList(), runs.ToList(), asks.ToList());
            return copy;
        }
        finally { (_doc.Medications, _doc.Doses, _doc.Runs, _doc.Asks) = (meds, doses, runs, asks); }
    }
}
