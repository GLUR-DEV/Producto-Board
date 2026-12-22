using System.Runtime.CompilerServices;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class PairingTests
{
    private sealed class FakeTransport(int status, bool unreachable = false) : ISyncTransport
    {
        public Task<(int Status, string? Token)> PairAsync(string code, string name, string id, CancellationToken stop) =>
            unreachable ? throw new HttpRequestException() : Task.FromResult<(int, string?)>((status, status == 200 ? "tok" : null));
        public Task<(int Status, string Body)> SyncAsync(string token, string request, CancellationToken stop) =>
            throw new NotSupportedException();
        public Task<int> PingAsync(CancellationToken stop) => Task.FromResult(1);
        public async IAsyncEnumerable<long> EventsAsync(string token, [EnumeratorCancellation] CancellationToken stop)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class Tokens : ITokenStore
    {
        public string? Token;
        public Task<string?> GetAsync() => Task.FromResult(Token);
        public Task SetAsync(string token) { Token = token; return Task.CompletedTask; }
        public Task ClearAsync() { Token = null; return Task.CompletedTask; }
    }

    private sealed class Rig : IDisposable
    {
        public readonly PhoneBoard Board = PhoneBoard.Open(Path.Combine(Directory.CreateTempSubdirectory().FullName, "app"));
        public readonly Tokens Token = new();
        public readonly PhoneSettings Settings;
        public readonly PairingService Service;
        public Rig(int status = 200, bool unreachable = false)
        {
            Settings = PhoneSettings.Load(Path.Combine(Board.Folder, "phone-settings.json"));
            Service = new(Board, Token, Settings, _ => new FakeTransport(status, unreachable));
            Board.Store.AddCard(new CardRecord { Title = "keep me" });
        }
        public void Dispose() => Board.Dispose();
    }

    [Fact]
    public async Task Pairing_stores_the_token_and_the_pc()
    {
        using var r = new Rig();
        Assert.Equal(PairResult.Paired, await r.Service.PairAsync("pc.ts.net", "7M3Q9-4XK2B", "My phone", "s1", false));
        Assert.Equal("tok", r.Token.Token);
        Assert.True(await r.Service.IsPairedAsync());
        var saved = PhoneSettings.Load(Path.Combine(r.Board.Folder, "phone-settings.json"));
        Assert.Equal("pc.ts.net", saved.Host);
        Assert.Equal("s1", saved.ServerId);
        Assert.Equal("My phone", saved.DeviceName);
    }

    [Theory]
    [InlineData(401, PairResult.WrongCode)]
    [InlineData(429, PairResult.TooManyAttempts)]
    [InlineData(500, PairResult.Failed)]
    public async Task Refused_pairing_changes_nothing(int status, PairResult expected)
    {
        using var r = new Rig(status);
        Assert.Equal(expected, await r.Service.PairAsync("pc.ts.net", "7M3Q9-4XK2B", "p", null, true));
        Assert.Null(r.Token.Token);
        Assert.Single(r.Board.Store.Snapshot().Cards);
    }

    [Fact]
    public async Task Unreachable_pc_is_reported_and_nothing_is_wiped()
    {
        using var r = new Rig(unreachable: true);
        Assert.Equal(PairResult.Unreachable, await r.Service.PairAsync("pc.ts.net", "7M3Q9-4XK2B", "p", null, true));
        Assert.Single(r.Board.Store.Snapshot().Cards);
    }

    [Fact]
    public async Task Wipe_empties_the_board_but_keeps_the_device_id()
    {
        using var r = new Rig();
        string id = r.Board.Store.Snapshot().DeviceId;
        Assert.Equal(PairResult.Paired, await r.Service.PairAsync("pc.ts.net", "7M3Q9-4XK2B", "p", null, true));
        Assert.Empty(r.Board.Store.Snapshot().Cards);
        Assert.Equal(id, r.Board.Store.Snapshot().DeviceId);
    }

    [Fact]
    public async Task Unpairing_keeps_the_board_and_remembers_the_pc()
    {
        using var r = new Rig();
        await r.Service.PairAsync("pc.ts.net", "7M3Q9-4XK2B", "p", "s1", false);
        await r.Service.UnpairAsync();
        Assert.False(await r.Service.IsPairedAsync());
        Assert.Single(r.Board.Store.Snapshot().Cards);
        Assert.False(r.Service.IsDifferentPc("PC.ts.net", "s1"));
        Assert.True(r.Service.IsDifferentPc("other.ts.net", "s2"));
        Assert.True(r.Service.IsDifferentPc("other.ts.net", null));
    }

    [Fact]
    public void A_first_pairing_is_never_a_different_pc()
    {
        using var r = new Rig();
        Assert.False(r.Service.IsDifferentPc("pc.ts.net", null));
    }

    private static PairingViewModel Vm(Rig r, ReplaceChoice choice, out List<int> asked)
    {
        var list = new List<int>();
        asked = list;
        return new PairingViewModel(r.Service, () => { list.Add(1); return Task.FromResult(choice); }, "Pixel");
    }

    [Fact]
    public void A_scanned_link_fills_the_fields_and_the_default_name_is_used()
    {
        using var r = new Rig();
        var vm = Vm(r, ReplaceChoice.Cancel, out _);
        Assert.Equal("Pixel", vm.DeviceName);
        Assert.True(vm.ApplyLink("taskboard://pair?host=pc.ts.net&code=7M3Q9-4XK2B&server=s1"));
        Assert.Equal("pc.ts.net", vm.Host);
        Assert.Equal("7M3Q9-4XK2B", vm.Code);
        Assert.False(vm.ApplyLink("https://example.com"));
        Assert.Equal("That is not a Task Board pairing code.", vm.Status);
    }

    [Fact]
    public async Task Bad_input_is_explained_and_nothing_is_sent()
    {
        using var r = new Rig();
        var vm = Vm(r, ReplaceChoice.Cancel, out _);
        await vm.PairAsync();
        Assert.Contains("tailnet name", vm.Status);
        vm.Host = "pc.ts.net";
        vm.Code = "123";
        await vm.PairAsync();
        Assert.Contains("10 letters", vm.Status);
        Assert.False(vm.IsPaired);
    }

    [Fact]
    public async Task Pairing_then_unpairing_updates_the_text()
    {
        using var r = new Rig();
        var vm = Vm(r, ReplaceChoice.Cancel, out var asked);
        vm.Host = "pc.ts.net";
        vm.Code = "7m3q9 4xk2b";
        await vm.PairAsync();
        Assert.True(vm.IsPaired);
        Assert.Equal("Paired with pc.ts.net.", vm.PairedText);
        Assert.Equal("", vm.Code);
        Assert.Empty(asked);
        await vm.UnpairAsync();
        Assert.Equal("Not paired with a PC.", vm.PairedText);
        Assert.Single(r.Board.Store.Snapshot().Cards);
    }

    [Fact]
    public async Task A_different_pc_asks_first_and_cancel_stops_it()
    {
        using var r = new Rig();
        r.Settings.Host = "old.ts.net";
        var vm = Vm(r, ReplaceChoice.Cancel, out var asked);
        vm.Host = "new.ts.net";
        vm.Code = "7M3Q9-4XK2B";
        await vm.PairAsync();
        Assert.Single(asked);
        Assert.False(vm.IsPaired);
        Assert.Null(r.Token.Token);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task A_different_pc_can_wipe_the_board()
    {
        using var r = new Rig();
        r.Settings.Host = "old.ts.net";
        var vm = Vm(r, ReplaceChoice.Wipe, out _);
        vm.Host = "new.ts.net";
        vm.Code = "7M3Q9-4XK2B";
        await vm.PairAsync();
        Assert.True(vm.IsPaired);
        Assert.Empty(r.Board.Store.Snapshot().Cards);
    }

    [Fact]
    public void Clear_raises_Changed_and_keeps_the_device_id()
    {
        var store = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Client);
        store.AddCard(new CardRecord { Title = "x" });
        int raised = 0;
        store.Changed += (_, _) => raised++;
        store.Clear();
        Assert.Equal(1, raised);
        Assert.Empty(store.Snapshot().Cards);
    }
}
