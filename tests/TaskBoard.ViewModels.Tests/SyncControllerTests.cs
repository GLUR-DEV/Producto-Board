using TaskBoard.Core;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class SyncControllerTests
{
    [Fact]
    public async Task Unpaired_phone_does_not_contact_the_pc()
    {
        using var r = new PhoneRig(paired: false);
        Assert.Equal(SyncStatus.Unauthorized, await r.Sync.SyncNowAsync());
        Assert.False(r.Sync.IsPaired);
        Assert.Equal(0, r.Pc.SyncCalls);
        Assert.Equal("Not paired", r.Sync.Chip.Text);
    }

    [Fact]
    public async Task A_good_sync_sets_synced()
    {
        using var r = new PhoneRig();
        Assert.Equal(SyncStatus.Idle, await r.Sync.SyncNowAsync());
        Assert.True(r.Sync.IsPaired);
        Assert.True(r.Sync.HasSynced);
        Assert.Equal("Synced", r.Sync.Chip.Text);
    }

    [Theory]
    [InlineData(503, SyncStatus.ServerStarting)]
    [InlineData(401, SyncStatus.Unauthorized)]
    [InlineData(413, SyncStatus.TooLarge)]
    [InlineData(500, SyncStatus.Offline)]
    public async Task A_refused_sync_shows_the_matching_status(int http, SyncStatus expected)
    {
        using var r = new PhoneRig();
        r.Pc.SyncHttp = http;
        Assert.Equal(expected, await r.Sync.SyncNowAsync());
        Assert.Equal(expected, r.Sync.Status);
        Assert.False(r.Sync.HasSynced);
    }

    [Fact]
    public async Task An_unreachable_pc_is_offline()
    {
        using var r = new PhoneRig();
        r.Pc.Throw = new HttpRequestException();
        Assert.Equal(SyncStatus.Offline, await r.Sync.SyncNowAsync());
        Assert.Equal("Offline", r.Sync.Chip.Text);
    }

    [Fact]
    public async Task Foreground_loop_syncs_on_start_and_stops_cleanly()
    {
        using var r = new PhoneRig();
        await r.Sync.StartAsync();
        Assert.True(await PhoneRig.UntilAsync(() => r.Pc.SyncCalls >= 1 && r.Sync.HasSynced));
        await r.Sync.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Start_and_stop_can_repeat()
    {
        using var r = new PhoneRig();
        for (int i = 0; i < 3; i++)
        {
            int before = r.Pc.SyncCalls;
            await r.Sync.StartAsync();
            // Each start makes its own first sync. Stopping before it begins would prove nothing.
            Assert.True(await PhoneRig.UntilAsync(() => r.Pc.SyncCalls > before));
            await r.Sync.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Reconnect_follows_unpairing()
    {
        using var r = new PhoneRig();
        await r.Sync.SyncNowAsync();
        r.Tokens.Token = null;
        await r.Sync.PauseAsync();
        await r.Sync.ReconnectAsync();
        Assert.False(r.Sync.IsPaired);
        Assert.False(r.Sync.HasSynced);
        Assert.Equal("Not paired", r.Sync.Chip.Text);
    }

    [Fact]
    public async Task Changed_is_raised_when_the_status_changes()
    {
        using var r = new PhoneRig();
        int raised = 0;
        r.Sync.Changed += () => raised++;
        await r.Sync.SyncNowAsync();
        Assert.True(raised >= 2); // Syncing, then Idle
    }

    [Fact]
    public async Task Live_sync_keeps_running_while_the_app_is_hidden()
    {
        using var r = new PhoneRig();
        await r.Sync.StartAsync();
        await r.Sync.SetLiveAsync(true);
        await r.Sync.StopAsync(); // hidden
        Assert.True(await PhoneRig.UntilAsync(() => r.Sync.HasSynced));
        int calls = r.Pc.SyncCalls;
        r.Board.Store.AddCard(new CardRecord { Title = "a" }); // the loop notices edits
        Assert.True(await PhoneRig.UntilAsync(() => r.Pc.SyncCalls > calls));

        await r.Sync.SetLiveAsync(false);
        calls = r.Pc.SyncCalls;
        r.Board.Store.AddCard(new CardRecord { Title = "b" });
        await Task.Delay(2500);
        Assert.Equal(calls, r.Pc.SyncCalls);
    }

    [Fact]
    public async Task Turning_live_sync_off_in_the_open_app_does_not_stop_its_sync()
    {
        using var r = new PhoneRig();
        await r.Sync.StartAsync();
        await r.Sync.SetLiveAsync(true);
        await r.Sync.SetLiveAsync(false);
        Assert.True(await PhoneRig.UntilAsync(() => r.Sync.HasSynced));
        int calls = r.Pc.SyncCalls;
        r.Board.Store.AddCard(new CardRecord { Title = "a" });
        Assert.True(await PhoneRig.UntilAsync(() => r.Pc.SyncCalls > calls));
    }

    [Fact]
    public async Task Opening_the_app_syncs_at_once_even_when_live_sync_is_running()
    {
        using var r = new PhoneRig();
        await r.Sync.SetLiveAsync(true);
        Assert.True(await PhoneRig.UntilAsync(() => r.Sync.HasSynced));
        int calls = r.Pc.SyncCalls;
        await r.Sync.StartAsync();
        Assert.True(await PhoneRig.UntilAsync(() => r.Pc.SyncCalls > calls));
    }

    /// <summary>Android's network code throws Java exceptions, which are none of the .NET network ones.</summary>
    private sealed class ForeignException : Exception;

    [Fact]
    public async Task A_stream_that_breaks_with_a_platform_exception_still_shows_offline()
    {
        using var r = new PhoneRig();
        r.Pc.StreamDrop = new();
        await r.Sync.StartAsync();
        Assert.True(await PhoneRig.UntilAsync(() => r.Sync.HasSynced));
        await Task.Delay(200);
        r.Pc.Throw = new ForeignException();
        r.Pc.StreamDrop.SetResult(new ForeignException());
        Assert.True(await PhoneRig.UntilAsync(() => r.Sync.Status == SyncStatus.Offline));

        r.Pc.StreamDrop = null; // and it recovers by itself
        r.Pc.Throw = null;
        Assert.True(await PhoneRig.UntilAsync(() => r.Sync.Status == SyncStatus.Idle));
    }
}
