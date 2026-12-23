using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class MedsViewModelTests
{
    private static MedsViewModel Screen(MedRig r) => new(r.Store, r.Settings, r.Reminders, r, a => a(), r);

    [Fact]
    public void Today_shows_every_dose_and_the_button_counts_the_open_ones()
    {
        using var r = new MedRig();
        r.Add(new MedRecord { Name = "A", Strength = "10 mg", Instructions = "With food" }, ("08:00", "09:00"), ("20:00", null));
        r.Add("B", ("08:00", null));
        using var vm = Screen(r);
        Assert.Equal(("Meds", "0 of 3 done", "Today, Wed 23 Dec"), (vm.ButtonText, vm.Summary, vm.Today));
        Assert.All(vm.Doses, d => Assert.True(d.IsUpcoming));
        r.Until(8, 5);
        vm.Refresh();
        Assert.Equal("Meds 2", vm.ButtonText);
        var a = vm.Doses[0];
        Assert.Equal(("8:00 AM", "1 tablet (10 mg)", "until 9:00 AM", "With food", true), (a.Time, a.Detail, a.State, a.Note, a.IsOpen));
        Assert.True(vm.Answer(a, DoseState.Taken));
        Assert.False(vm.Answer(a, DoseState.Skipped));
        Assert.Equal(("Meds 1", "1 of 3 done", "Taken 8:05 AM"), (vm.ButtonText, vm.Summary, vm.Doses[0].State));
        r.Until(10);
        vm.Refresh();
        Assert.Equal("Missed", vm.Doses[1].State);
        Assert.Equal("Meds", vm.ButtonText);
        Assert.Contains("due at 8:00 PM", MedsViewModel.AskFirst(vm.Doses[2]));
        Assert.Null(MedsViewModel.AskFirst(vm.Doses[1]));
        Assert.NotEqual("", r.Missed);
        vm.Seen();
        Assert.Equal("", r.Missed);
    }

    [Fact]
    public void A_dose_from_last_night_stays_while_it_is_open_and_after_it_was_taken()
    {
        using var r = new MedRig();
        r.Add("A", ("23:00", "01:00"));
        using var vm = Screen(r);
        r.Until(0, 10, days: 1);
        vm.Refresh();
        Assert.Equal(2, vm.Doses.Count);
        vm.Answer(vm.Doses[0], DoseState.Taken);
        Assert.Equal(["Taken 12:10 AM", "until 1:00 AM"], vm.Doses.Select(d => d.State));
    }

    [Fact]
    public void As_needed_asks_over_the_limit_but_never_refuses()
    {
        using var r = new MedRig();
        var id = Guid.NewGuid();
        r.Store.SaveMedication(new() { Id = id, Name = "C", AsNeeded = true, HoursApart = 4 }, true);
        using var vm = Screen(r);
        Assert.Equal("Not taken yet", Assert.Single(vm.AsNeeded).Note);
        Assert.Null(vm.AskFirst(id));
        Assert.True(vm.TakeAsNeeded(id));
        Assert.Equal("Last 7:00 AM, next from 11:00 AM", vm.AsNeeded[0].Note);
        Assert.Contains("next one is from 11:00 AM", vm.AskFirst(id));
        Assert.True(vm.TakeAsNeeded(id));
        Assert.Equal(2, vm.Doses.Count);
        Assert.Equal("", vm.Summary);

        r.Store.SaveMedication(r.Store.Medication().Meds[0] with { HoursApart = null }, false);
        Assert.Contains("You recorded one at 7:00 AM", vm.AskFirst(id)); // a double tap
        r.Now = r.Now.AddMinutes(6);
        Assert.Null(vm.AskFirst(id));
    }

    [Fact]
    public void The_list_puts_past_medication_last()
    {
        using var r = new MedRig();
        var z = r.Add("Z", ("08:00", null));
        var a = r.Add(new MedRecord { Name = "A", StockBase = 3 }, ("08:00", null));
        var b = r.Add("B", ("08:00", null));
        using var vm = Screen(r);
        vm.End(a);
        vm.Pause(b);
        Assert.Equal(["B", "Z", "A"], vm.Meds.Select(m => m.Name));
        Assert.Equal(["", "", "Past medication"], vm.Meds.Select(m => m.Heading));
        Assert.Equal(("Paused", "Next 8:00 AM"), (vm.Meds[0].Note, vm.Meds[1].Note));
        vm.Resume(a);
        Assert.Equal(("3 tablets left, enough until Fri 25 Dec", true), (vm.Meds[0].Stock, vm.Meds[0].IsLow));
        Assert.False(vm.Refill(a, "1,000"));
        Assert.True(vm.Refill(a, "28"));
        Assert.False(vm.Meds[0].IsLow);
        vm.Remove(z, history: true);
        Assert.Equal(2, vm.Meds.Count);
    }

    [Fact]
    public async Task The_phone_that_adds_the_first_one_reminds_and_another_asks()
    {
        using var first = new MedRig(on: false);
        using var vm = Screen(first);
        first.Problem = MedProblem.Notifications;
        first.Add("A", ("08:00", null));
        await vm.AddedAsync();
        Assert.True(vm.RemindersOn);
        Assert.False(vm.NeedsChoice);
        Assert.Equal(1, first.Asked);
        Assert.True(vm.HasWarning);
        first.Problem = MedProblem.None;
        vm.Refresh();
        Assert.False(vm.HasWarning);

        using var second = new MedRig(on: false);
        using var other = Screen(second);
        Assert.False(other.NeedsChoice);
        second.Store.MergeFrom(first.Store.Snapshot());
        Assert.True(other.NeedsChoice);
        await other.SetRemindersAsync(false);
        Assert.False(other.NeedsChoice);
        Assert.True(other.ShowsOffNote);
        other.RemindersOn = true;
        Assert.True(second.Reminders.IsOn);
    }

    [Fact]
    public void The_refill_time_is_kept()
    {
        using var r = new MedRig();
        using var vm = Screen(r);
        Assert.Equal(new TimeSpan(10, 0, 0), vm.RefillTime);
        vm.RefillTime = new TimeSpan(18, 30, 0);
        Assert.Equal("18:30", PhoneSettings.Load(Path.Combine(r.Folder, "phone-settings.json")).RefillTime);
    }

    // ---- History and corrections --------------------------------------------

    [Fact]
    public void History_counts_the_last_30_days_and_can_be_corrected()
    {
        using var r = new MedRig();
        r.Add("A", ("08:00", null));
        r.Add("B", ("09:00", null));
        r.Until(8);
        r.Reminders.Answer(r.Keys, DoseState.Taken);
        r.Until(12, days: 1);
        using var vm = new MedHistoryViewModel(r.Store, a => a(), r);
        Assert.Equal("Taken 1 of 4 in the last 30 days.", vm.Summary);
        Assert.Equal(["Today, Thu 24 Dec", "", "Yesterday, Wed 23 Dec", ""], vm.Rows.Select(h => h.Heading));
        Assert.Equal([MedHistoryViewModel.All, "A", "B"], vm.Filters);
        vm.FilterIndex = 1;
        Assert.Equal("Taken 1 of 2 in the last 30 days.", vm.Summary);

        var editor = vm.CreateEditor(vm.Rows[0])!;
        Assert.Equal("Due Thu 24 Dec at 8:00 AM", editor.Subtitle);
        Assert.True(editor.CanChooseState);
        editor.State = DoseState.Taken;
        editor.At = new TimeSpan(13, 0, 0);
        Assert.Equal(SaveResult.Invalid, editor.Save()); // still to come
        editor.At = new TimeSpan(9, 30, 0);
        Assert.Equal(SaveResult.Saved, editor.Save());
        Assert.Equal("Taken 9:30 AM", vm.Rows[0].State);
        Assert.Equal("A", vm.Filters[vm.FilterIndex]);

        vm.CreateEditor(vm.Rows[0])!.Remove();
        Assert.Single(vm.Rows);
    }

    [Fact]
    public void A_phone_that_does_not_remind_still_shows_missed_doses()
    {
        using var r = new MedRig(on: false);
        r.Add("A", ("08:00", null));
        r.Now = r.Now.AddHours(5);
        using var vm = new MedHistoryViewModel(r.Store, a => a(), r);
        Assert.Null(Assert.Single(vm.Rows).EntryId);
        var editor = vm.CreateEditor(vm.Rows[0])!;
        Assert.False(editor.CanRemove);
        editor.At = new TimeSpan(8, 15, 0);
        Assert.Equal(SaveResult.Saved, editor.Save());
        Assert.Equal("Taken 8:15 AM", Assert.Single(vm.Rows).State);
    }

    [Fact]
    public void An_earlier_as_needed_dose_can_be_added()
    {
        using var r = new MedRig();
        var id = Guid.NewGuid();
        r.Store.SaveMedication(new() { Id = id, Name = "C", AsNeeded = true }, true);
        using var vm = Screen(r);
        var editor = vm.CreateDoseEditor(id)!;
        Assert.False(editor.CanChooseState);
        editor.Date = new DateTime(2026, 12, 22);
        editor.At = new TimeSpan(22, 0, 0);
        Assert.Equal(SaveResult.Saved, editor.Save());
        using var history = new MedHistoryViewModel(r.Store, a => a(), r);
        Assert.Equal(("Yesterday, Tue 22 Dec", "As needed", "Taken 10:00 PM"), (history.Rows[0].Heading, history.Rows[0].Time, history.Rows[0].State));
        Assert.Equal("Taken 1 as needed in the last 30 days.", history.Summary);
    }

    // ---- The editor ---------------------------------------------------------

    private static MedEditorViewModel Filled(MedRig r)
    {
        var e = new MedEditorViewModel(r.Store, null, r) { Name = "A" };
        (e.Times[0].At, e.Times[0].Amount) = (new TimeSpan(8, 0, 0), "2");
        return e;
    }

    [Fact]
    public void A_new_medication_suggests_no_time_and_no_amount()
    {
        using var r = new MedRig();
        var e = new MedEditorViewModel(r.Store, null, r);
        Assert.Null(e.Times[0].At);
        Assert.Equal("", e.Times[0].Amount);
        Assert.False(e.HasChanges);
        Assert.Equal(SaveResult.Invalid, e.Save());
        e.Name = "A";
        Assert.True(e.HasChanges);
        Assert.Equal(SaveResult.Invalid, e.Save());
        Assert.Equal("Choose the time for every dose.", e.Error);
    }

    [Fact]
    public void Saves_everything_and_opens_it_the_same()
    {
        using var r = new MedRig();
        var e = Filled(r);
        e.AddTimeCommand.Execute(null);
        Assert.Equal("2", e.Times[1].Amount);
        (e.Times[1].At, e.Times[1].HasUntil, e.Times[1].Until, e.Times[1].Amount) = (new(20, 0, 0), true, new(22, 0, 0), "0,5");
        (e.UnitChoice, e.OwnUnit, e.Strength, e.Color, e.Shape) = (MedEditorViewModel.OwnUnitChoice, "patch", "5 mg", 4, MedShape.Other);
        (e.HasEnd, e.End, e.RepeatMinutes, e.RepeatCount) = (true, new DateTime(2027, 1, 2), 5, 6);
        (e.CountsStock, e.Stock, e.WarnDays) = (true, "28", "10");
        e.ToggleDayCommand.Execute(e.Days[6]);
        Assert.Equal(("Orange, other", "Until Sat 2 Jan", "Every 5 minutes, 6 times", "28 left", "How many you have now (patch)"),
            (e.LookSummary, e.PeriodSummary, e.RepeatSummary, e.StockSummary, e.StockCaption));
        Assert.Equal(SaveResult.Saved, e.Save());

        var med = Assert.Single(r.Store.Medication().Meds);
        Assert.Equal((0.5m, new TimeOnly(22, 0), 6, 28m), (med.Times[1].Amount, med.Times[1].Until, med.Days.Count, med.StockBase));
        var again = new MedEditorViewModel(r.Store, med, r);
        Assert.False(again.HasChanges);
        Assert.Equal((e.UnitChoice, e.OwnUnit, "0.5", "28", false),
            (again.UnitChoice, again.OwnUnit, again.Times[1].Amount, again.Stock, again.Days[6].IsOn));

        // A dose taken while the editor is open must not be undone by the old count in it
        r.Until(8);
        r.Reminders.Answer(r.Keys, DoseState.Taken);
        again.Name = "B";
        Assert.Equal(SaveResult.Saved, again.Save());
        Assert.Equal(26m, MedSchedule.Stock(r.Store.Medication().Meds[0], r.Store.Medication().History));
        r.Store.RemoveMedication(med.Id, true);
        Assert.Equal(SaveResult.DeletedElsewhere, again.Save());
        Assert.Null(again.Newer());
    }

    [Fact]
    public void A_change_made_elsewhere_is_not_replaced_without_asking()
    {
        using var r = new MedRig();
        var id = r.Add(new MedRecord { Name = "A", StockBase = 10 }, ("08:00", null));
        MedRecord Med() => r.Store.Medication().Meds.Single();
        MedEditorViewModel Open() => new(r.Store, Med(), r);

        var mine = Open();
        mine.Name = "Mine";
        r.Store.SaveMedication(Med() with { Strength = "20 mg" }, false);
        r.Store.SetMedState(id, MedState.Paused);
        Assert.Equal(SaveResult.ChangedElsewhere, mine.Save());
        Assert.Equal(("A", "20 mg"), (Med().Name, Med().Strength));
        var newer = mine.Newer()!;
        Assert.Equal(("A", "20 mg", false), (newer.Name, newer.Strength, newer.HasChanges));

        // Pausing is not in the form, so saving over the rest leaves it alone
        Assert.Equal(SaveResult.Saved, mine.Save(replace: true));
        Assert.Equal(("Mine", "", MedState.Paused), (Med().Name, Med().Strength, Med().State));

        // A mistake in the form comes first, and a refill is no conflict because it is kept
        mine = Open();
        r.Store.Refill(id, 5);
        mine.Name = "";
        Assert.Equal(SaveResult.Invalid, mine.Save());
        mine.Name = "Again";
        Assert.Equal(SaveResult.Saved, mine.Save());
        Assert.Equal(15m, Med().StockBase);
    }

    // ---- On the PC ----------------------------------------------------------

    [Fact]
    public void The_PC_does_not_call_a_dose_missed_before_the_phone_has_synced()
    {
        using var r = new MedRig(on: false);
        var pc = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub, r);
        var med = new MedRecord { Name = "A", Days = DailySchedule.AllDays(), Times = [new(new(8, 0), null, 1), new(new(20, 0), null, 1)] };
        pc.SaveMedication(med, true);
        var news = new PhoneNews(true, null);
        using var vm = new MedsViewModel(pc, () => news, a => a(), r);
        using var history = new MedHistoryViewModel(pc, a => a(), r, () => news);
        Assert.Contains("not synced yet", vm.PhoneNote);
        Assert.False(vm.NeedsChoice || vm.ShowsOffNote || vm.HasWarning);

        void Expect(string state, bool missed, string summary)
        {
            vm.Refresh();
            history.Refresh();
            Assert.Equal((state, missed, "0 of 2 done"), (vm.Doses[0].State, vm.Doses[0].IsMissed, vm.Summary));
            Assert.Equal((state, missed), (history.Rows[0].State, history.Rows[0].IsMissed));
            Assert.Equal(summary, history.Summary);
        }
        r.Now = r.Now.AddHours(4); // 11:00, an hour after it closed
        Expect("No answer yet", false, "Nothing in the last 30 days.");
        news = new(true, r.Now.AddHours(-2)); // while it could still be taken
        Expect("No answer yet", false, "Nothing in the last 30 days.");

        // Editing writes missed doses down, which does not make them certain
        pc.SaveMedication(pc.Medication().Meds[0] with { Name = "B" }, false);
        Assert.Single(pc.Medication().History);
        Expect("No answer yet", false, "Nothing in the last 30 days.");

        news = new(true, r.Now);
        Expect("Missed", true, "Taken 0 of 1 in the last 30 days.");
        Assert.EndsWith("Last synced today at 11:00 AM.", vm.PhoneNote);
        news = new(false, null);
        Expect("Missed", true, "Taken 0 of 1 in the last 30 days.");
        Assert.Contains("nothing will remind you", vm.PhoneNote);

        // What the person says is certain, also before the next sync
        news = new(true, null);
        var editor = vm.CreateDoseEditor(vm.Doses[0])!;
        editor.State = DoseState.Missed;
        Assert.Equal(SaveResult.Saved, editor.Save());
        Expect("Missed", true, "Taken 0 of 1 in the last 30 days.");
    }

    [Fact]
    public void An_answer_from_the_phone_replaces_what_the_PC_wrote_down()
    {
        using var r = new MedRig();
        var id = r.Add("A", ("08:00", null));
        var pc = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub, r);
        pc.MergeFrom(r.Store.Snapshot());
        r.Until(8, 5);
        r.Reminders.Answer(r.Keys, DoseState.Taken);
        r.Now = r.Now.AddHours(3);
        pc.SaveMedication(pc.Medication().Meds[0] with { Name = "B" }, false);
        r.Store.MergeFrom(pc.Snapshot());
        pc.MergeFrom(r.Store.Snapshot());
        Assert.Equal(DoseState.Taken, Assert.Single(pc.Medication().History).State);
        Assert.Equal(DoseState.Taken, Assert.Single(r.Store.Medication().History).State);
        Assert.Equal("B", r.Store.Medication().Meds.Single(m => m.Id == id).Name);
    }

    [Fact]
    public void A_dose_answered_on_the_PC_stops_the_reminder_on_the_phone()
    {
        using var r = new MedRig();
        r.Add("A", ("08:00", null));
        r.Until(8);
        Assert.Single(r.Due);
        var pc = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub, r);
        pc.MergeFrom(r.Store.Snapshot());
        using var vm = new MedsViewModel(pc, () => new(true, r.Now), a => a(), r);
        Assert.True(vm.Answer(vm.Doses[0], DoseState.Taken));
        r.Store.MergeFrom(pc.Snapshot());
        Assert.Empty(r.Due);
    }

    [Fact]
    public void Refuses_what_cannot_be()
    {
        using var r = new MedRig();
        void Refused(string error, Action<MedEditorViewModel> change)
        {
            var e = Filled(r);
            change(e);
            Assert.Equal(SaveResult.Invalid, e.Save());
            Assert.Contains(error, e.Error);
        }
        void Second(MedEditorViewModel e, int hour)
        {
            e.AddTimeCommand.Execute(null);
            e.Times[1].At = new TimeSpan(hour, 0, 0);
        }
        Refused("name", e => e.Name = " ");
        Refused("unit", e => e.UnitChoice = MedEditorViewModel.OwnUnitChoice);
        Refused("amount for 8:00 AM", e => e.Times[0].Amount = "0");
        Refused("twice", e => Second(e, 8));
        Refused("until when", e => e.Times[0].HasUntil = true);
        Refused("longer", e => (e.Times[0].HasUntil, e.Times[0].Until) = (true, new TimeSpan(8, 0, 0)));
        Refused("next one is due before", e => { Second(e, 12); (e.Times[0].HasUntil, e.Times[0].Until) = (true, new TimeSpan(13, 0, 0)); });
        Refused("one day", e => { foreach (var d in e.Days) d.IsOn = false; });
        Refused("end date", e => (e.HasStart, e.HasEnd, e.Start, e.End) = (true, true, new DateTime(2027, 1, 2), new DateTime(2027, 1, 1)));
        Refused("how many", e => e.CountsStock = true);
        Refused("1 to 90", e => (e.CountsStock, e.Stock, e.WarnDays) = (true, "5", "0"));
        Refused("amount per dose", e => e.AsNeeded = true);
        Refused("hours apart", e => (e.AsNeeded, e.Amount, e.HoursApart) = (true, "1", "x"));
        Refused("most per day", e => (e.AsNeeded, e.Amount, e.MaxPerDay) = (true, "1", "1.5"));
        Assert.Empty(r.Store.Medication().Meds);
    }
}
