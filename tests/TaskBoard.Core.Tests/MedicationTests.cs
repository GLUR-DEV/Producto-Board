using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

/// <summary>When doses are due, stock, limits, syncing and the file. Wednesday 23 December 2026 unless said otherwise.</summary>
public class MedicationTests
{
    private sealed class Clock : TimeProvider
    {
        public TimeZoneInfo Zone = TimeZoneInfo.Utc;
        public DateTimeOffset Now = new(2026, 12, 23, 7, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => Zone;
    }

    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
    private readonly Clock _clock = new();
    private readonly BoardStore _store;

    public MedicationTests() => _store = new(BoardStore.CreateEmpty(), StoreRole.Client, _clock);

    private static TimeOnly T(int hour, int minute = 0) => new(hour, minute);
    private void At(int day, int hour, int minute = 0) => _clock.Now = new(2026, 12, day, hour, minute, 0, TimeSpan.Zero);
    private static DateOnly D(int day) => new(2026, 12, day);

    private static MedRecord Med(params MedTime[] times) => new() { Name = "A", Days = DailySchedule.AllDays(), Times = times };

    private MedRecord Add(MedRecord med, decimal? stock = null)
    {
        Assert.True(_store.SaveMedication(med with { StockBase = stock }, isNew: true, stock));
        return Get(med.Id);
    }

    private MedRecord Get(Guid id) => _store.Medication().Meds.Single(m => m.Id == id);
    private List<DoseRecord> History => _store.Medication().History;
    private List<Dose> Open() => MedSchedule.Open(_store.Medication().Meds, History, _clock.GetLocalNow(), _clock.Zone);
    private DoseRecord Entry(Guid med, int day, int hour) => History.Single(d => d.Id == new DoseKey(med, D(day), T(hour)).RecordId);

    [Theory]
    [InlineData("8 am", 8, 0)]
    [InlineData("8:30pm", 20, 30)]
    [InlineData(" 8.30 PM ", 20, 30)]
    [InlineData("8p", 20, 0)]
    [InlineData("8 a.m.", 8, 0)]
    [InlineData("12 am", 0, 0)]
    [InlineData("12:15 pm", 12, 15)]
    [InlineData("20:30", 20, 30)]
    [InlineData("0:30", 0, 30)]
    [InlineData("00:00", 0, 0)]
    [InlineData("8:00 AM", 8, 0)]
    public void ReadsATypedTime(string text, int hour, int minute)
    {
        Assert.True(MedText.TryTime(text, out var time));
        Assert.Equal(T(hour, minute), time);
        Assert.True(MedText.TryTime(MedText.Time(time), out var again)); // what is shown can be read back
        Assert.Equal(time, again);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("8")]
    [InlineData("20")]
    [InlineData("8:30")]
    [InlineData("08:30")]
    [InlineData("12:30")]
    [InlineData("24:00")]
    [InlineData("13 pm")]
    [InlineData("0 am")]
    [InlineData("8:60 am")]
    [InlineData("8:3 am")]
    [InlineData("830pm")]
    [InlineData("noon")]
    public void RefusesATimeThatIsUnclear(string? text) => Assert.False(MedText.TryTime(text, out _));

    [Fact]
    public void ThePCKeepsOldDosesThatTheStockStillNeeds()
    {
        BoardStore Store(StoreRole role) => new(BoardStore.CreateEmpty(), role, _clock);
        var pc = Store(StoreRole.Hub);
        var med = new MedRecord { Name = "C", AsNeeded = true, StockBase = 10 };
        var other = new MedRecord { Name = "D", AsNeeded = true };
        pc.SaveMedication(med, true, 10);
        pc.SaveMedication(other, true);
        _clock.Now = _clock.Now.AddHours(1);
        pc.RecordAsNeeded(med.Id, _clock.Now);
        pc.RecordAsNeeded(other.Id, _clock.Now);
        _clock.Now = _clock.Now.AddDays(400);
        pc.MergeFrom(BoardStore.CreateEmpty());
        var (meds, history) = pc.Medication();
        Assert.Equal(med.Id, Assert.Single(history).MedId);
        Assert.Equal(9m, MedSchedule.Stock(meds.Single(m => m.Id == med.Id), history));
    }

