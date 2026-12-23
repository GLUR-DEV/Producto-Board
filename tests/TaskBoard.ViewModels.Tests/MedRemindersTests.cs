using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

/// <summary>A phone with medication, a clock that the test moves, and a notifier that writes down what it is told.</summary>
internal sealed class MedRig : TimeProvider, IMedNotifier, IMedSystem, IDisposable
{
    public readonly BoardStore Store;
    public readonly PhoneSettings Settings;
    public readonly string Folder = Directory.CreateTempSubdirectory().FullName;
    public MedReminders Reminders;
    public DateTimeOffset Now = new(2026, 12, 23, 7, 0, 0, TimeSpan.Zero);
    public TimeZoneInfo Zone = TimeZoneInfo.Utc;

    /// <summary>What is showing, by id.</summary>
    public readonly Dictionary<int, MedNotice> Due = [];
    public readonly List<string> Sounds = [], Told = [];
    public string Missed = "";
    public DateTimeOffset? NextReminder, NextUpkeep;

    public MedRig(bool on = true)
    {
        Store = new(BoardStore.CreateEmpty(), StoreRole.Client, this);
        Settings = PhoneSettings.Load(Path.Combine(Folder, "phone-settings.json"));
        if (on) Settings.MedReminders = true;
        Reminders = Start();
    }

    private MedReminders Start() => new(Store, Settings, this, Path.Combine(Folder, "med-reminders.json"), this);

    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => Zone;

    void IMedNotifier.ShowDue(MedNotice notice, bool alert)
    {
        if (alert) Sounds.Add($"{Now:HH:mm} {notice.Title}");
        if (alert || Due.ContainsKey(notice.Id)) Due[notice.Id] = notice; // a quiet update never brings one back
    }
    void IMedNotifier.KeepDue(IReadOnlySet<int> ids) { foreach (int id in Due.Keys.Except(ids).ToList()) Due.Remove(id); }
    void IMedNotifier.ShowMissed(string title, IReadOnlyList<string> lines) => Missed = lines.Count == 0 ? "" : title;
    void IMedNotifier.ShowLow(Guid med, string title, string text) => Told.Add($"{title}: {text}");
    void IMedNotifier.ClearLow(Guid med) => Told.Add("clear");
    void IMedNotifier.ShowZoneChanged(string title, string text) => Told.Add(title);
    void IMedNotifier.SetAlarms(DateTimeOffset? reminder, DateTimeOffset? upkeep) => (NextReminder, NextUpkeep) = (reminder, upkeep);

    public MedProblem Problem { get; set; }
    public int Asked;
    public Task AskAsync() { Asked++; return Task.CompletedTask; }
    public void Fix(MedProblem problem) { }

    public Guid Add(string name, params (string At, string? Until)[] times) => Add(new MedRecord { Name = name }, times);

    public Guid Add(MedRecord med, params (string At, string? Until)[] times)
    {
        med = med with
        {
            Days = DailySchedule.AllDays(),
            Times = times.Select(t => new MedTime(TimeOnly.Parse(t.At), t.Until is null ? null : TimeOnly.Parse(t.Until), 1)).ToList()
        };
        Assert.True(Store.SaveMedication(med, true, med.StockBase));
        return med.Id;
    }

    /// <summary>Lets time pass, waking the app exactly when it asked to be woken.</summary>
    public void Until(int hour, int minute = 0, int days = 0)
    {
        var end = new DateTimeOffset(Now.Date, Now.Offset).AddDays(days).AddHours(hour).AddMinutes(minute);
        while (new[] { NextReminder, NextUpkeep }.Min() is { } next && next <= end)
        {
            Assert.True(next > Now, "An alarm in the past would never end.");
            Now = next;
            Reminders.Run();
        }
        Now = end;
    }

    /// <summary>The phone restarts: nothing shows and no alarm is set.</summary>
    public void Restart()
    {
        Reminders.Dispose();
        Due.Clear();
        (Missed, NextReminder, NextUpkeep) = ("", null, null);
        Reminders = Start();
        Reminders.Run(restarted: true);
    }

