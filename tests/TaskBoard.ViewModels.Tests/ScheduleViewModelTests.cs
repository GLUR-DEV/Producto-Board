using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class ScheduleViewModelTests
{
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Client);

    private ScheduleViewModel Vm() => new(_store, a => a());

    private static DayOfWeek[] Ticked(ScheduleViewModel vm) => vm.Days.Where(d => d.IsOn).Select(d => d.Day).ToArray();

    private static void Toggle(ScheduleViewModel vm, DayOfWeek day) =>
        vm.ToggleDayCommand.Execute(vm.Days.Single(d => d.Day == day));

    [Fact]
    public void Shows_the_stored_schedule_or_the_defaults()
    {
        using (var vm = Vm())
        {
            Assert.Equal(DailyFrequency.Daily, vm.Frequency);
            Assert.Equal(DailySchedule.DefaultTime, vm.Time);
            Assert.False(vm.HasChanges);
        }
        _store.SetSchedule(DailySchedule.WeekdaysOnly(), "07:30");
        using var second = Vm();
        Assert.Equal(DailyFrequency.Weekdays, second.Frequency);
        Assert.Equal(new TimeSpan(7, 30, 0), second.Time);
    }

    [Fact]
    public void Presets_fill_in_the_days_and_custom_keeps_them()
    {
        using var vm = Vm();
        vm.Frequency = DailyFrequency.Weekdays;
        Assert.Equal(DailySchedule.WeekdaysOnly(), Ticked(vm));
        vm.Frequency = DailyFrequency.Custom;
        Assert.Equal(5, Ticked(vm).Length);
        vm.Frequency = DailyFrequency.Weekly;
        Assert.Equal(new[] { DayOfWeek.Monday }, Ticked(vm));
        vm.Frequency = DailyFrequency.Daily;
        Assert.Equal(7, Ticked(vm).Length);
    }

    [Fact]
    public void Weekly_moves_its_one_day_and_keeps_it()
    {
        using var vm = Vm();
        vm.Frequency = DailyFrequency.Weekly;
        Toggle(vm, DayOfWeek.Thursday);
        Toggle(vm, DayOfWeek.Thursday);
        Assert.Equal(new[] { DayOfWeek.Thursday }, Ticked(vm));
        Assert.Equal(DailyFrequency.Weekly, vm.Frequency);
    }

    [Fact]
    public void Tapping_a_day_makes_it_custom()
    {
        using var vm = Vm();
        Toggle(vm, DayOfWeek.Sunday);
        Assert.Equal(DailyFrequency.Custom, vm.Frequency);
        Assert.Equal(6, Ticked(vm).Length);
        Assert.Equal("Not saved yet.", vm.Message);
        Assert.Equal("Sunday, off", vm.Days[6].AccessibleText);
    }

    [Fact]
    public void Nothing_is_stored_until_save()
    {
        using var vm = Vm();
        vm.Frequency = DailyFrequency.Weekdays;
        vm.Time = new TimeSpan(18, 0, 0);
        Assert.Null(_store.Snapshot().DailyDays.Value);
        vm.SaveCommand.Execute(null);
        var board = _store.Snapshot();
        Assert.Equal("18:00", board.DailyTime.Value);
        Assert.Equal(5, board.DailyDays.Value!.Count);
        Assert.False(vm.HasChanges);
        Assert.StartsWith("Saved.", vm.Message);
    }

    [Fact]
    public void At_least_one_day_is_needed()
    {
        using var vm = Vm();
        foreach (var day in DailySchedule.Week) Toggle(vm, day);
        vm.SaveCommand.Execute(null);
        Assert.True(vm.HasError);
        Assert.Null(_store.Snapshot().DailyDays.Value);
        Toggle(vm, DayOfWeek.Monday);
        Assert.False(vm.HasError);
    }

    [Fact]
    public void Changing_only_the_time_never_stamps_the_days()
    {
        using var vm = Vm();
        var before = _store.Snapshot().DailyDays.Stamp;
        vm.Time = new TimeSpan(6, 0, 0);
        vm.SaveCommand.Execute(null);
        Assert.Equal("06:00", _store.Snapshot().DailyTime.Value);
        Assert.Equal(before, _store.Snapshot().DailyDays.Stamp);
    }

    [Fact]
    public void Follows_other_devices_unless_being_edited_and_then_keeps_their_other_part()
    {
        using var vm = Vm();
        _store.SetSchedule(null, "08:00");
        Assert.Equal(new TimeSpan(8, 0, 0), vm.Time);

        vm.Time = new TimeSpan(9, 0, 0);
        _store.SetSchedule([DayOfWeek.Friday], null); // meanwhile on the PC
        Assert.Equal(new TimeSpan(9, 0, 0), vm.Time);
        vm.SaveCommand.Execute(null);
        Assert.Equal(new[] { DayOfWeek.Friday }, _store.Snapshot().DailyDays.Value);
        Assert.Equal("09:00", _store.Snapshot().DailyTime.Value);
        Assert.Equal(DailyFrequency.Weekly, vm.Frequency);
        Assert.Equal(new[] { DayOfWeek.Friday }, Ticked(vm));
    }

    [Fact]
    public void Undoing_an_edit_by_hand_catches_up_with_other_devices()
    {
        using var vm = Vm();
        Toggle(vm, DayOfWeek.Sunday);
        _store.SetSchedule(null, "10:00");
        Toggle(vm, DayOfWeek.Sunday);
        Assert.Equal(new TimeSpan(10, 0, 0), vm.Time);
        Assert.Equal("", vm.Message);
    }
}