    [Fact]
    public void ADoseIsOpenUntilItsWindowClosesAndThenMissed()
    {
        var med = Add(Med(new MedTime(T(8), T(9), 2), new MedTime(T(20), null, 1)));
        At(23, 7, 59);
        Assert.Empty(Open());
        At(23, 8);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero), Assert.Single(Open()).Closes);
        Assert.Empty(_store.SettleMissed());
        At(23, 9);
        Assert.Empty(Open());
        Assert.Equal(new DoseKey(med.Id, D(23), T(8)), Assert.Single(_store.SettleMissed()));
        Assert.Empty(_store.SettleMissed());
        Assert.Equal(DoseState.Missed, Entry(med.Id, 23, 8).State);
        At(23, 21, 59); // two hours without an end time
        Assert.Single(Open());
        At(23, 22);
        Assert.Empty(Open());
    }

    [Fact]
    public void AWindowCanPassMidnightAndTheUsualOneEndsAtTheNextTime()
    {
        Add(Med(new MedTime(T(23), T(0, 30), 1), new MedTime(T(8), null, 1), new MedTime(T(9), null, 1)));
        At(24, 0, 29);
        Assert.Equal(D(23), Assert.Single(Open()).Day);
        At(24, 0, 30);
        Assert.Empty(Open());
        At(24, 9);
        Assert.Equal(T(9), Assert.Single(Open()).Time.At); // the 8:00 one closed when this one became due
    }

    [Fact]
    public void WeekdaysStartAndEndAreKept()
    {
        var med = Med(new MedTime(T(8), null, 1)) with
            { Days = [DayOfWeek.Monday, DayOfWeek.Friday], Start = D(25), End = D(28) };
        Assert.Equal([D(25), D(28)], MedSchedule.Doses(med, D(1), D(31), TimeZoneInfo.Utc).Select(d => d.Day));
        Assert.Equal(D(25), MedSchedule.Next(med, [], _clock.Now, TimeZoneInfo.Utc)!.Day);
        var later = Med(new MedTime(T(8), null, 1)) with { Start = new DateOnly(2027, 3, 1) };
        Assert.Equal(later.Start, MedSchedule.Next(later, [], _clock.Now, TimeZoneInfo.Utc)!.Day);
        Assert.True(MedSchedule.IsPast(med, D(29)));
        Assert.Null(MedSchedule.Next(med, [], new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));
    }

    [Fact]
    public void TimesFollowTheClockThroughDaylightSaving()
    {
        // 29 March 2026: 2:00 becomes 3:00. 25 October 2026: 3:00 becomes 2:00.
        DateTimeOffset At(int month, int day, int hour, int minute) => MedSchedule.Instant(new(2026, month, day), T(hour, minute), Amsterdam);
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 3, 0, 0, TimeSpan.FromHours(2)), At(3, 29, 2, 30));
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(2)), At(10, 25, 2, 30));
        Assert.Equal(TimeSpan.FromHours(23), At(3, 29, 8, 0) - At(3, 28, 8, 0));
        var skipped = Med(new MedTime(T(2, 0), T(2, 45), 1));
        var dose = Assert.Single(MedSchedule.Doses(skipped, new(2026, 3, 29), new(2026, 3, 29), Amsterdam));
        Assert.True(dose.Closes > dose.Due);
    }

    [Fact]
    public void TravelMovesTheDosesButNotTheAnswers()
    {
        var med = Add(Med(new MedTime(T(8), null, 1)));
        At(23, 8);
        Assert.True(_store.RecordDose(new(med.Id, D(23), T(8)), DoseState.Taken, null));
        _clock.Zone = TimeZoneInfo.CreateCustomTimeZone("west", TimeSpan.FromHours(-5), "west", "west");
        At(23, 13); // 8:00 there
        Assert.Empty(Open());
        At(24, 13);
        Assert.Equal(D(24), Assert.Single(Open()).Day);
    }

    [Fact]
    public void AddingEditingAndPausingNeverCreateMissedDoses()
    {
        At(23, 10);
        var med = Add(Med(new MedTime(T(8), null, 1), new MedTime(T(9, 30), T(11), 1)));
        Assert.Empty(Open());
        Assert.Empty(_store.SettleMissed());

        At(25, 9, 45);
        Assert.True(_store.SaveMedication(med with { Times = [new(T(9, 30), T(11), 2), new(T(7), null, 1)] }, isNew: false));
        Assert.Equal(3, History.Count); // 24 Dec twice and 25 Dec 8:00, under the old times
        Assert.Equal(2, Assert.Single(Open()).Time.Amount); // the one that is open stays open
        At(25, 11);
        Assert.Single(_store.SettleMissed()); // 9:30, but not the new 7:00

        _store.SetMedState(med.Id, MedState.Paused);
        At(28, 12);
        Assert.Empty(_store.SettleMissed());
        _store.SetMedState(med.Id, MedState.Active);
        Assert.Empty(_store.SettleMissed());
        At(29, 7);
        Assert.Single(Open());
    }

    [Fact]
    public void AnAnswerKeepsTheDoseOfThatMoment()
    {
        var med = Add(Med(new MedTime(T(8), null, 1)) with { Strength = "10 mg" });
        var key = new DoseKey(med.Id, D(23), T(8));
        At(23, 8, 5);
        Assert.True(_store.RecordDose(key, DoseState.Taken, null));
        Assert.False(_store.RecordDose(key, DoseState.Skipped, null)); // a button pressed twice or late
        _store.SaveMedication(Get(med.Id) with { Name = "B", Times = [new(T(8), null, 5)] }, isNew: false);
        var entry = Assert.Single(History);
        Assert.Equal(("A", 1m, "10 mg", DoseState.Taken), (entry.Name, entry.Amount, entry.Strength, entry.State));
        Assert.Equal(key, DoseKey.Parse(key.ToString()));
        Assert.Null(DoseKey.Parse("x"));
    }

    [Fact]
    public void AnAnswerCanBeTakenBackWhileTheDoseIsOpen()
    {
        var med = Add(Med(new MedTime(T(8), T(9), 1)));
        var key = new DoseKey(med.Id, D(23), T(8));
        At(23, 8, 5);
        _store.RecordDose(key, DoseState.Taken, null);
        Assert.Empty(Open());
        _store.RemoveDose(key.RecordId);
        Assert.Single(Open());
        At(23, 9);
        Assert.Single(_store.SettleMissed());
        Assert.True(_store.RecordDose(key, DoseState.Taken, null)); // taken late after all
        Assert.Equal(DoseState.Taken, Entry(med.Id, 23, 8).State);
        _store.RemoveDose(key.RecordId); // closed by now, so it stays away
        Assert.True(Assert.Single(History).Removed);
        Assert.Empty(_store.SettleMissed());
    }

    [Fact]
    public void StockFollowsTheHistory()
    {
        var med = Add(Med(new MedTime(T(8), null, 2)), stock: 10);
        decimal? Left() => MedSchedule.Stock(Get(med.Id), History);
        int? Days() => MedSchedule.DaysLeft(Get(med.Id), History, _clock.Now, TimeZoneInfo.Utc);
        Assert.Equal((10m, 4), (Left(), Days()));
        At(23, 8);
        var key = new DoseKey(med.Id, D(23), T(8));
        _store.RecordDose(key, DoseState.Taken, null);
        Assert.Equal((8m, 4), (Left(), Days()));
        _store.EditDose(key.RecordId, DoseState.Skipped, null);
        Assert.Equal(10m, Left());
        _store.EditDose(key.RecordId, DoseState.Taken, _clock.Now);
        _store.Refill(med.Id, 28);
        Assert.Equal(36m, Left());

        // Counting anew: a dose recorded for a time before the count was in it already
        _store.SaveMedication(Get(med.Id), isNew: false, newStock: 1);
        Assert.Equal((1m, 0), (Left(), Days())); // not enough for tomorrow
        At(24, 8);
        _store.RecordDose(new(med.Id, D(24), T(8)), DoseState.Taken, null);
        Assert.Equal(0m, Left());
        _store.Refill(med.Id, 5); // one too many was taken; the refill counts in full
        Assert.Equal(5m, Left());

        _store.SaveMedication(Get(med.Id) with { End = D(25) }, isNew: false);
        Assert.Null(Days()); // enough until the end
        Assert.False(MedSchedule.IsLow(Get(med.Id), History, _clock.Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void AsNeededShowsWhenTheNextOneIsPossible()
    {
        var med = Add(new MedRecord { Name = "C", AsNeeded = true, Amount = 1, HoursApart = 4, MaxPerDay = 3 }, stock: 20);
        DateTimeOffset? Next() => MedSchedule.NextAsNeeded(Get(med.Id), History, _clock.Now);
        Assert.Null(Next());
        At(23, 8); Assert.True(_store.RecordAsNeeded(med.Id, _clock.Now));
        Assert.Equal(new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero), Next());
        At(23, 12); Assert.Null(Next()); _store.RecordAsNeeded(med.Id, _clock.Now);
        At(23, 23); _store.RecordAsNeeded(med.Id, _clock.Now);
        At(24, 4);
        Assert.Equal(new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero), Next()); // three in 24 hours, also after midnight
        At(24, 8); Assert.Null(Next());
        Assert.Equal(17m, MedSchedule.Stock(Get(med.Id), History));
        Assert.Equal(170, MedSchedule.DaysLeft(Get(med.Id), History, _clock.Now, TimeZoneInfo.Utc));
        Assert.Empty(_store.SettleMissed());
    }

    // ---- Syncing ------------------------------------------------------------

    private static BoardStore Pc(Clock clock) => new(BoardStore.CreateEmpty(), StoreRole.Hub, clock);

    private static void Sync(BoardStore a, BoardStore b)
    {
        b.MergeFrom(a.Snapshot());
        a.MergeFrom(b.Snapshot());
    }

    private static string Shown(BoardStore store) => System.Text.Json.JsonSerializer.Serialize(new
    {
        Meds = store.Snapshot().Medications.OrderBy(m => m.Id).Select(m => m with { Seq = null }),
        Doses = store.Snapshot().Doses.OrderBy(d => d.Id).Select(d => d with { Seq = null })
    });

    [Fact]
    public void AnAnswerWinsOverAMissThatAnotherPhoneNotedLater()
    {
        var other = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client, _clock);
        var pc = Pc(_clock);
        var med = Add(Med(new MedTime(T(8), null, 1)));
        Sync(_store, pc); Sync(other, pc);
        At(23, 8);
        _store.RecordDose(new(med.Id, D(23), T(8)), DoseState.Taken, null);
        At(23, 12);
        Assert.Single(other.SettleMissed());
        Sync(other, pc); Sync(_store, pc); Sync(other, pc);
        Assert.Equal(DoseState.Taken, Assert.Single(other.Medication().History).State);
        Assert.Equal(Shown(_store), Shown(pc));
        Assert.Equal(Shown(_store), Shown(other));
    }

    [Fact]
    public void DeletingWithHistoryReachesEveryDeviceForGood()
    {
        var pc = Pc(_clock);
        var kept = Add(Med(new MedTime(T(8), null, 1)));
        At(23, 8);
        _store.RecordDose(new(kept.Id, D(23), T(8)), DoseState.Taken, null);
        _store.RemoveMedication(kept.Id, history: false);
        Sync(_store, pc);
        Assert.Empty(pc.Medication().Meds);
        Assert.Single(pc.Medication().History);
        Assert.Equal(1, pc.MedicationCount()); // the history that was kept can still be deleted on the PC

        var med = Add(Med(new MedTime(T(9), null, 1)));
        Sync(_store, pc);
        pc.RemoveAllMedication(); // the button on the PC
        At(23, 9);
        _store.RecordDose(new(med.Id, D(23), T(9)), DoseState.Taken, null); // on the phone, not knowing yet
        _store.SaveMedication(Get(med.Id) with { Name = "edited later" }, isNew: false);
        Sync(_store, pc); Sync(_store, pc);
        foreach (var store in new[] { _store, pc })
        {
            Assert.Empty(store.Snapshot().Doses);
            Assert.Equal(0, store.MedicationCount());
            Assert.All(store.Snapshot().Medications, m => Assert.True(m is { HistoryRemoved: true, Name: "" }));
        }
    }

    [Fact]
    public void MergingGivesTheSameResultInAnyOrder()
    {
        var random = new Random(5);
        var ids = Enumerable.Range(1, 3).Select(i => new Guid(i, 0, 0, new byte[8])).ToList();
        BoardDocument Some()
        {
            var doc = new BoardDocument { DeviceId = "00000000" };
            foreach (var id in ids)
            {
                bool removed = random.Next(4) == 0;
                if (random.Next(4) > 0)
                    doc.Medications.Add(new()
                    {
                        Id = id, Name = removed ? "" : $"n{random.Next(3)}", Stamp = $"{random.Next(4)}", Removed = removed,
                        HistoryRemoved = removed && random.Next(2) == 0
                    });
                if (random.Next(4) > 0)
                    doc.Doses.Add(new() { Id = id, MedId = id, Day = D(1), State = (DoseState)random.Next(4), Stamp = $"{random.Next(4)}" });
            }
            return doc;
        }
        string Text(BoardDocument d) => System.Text.Json.JsonSerializer.Serialize(new { M = d.Medications.OrderBy(m => m.Id), D = d.Doses.OrderBy(x => x.Id) });
        for (int i = 0; i < 2000; i++)
        {
            var (a, b, c) = (Some(), Some(), Some());
            var ab = BoardMerger.Merge(a, b).Document;
            Assert.Equal(Text(BoardMerger.Merge(ab, c).Document), Text(BoardMerger.Merge(BoardMerger.Merge(c, b).Document, a).Document));
            Assert.Empty(BoardMerger.Merge(ab, b).Changed);
        }
    }

    [Fact]
    public void OnlyChangesAreSentAndNumbersAreNotUsedAgain()
    {
        var med = Add(Med(new MedTime(T(8), null, 1)));
        long sent = _store.Snapshot().Medications[0].Seq!.Value;
        At(23, 8);
        _store.RecordDose(new(med.Id, D(23), T(8)), DoseState.Taken, null);
        var changes = _store.GetChangesSince(sent);
        Assert.Empty(changes.Medications);
        Assert.Single(changes.Doses);

        string folder = Directory.CreateTempSubdirectory().FullName;
        new SyncState { LastPushedSeq = 500 }.Save(Path.Combine(folder, "sync-state.json"));
        using var board = PhoneBoard.Open(folder);
        board.Store.AddCategory("x");
        Assert.True(board.Store.Snapshot().Categories[0].Seq > 500);
    }

    // ---- The file -----------------------------------------------------------

    [Fact]
    public void TheFileKeepsEverythingButAnExportHoldsNoMedication()
    {
        var med = Add(Med(new MedTime(T(8), T(9), 0.5m)) with { Shape = MedShape.Capsule, Color = 3, Start = D(1), RepeatCount = 6 }, stock: 28);
        At(23, 8);
        _store.RecordDose(new(med.Id, D(23), T(8)), DoseState.Taken, null);
        string json = _store.ToJson();
        BoardDocument Read(string text, List<string> rejected) =>
            BoardSerializer.Deserialize(text, new HybridClock("a1b2c3d4"), _ => ResourceKind.Path, rejected);
        var again = new BoardStore(Read(json, new()), StoreRole.Client, _clock);
        Assert.Equal(Shown(_store), Shown(again));

        Assert.DoesNotContain("medications", BoardSerializer.Serialize(_store.Snapshot(), forExport: true));
        Assert.DoesNotContain("doses", BoardSerializer.Serialize(_store.Snapshot(), forExport: true));

        var rejected = new List<string>();
        Assert.Empty(Read(json.Replace("\"Capsule\"", "\"Spoon\""), rejected).Medications);
        Assert.Single(rejected);
        Assert.Empty(Read("""{"version":6,"deviceId":"a1b2c3d4","cards":[],"dailyTasks":[],"categories":[]}""", rejected).Medications);
    }

    [Fact]
    public void HistoryIsForgottenAfterAYearAndTheStockStaysRight()
    {
        var med = Add(Med(new MedTime(T(8), null, 1)), stock: 1000);
        At(23, 8);
        _store.RecordDose(new(med.Id, D(23), T(8)), DoseState.Taken, null);
        _clock.Now = _clock.Now.AddDays(200);
        _store.SettleMissed();
        _store.RecordDose(new(med.Id, DateOnly.FromDateTime(_clock.Now.Date), T(8)), DoseState.Taken, null);
        Assert.Equal(201, History.Count);
        _clock.Now = _clock.Now.AddDays(180);
        _store.SettleMissed();
        Assert.Equal(998m, MedSchedule.Stock(Get(med.Id), History));
        Assert.Equal(365, History.Count);
        Assert.Empty(_store.SettleMissed());
    }

    [Fact]
    public void AYearOfHistoryIsQuickToCopy()
    {
        var med = Add(Med(Enumerable.Range(6, 6).Select(h => new MedTime(T(h), null, 1)).ToArray()));
        _clock.Now = _clock.Now.AddDays(364);
        _store.SettleMissed();
        Assert.True(History.Count > 2000);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) _store.Snapshot();
        Assert.True(watch.ElapsedMilliseconds < 1000, $"{watch.ElapsedMilliseconds} ms");
        Assert.True(_store.ToJson().Length < 1_500_000);
    }

    // ---- Words --------------------------------------------------------------

    [Theory]
    [InlineData("2", 2.0)]
    [InlineData("0,5", 0.5)]
    [InlineData(".125", 0.125)]
    [InlineData(" 2.25 ", 2.25)]
    [InlineData("1,000", null)]
    [InlineData("1.5.2", null)]
    [InlineData("-1", null)]
    [InlineData("99999", null)]
    [InlineData("", null)]
    public void AmountsAreReadWithCare(string text, double? expected)
    {
        bool ok = MedText.TryNumber(text, Limits.MedAmount, out decimal number);
        Assert.Equal(expected is not null, ok);
        if (ok) Assert.Equal((decimal)expected!.Value, number);
    }

    [Fact]
    public void DosesAndSchedulesReadWell()
    {
        Assert.Equal("2 tablets (10 mg each)", MedText.Dose(2, "tablet", "10 mg"));
        Assert.Equal("0.5 tablet (10 mg)", MedText.Dose(0.5m, "tablet", "10 mg"));
        Assert.Equal("5 ml", MedText.Dose(5, "ml", ""));
        Assert.Equal("1 patch", MedText.Dose(1, "patch", ""));
        var med = Med(new MedTime(T(8), null, 1), new MedTime(T(20), null, 1));
        Assert.Equal("8:00 AM and 8:00 PM, every day", MedText.Schedule(med));
        Assert.Equal("8:00 AM and 8:00 PM, Mon, Fri", MedText.Schedule(med with { Days = [DayOfWeek.Friday, DayOfWeek.Monday] }));
    }
}