    public IReadOnlyList<DoseKey> Keys => Due.Values.Single().Keys;
    public string[] Times => Sounds.Select(s => s[..5]).ToArray();

    public void Dispose()
    {
        Reminders.Dispose();
        Directory.Delete(Folder, true);
    }
}

public class MedRemindersTests
{
    [Fact]
    public void Repeats_then_a_last_call_then_missed()
    {
        using var r = new MedRig();
        r.Add("A", ("08:00", "10:00"));
        Assert.Equal(new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero), r.NextReminder);
        r.Until(9, 59);
        Assert.Equal(["08:00", "08:10", "08:20", "08:30", "09:45"], r.Times);
        Assert.Equal("09:45 Last call: A, 1 tablet", r.Sounds[^1]);
        Assert.Equal("Due 8:00 AM, can be taken until 10:00 AM", r.Due.Values.Single().Text);
        r.Until(10);
        Assert.Empty(r.Due);
        Assert.Equal("Missed: A, 1 tablet, 8:00 AM", r.Missed);
        Assert.Equal(5, r.Sounds.Count);
        Assert.Equal(new(2026, 12, 24, 8, 0, 0, TimeSpan.Zero), r.NextReminder);
    }

    [Theory]
    [InlineData("08:00", "08:20", 10, 6, new[] { "08:00", "08:10" })] // too short for a last call
    [InlineData("08:00", "08:30", 5, 6, new[] { "08:00", "08:05", "08:10", "08:15" })]
    [InlineData("08:00", "09:00", 30, 0, new[] { "08:00", "08:45" })]
    [InlineData("08:00", null, 30, 6, new[] { "08:00", "08:30", "09:00", "09:30", "09:45" })]
    [InlineData("23:30", "00:30", 15, 1, new[] { "23:30", "23:45", "00:15" })]
    public void Sounds_at_the_chosen_moments(string at, string? until, int minutes, int count, string[] expected)
    {
        using var r = new MedRig();
        r.Add(new MedRecord { Name = "A", RepeatMinutes = minutes, RepeatCount = count }, (at, until));
        r.Until(5, days: 1);
        Assert.Equal(expected, r.Times);
        Assert.NotEqual("", r.Missed);
    }

    [Fact]
    public void An_answer_ends_the_reminder_and_a_second_press_changes_nothing()
    {
        using var r = new MedRig();
        var med = r.Add("A", ("08:00", "10:00"));
        r.Until(8, 5);
        var keys = r.Keys;
        r.Reminders.Answer(keys, DoseState.Taken);
        Assert.Empty(r.Due);
        r.Reminders.Answer(keys, DoseState.Skipped);
        var entry = Assert.Single(r.Store.Medication().History);
        Assert.Equal((DoseState.Taken, r.Now), (entry.State, entry.At));
        r.Until(12);
        Assert.Single(r.Sounds);
        Assert.Equal("", r.Missed);

        // Taken back at once: it waits again, without sounding at that moment
        r.Until(8, 5, days: 1);
        r.Reminders.Answer(r.Keys, DoseState.Skipped);
        r.Store.RemoveDose(new DoseKey(med, new(2026, 12, 24), new(8, 0)).RecordId);
        Assert.Equal(2, r.Sounds.Count);
        r.Until(8, 10);
        Assert.Equal(3, r.Sounds.Count);
    }

    [Fact]
    public void Later_waits_fifteen_minutes_but_never_past_closing()
    {
        using var r = new MedRig();
        r.Add("A", ("08:00", "10:00"));
        r.Until(8, 5);
        var keys = r.Keys;
        r.Reminders.Later(keys);
        Assert.Empty(r.Due);
        r.Until(8, 29);
        Assert.Equal(["08:00", "08:20"], r.Times);
        r.Until(9, 45); // the last call
        r.Until(9, 46);
        Assert.True(r.Due.Values.Single().CanLater);
        r.Reminders.Later(keys);
        r.Until(9, 55);
        Assert.Equal("09:55", r.Times[^1]);
        Assert.False(r.Due.Values.Single().CanLater);
        int before = r.Sounds.Count;
        r.Reminders.Later(keys); // an old button
        Assert.Single(r.Due);
        r.Until(10);
        Assert.Equal(before, r.Sounds.Count);
        Assert.NotEqual("", r.Missed);
    }

    [Fact]
    public void The_later_button_goes_five_minutes_before_closing()
    {
        using var r = new MedRig();
        r.Add("A", ("08:00", "10:00"));
        r.Until(9, 54);
        Assert.True(r.Due.Values.Single().CanLater);
        r.Until(9, 55);
        Assert.False(r.Due.Values.Single().CanLater);
        Assert.Equal(5, r.Sounds.Count); // quietly
    }

    [Fact]
    public void Doses_at_the_same_time_share_one_reminder()
    {
        using var r = new MedRig();
        var a = r.Add(new MedRecord { Name = "A", Instructions = "With food" }, ("08:00", "09:00"));
        r.Add("B", ("08:00", null));
        r.Add("C", ("08:05", null));
        r.Until(8);
        var notice = r.Due.Values.Single();
        Assert.Equal("2 medications due", notice.Title);
        Assert.Equal(["A, 1 tablet, until 9:00 AM", "B, 1 tablet, until 10:00 AM"], notice.Lines);
        r.Until(8, 5);
        Assert.Equal(2, r.Due.Count);

        r.Store.RecordDose(notice.Keys[1], DoseState.Taken, null); // one of them in the app
        var left = r.Due[notice.Id];
        Assert.Equal("A, 1 tablet", left.Title);
        Assert.EndsWith("\nWith food", left.Text);
        Assert.Equal(2, r.Sounds.Count);
        r.Reminders.Answer(notice.Keys, DoseState.Taken); // "Take all" on the older picture of it
        Assert.Single(r.Due);
        Assert.Equal(2, r.Store.Medication().History.Count(d => d.State == DoseState.Taken));
        Assert.Contains(r.Store.Medication().History, d => d.MedId == a);
    }

    [Fact]
    public void A_restart_reminds_at_once_of_what_is_open_and_lists_what_was_missed()
    {
        using var r = new MedRig();
        r.Add("A", ("08:00", "10:00"));
        r.Add("B", ("08:30", "09:00"));
        r.Now = new(2026, 12, 23, 9, 12, 0, TimeSpan.Zero); // it was off
        r.Restart();
        Assert.Equal(["09:12"], r.Times);
        Assert.Equal("Missed: B, 1 tablet, 8:30 AM", r.Missed);
        r.Until(9, 46);
        Assert.Equal(["09:12", "09:45"], r.Times);
        r.Restart();
        Assert.Equal("Missed: B, 1 tablet, 8:30 AM", r.Missed); // still not seen

        r.Now = new(2026, 12, 26, 7, 0, 0, TimeSpan.Zero);
        r.Restart();
        Assert.Equal("6 doses missed", r.Missed);
        Assert.Empty(r.Due);
        r.Reminders.MissedSeen();
        Assert.Equal("", r.Missed);
        r.Reminders.Run();
        Assert.Equal("", r.Missed);
    }

    [Fact]
    public void A_missed_dose_leaves_the_notification_once_it_is_recorded()
    {
        using var r = new MedRig();
        var a = r.Add("A", ("08:00", "09:00"));
        r.Add("B", ("08:00", "09:00"));
        r.Until(9);
        Assert.Equal("2 doses missed", r.Missed);
        r.Store.RecordDose(new(a, new(2026, 12, 23), new(8, 0)), DoseState.Taken, r.Now);
        Assert.Equal("Missed: B, 1 tablet, 8:00 AM", r.Missed);
    }

    [Fact]
    public void Early_paused_and_removed_ones_do_not_remind()
    {
        using var r = new MedRig();
        var a = r.Add("A", ("08:00", null));
        var b = r.Add("B", ("09:00", null));
        var c = r.Add("C", ("10:00", null));
        r.Store.RecordDose(new(a, new(2026, 12, 23), new(8, 0)), DoseState.Taken, null);
        Assert.Equal(9, r.NextReminder!.Value.Hour);
        r.Store.SetMedState(b, MedState.Paused);
        Assert.Equal(10, r.NextReminder!.Value.Hour);
        r.Until(10);
        Assert.Single(r.Due);
        r.Store.RemoveMedication(c, history: false);
        Assert.Empty(r.Due);
        Assert.Equal(["10:00"], r.Times);
        Assert.Equal(24, r.NextReminder!.Value.Day);
    }

    [Fact]
    public void Off_means_silent_and_switching_on_is_no_flood()
    {
        using var r = new MedRig(on: false);
        r.Add("A", ("08:00", null));
        Assert.Null(r.NextReminder);
        r.Now = r.Now.AddDays(3);
        r.Reminders.Run();
        Assert.Empty(r.Store.Medication().History);
        r.Reminders.SetOn(true);
        Assert.Equal("", r.Missed);
        Assert.Equal(3, r.Store.Medication().History.Count);
        r.Until(8);
        Assert.Single(r.Due);
        r.Reminders.SetOn(false);
        Assert.Empty(r.Due);
        Assert.Null(r.NextReminder);
        Assert.False(PhoneSettings.Load(Path.Combine(r.Folder, "phone-settings.json")).MedReminders);
    }

    [Fact]
    public void Low_stock_is_told_once_at_the_chosen_time()
    {
        using var r = new MedRig();
        var a = r.Add(new MedRecord { Name = "A", StockBase = 8 }, ("08:00", "09:00"));
        r.Until(8, 1);
        r.Reminders.Answer(r.Keys, DoseState.Taken);
        r.Until(9, 59);
        Assert.Empty(r.Told); // 7 left, but not yet the time to tell
        r.Until(10);
        Assert.Equal(["Refill soon: A: 7 tablets left, enough until Wed 30 Dec"], r.Told);
        r.Until(12, days: 1);
        Assert.Single(r.Told);
        r.Store.Refill(a, 28);
        Assert.Equal("clear", r.Told[^1]);
        r.Until(12, days: 1);
        Assert.Equal(2, r.Told.Count);
    }

    [Fact]
    public void Medication_that_is_not_taken_does_not_wake_the_phone()
    {
        using var r = new MedRig();
        var a = r.Add(new MedRecord { Name = "A", StockBase = 100 }, ("08:00", "09:00"));
        r.Reminders.Run();
        Assert.NotNull(r.NextUpkeep);
        foreach (var state in new[] { MedState.Paused, MedState.Ended })
        {
            r.Store.SetMedState(a, state);
            Assert.Null(r.NextReminder);
            Assert.Null(r.NextUpkeep);
        }
    }

    [Fact]
    public void Another_time_zone_moves_the_reminders_and_is_told()
    {
        using var r = new MedRig();
        r.Add("A", ("08:00", null));
        r.Reminders.Run();
        r.Zone = TimeZoneInfo.CreateCustomTimeZone("same time, other name", TimeSpan.Zero, "x", "x");
        r.Reminders.Run();
        Assert.Empty(r.Told);
        r.Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
        r.Reminders.Run();
        Assert.Equal(["Time zone changed"], r.Told);
        Assert.Equal(TimeSpan.FromHours(1), r.NextReminder!.Value.Offset);
        r.Reminders.Run();
        Assert.Single(r.Told);
    }

    [Fact]
    public void A_damaged_state_file_only_starts_again()
    {
        using var r = new MedRig();
        r.Add("A", ("08:00", null));
        r.Until(8, 1);
        File.WriteAllText(Path.Combine(r.Folder, "med-reminders.json"), "{");
        r.Restart();
        Assert.Single(r.Due);
    }
}
