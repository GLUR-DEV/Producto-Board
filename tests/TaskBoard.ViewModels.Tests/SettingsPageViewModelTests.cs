using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class SettingsPageViewModelTests
{
    [Fact]
    public void Shows_version_and_unpaired_state()
    {
        var vm = new SettingsPageViewModel("1.1.1", null);
        Assert.Equal("Task Board 1.1.1", vm.VersionText);
        Assert.Equal("Not paired with a PC.", vm.PairingText);
        Assert.False(vm.HasWarning);
    }

    [Fact]
    public void Warning_raises_HasWarning()
    {
        var vm = new SettingsPageViewModel("1.1.1", null);
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        vm.Warning = "A damaged board file was set aside.";
        Assert.True(vm.HasWarning);
        Assert.Contains(nameof(SettingsPageViewModel.HasWarning), changes);
    }

    [Fact]
    public void SetPaired_updates_text()
    {
        var vm = new SettingsPageViewModel("1.1.1", null);
        vm.SetPaired(true);
        Assert.Equal("Paired with a PC.", vm.PairingText);
    }
}
