using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class PairingHookTests
{
    private static (PairingViewModel Vm, List<string> Calls, PhoneRig Rig) Setup(ReplaceChoice choice = ReplaceChoice.KeepAndMerge)
    {
        var rig = new PhoneRig(paired: false);
        var calls = new List<string>();
        var service = new PairingService(rig.Board, rig.Tokens, rig.Settings, _ => rig.Pc);
        var vm = new PairingViewModel(service, () => Task.FromResult(choice), "Pixel",
            () => { calls.Add("before"); return Task.CompletedTask; },
            () => { calls.Add("after"); return Task.CompletedTask; });
        return (vm, calls, rig);
    }

    [Fact]
    public async Task Pairing_pauses_sync_first_and_reconnects_after()
    {
        var (vm, calls, rig) = Setup();
        using var _ = rig;
        vm.Host = "pc.ts.net";
        vm.Code = "7M3Q9-4XK2B";
        await vm.PairAsync();
        Assert.Equal(new[] { "before", "after" }, calls);
        Assert.True(vm.IsPaired);
    }

    [Fact]
    public async Task Failed_pairing_still_reconnects()
    {
        var (vm, calls, rig) = Setup();
        using var _ = rig;
        rig.Pc.PairStatus = 401;
        vm.Host = "pc.ts.net";
        vm.Code = "7M3Q9-4XK2B";
        await vm.PairAsync();
        Assert.Equal(new[] { "before", "after" }, calls);
        Assert.False(vm.IsPaired);
    }

    [Fact]
    public async Task Bad_input_or_a_cancelled_choice_never_pauses_sync()
    {
        var (vm, calls, rig) = Setup(ReplaceChoice.Cancel);
        using var _ = rig;
        await vm.PairAsync();
        rig.Settings.Host = "old.ts.net";
        vm.Host = "new.ts.net";
        vm.Code = "7M3Q9-4XK2B";
        await vm.PairAsync();
        Assert.Empty(calls);
    }

    [Fact]
    public async Task Unpairing_pauses_and_reconnects()
    {
        var (vm, calls, rig) = Setup();
        using var _ = rig;
        await vm.UnpairAsync();
        Assert.Equal(new[] { "before", "after" }, calls);
    }
}
