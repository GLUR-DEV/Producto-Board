using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class BackgroundSyncViewModelTests
{
    private sealed class Phone : IBackgroundSync
    {
        public bool GrantNotifications = true;
        public readonly List<string> Calls = [];
        public bool NotificationsAllowed { get; set; }
        public bool BatteryExempt { get; set; }
        public Task AskNotificationsAsync() { Calls.Add("notifications"); NotificationsAllowed = GrantNotifications; return Task.CompletedTask; }
        public void AskBattery() => Calls.Add("battery");
        public Task ApplyAsync() { Calls.Add("apply"); return Task.CompletedTask; }
    }

    private readonly string _path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "phone-settings.json");
    private readonly Phone _phone = new();

    private BackgroundSyncViewModel Vm() => new(PhoneSettings.Load(_path), _phone);

    [Fact]
    public void Both_switches_start_off_and_nothing_is_asked()
    {
        var vm = Vm();
        Assert.False(vm.IsOn);
        Assert.False(vm.IsLive);
        Assert.False(vm.HasNote);
        Assert.Empty(_phone.Calls);
    }

    [Fact]
    public async Task Turning_on_saves_and_asks_for_what_is_missing()
    {
        var vm = Vm();
        vm.IsOn = true;
        await vm.Working;
        Assert.Equal(new[] { "notifications", "apply", "battery" }, _phone.Calls);
        Assert.Contains("battery", vm.Note);
        Assert.True(Vm().IsOn);

        _phone.BatteryExempt = true; // allowed in the system's question
        vm.Refresh();
        Assert.False(vm.HasNote);
    }

    [Fact]
    public async Task Refused_notifications_leave_sync_on_with_a_note()
    {
        (_phone.GrantNotifications, _phone.BatteryExempt) = (false, true);
        var vm = Vm();
        vm.IsOn = true;
        await vm.Working;
        Assert.True(vm.IsOn);
        Assert.StartsWith("Notifications are off", vm.Note);
    }

    [Fact]
    public async Task Live_sync_asks_nothing_and_goes_off_with_background_sync()
    {
        (_phone.NotificationsAllowed, _phone.BatteryExempt) = (true, true);
        var vm = Vm();
        vm.IsOn = true;
        vm.IsLive = true;
        await vm.Working;
        Assert.True(PhoneSettings.Load(_path).LiveSync);
        Assert.Equal(new[] { "apply", "apply" }, _phone.Calls);

        vm.IsOn = false;
        await vm.Working;
        Assert.False(vm.IsLive);
        var saved = PhoneSettings.Load(_path);
        Assert.False(saved.BackgroundSync);
        Assert.False(saved.LiveSync);
    }

    [Fact]
    public void Live_sync_cannot_be_on_alone()
    {
        var vm = Vm();
        vm.IsLive = true;
        Assert.False(vm.IsLive);
        Assert.False(PhoneSettings.Load(_path).LiveSync);
    }
}
