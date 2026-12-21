using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using TaskBoard.Core;
using TaskBoard.Server;
using Xunit;

namespace TaskBoard.Server.Tests;

/// <summary>A real client and server, one test per row of the scope's "what happens in practice" table.</summary>
public class SyncClientTests
{
    private sealed class Skewed : TimeProvider
    {
        public TimeSpan Skew;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Skew;
    }

    private sealed class Tokens : ITokenStore
    {
        private string? _token;
        public Task<string?> GetAsync() => Task.FromResult(_token);
        public Task SetAsync(string token) { _token = token; return Task.CompletedTask; }
        public Task ClearAsync() { _token = null; return Task.CompletedTask; }
    }

    private sealed class Rig : IAsyncDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
        public readonly Skewed PhoneTime = new();
        public BoardStore Pc = new(BoardStore.CreateEmpty(), StoreRole.Hub);
        public readonly BoardStore Phone;
        public readonly SyncLog Log;
        public readonly Tokens Token = new();
        public SyncClient Client = null!;
        private WebApplication? _app;

        public Rig()
        {
            Phone = new(BoardStore.CreateEmpty(), StoreRole.Client, PhoneTime);
            Log = new(Path.Combine(_folder, "phone-log.json"));
        }

        /// <summary>(Re)starts the PC with the current Pc store and pairs the phone if it is new.</summary>
        public async Task Start()
        {
            if (_app is not null) await _app.DisposeAsync();
            var pairing = new Pairing(Path.Combine(_folder, "devices.json"));
            _app = SyncServer.Create(Pc, pairing, "id", 0, () => null,
                new SyncLog(Path.Combine(_folder, "pc-log.json")), web => web.UseTestServer());
            await _app.StartAsync();
            Client = new(Phone, new HttpSyncTransport(_app.GetTestClient()), Token,
                Path.Combine(_folder, "sync-state.json"), Log, () => true);
            if (await Token.GetAsync() is null)
                Assert.Equal(200, await Client.PairAsync(pairing.NewCode(), "phone"));
        }

        public async Task Sync() => Assert.Equal(SyncStatus.Idle, await Client.SyncAsync());
        public ValueTask DisposeAsync() => _app!.DisposeAsync();
    }

    private static CardRecord First(BoardStore s) => s.Snapshot().Cards[0];

    private static void Edit(BoardStore store, Action<CardRecord> change)
    {
        var before = First(store);
        var after = First(store);
        change(after);
        Assert.True(store.Update(before, after));
    }

    private static async Task<Rig> Shared()
    {
        var rig = new Rig();
        await rig.Start();
        rig.Pc.AddCard(new CardRecord { Title = "card" });
        await rig.Sync();
        return rig;
    }

    [Fact]
    public async Task DifferentFieldsBothSurvive()
    {
        await using var r = await Shared();
        Edit(r.Pc, c => c.Title = "pc title");
        Edit(r.Phone, c => c.Priority = Priority.High);
        await r.Sync();
        foreach (var s in new[] { r.Pc, r.Phone })
        {
            Assert.Equal("pc title", First(s).Title);
            Assert.Equal(Priority.High, First(s).Priority);
        }
    }

    [Fact]
    public async Task LaterDescriptionWinsAndTheOtherIsLogged()
    {
        await using var r = await Shared();
        Edit(r.Pc, c => c.Description = "pc text");
        await Task.Delay(5);
        Edit(r.Phone, c => c.Description = "phone text");
        await r.Sync();
        Assert.Equal("phone text", First(r.Pc).Description);
        Edit(r.Pc, c => c.Description = "newest");
        await r.Sync();
        Assert.Contains(r.Log.Recent(), e => e.LostValue == "phone text");
    }

    [Fact]
    public async Task StatusTravelsWithCompletedDate()
    {
        await using var r = await Shared();
        var id = First(r.Pc).Id;
        r.Phone.SetStatus(id, CardStatus.Done, new DateOnly(2026, 12, 21));
        await Task.Delay(5);
        r.Pc.SetStatus(id, CardStatus.Doing, new DateOnly(2026, 12, 21));
        await r.Sync();
        Assert.Equal(CardStatus.Doing, First(r.Phone).Status);
        Assert.Null(First(r.Phone).CompletedDate);
    }

    [Fact]
    public async Task DeleteBeatsEdit()
    {
        await using var r = await Shared();
        r.Pc.Delete(First(r.Pc).Id);
        Edit(r.Phone, c => c.Title = "too late");
        await r.Sync();
        Assert.NotNull(First(r.Pc).Deleted);
        Assert.NotNull(First(r.Phone).Deleted);
    }

    [Fact]
    public async Task BothAddCardsAndTheSameCategory()
    {
        await using var r = await Shared();
        r.Pc.AddCard(new CardRecord { Title = "a" });
        r.Phone.AddCard(new CardRecord { Title = "b" });
        r.Pc.AddCategory("Bug");
        r.Phone.AddCategory("Bug");
        await r.Sync();
        Assert.Equal(3, r.Pc.Snapshot().Cards.Count);
        Assert.Equal(3, r.Phone.Snapshot().Cards.Count);
        Assert.Single(r.Pc.Snapshot().Categories);
        Assert.Single(r.Phone.Snapshot().Categories);
    }

    [Fact]
    public async Task DailyRunDeletesTheCopyThePhoneMoved()
    {
        await using var r = new Rig();
        await r.Start();
        var today = new DateOnly(2026, 12, 21);
        r.Pc.AddDaily(new CardRecord { Title = "daily" });
        r.Pc.ReplaceDailyCopies(today);
        await r.Sync();
        var old = First(r.Phone).Id;
        r.Phone.SetStatus(old, CardStatus.Done, today);
        r.Pc.ReplaceDailyCopies(today.AddDays(1));
        await r.Sync();
        var ids = r.Pc.Snapshot().Cards.Select(c => c.Id).ToList();
        Assert.True(ids.Distinct().Count() == ids.Count);
        Assert.Contains(r.Phone.Snapshot().Cards, c => c.Id == old && c.Deleted is not null);
    }

    [Fact]
    public async Task SlowPhoneClockStillSortsAfterReceivedData()
    {
        await using var r = new Rig();
        r.PhoneTime.Skew = TimeSpan.FromHours(-2);
        await r.Start();
        r.Pc.AddCard(new CardRecord { Title = "card" });
        await r.Sync();
        Edit(r.Phone, c => c.Title = "phone");
        await r.Sync();
        Assert.Equal("phone", First(r.Pc).Title);
    }

    [Fact]
    public async Task FastPhoneClockIsCorrectedByTheFirstSync()
    {
        await using var r = new Rig();
        r.PhoneTime.Skew = TimeSpan.FromDays(365);
        await r.Start();
        await r.Sync();
        r.Phone.AddCard(new CardRecord { Title = "phone" });
        long wall = Convert.ToInt64(First(r.Phone).Stamps["title"][..12], 16);
        Assert.True(wall < DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task RestoredPcBackupLosesNothingOnThePhone()
    {
        await using var r = await Shared();
        var backup = r.Pc.Snapshot();
        r.Phone.AddCard(new CardRecord { Title = "phone card" });
        await r.Sync();
        r.Pc = new(backup, StoreRole.Hub);
        await r.Start();
        await r.Sync();
        Assert.Contains(r.Pc.Snapshot().Cards, c => c.Title == "phone card");
    }

    [Fact]
    public async Task ForegroundLoopPicksUpPcChanges()
    {
        await using var r = await Shared();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = r.Client.RunAsync(stop.Token);
        await Task.Delay(500);
        r.Pc.AddCard(new CardRecord { Title = "live" });
        while (r.Phone.Snapshot().Cards.Count < 2 && !stop.IsCancellationRequested) await Task.Delay(100);
        stop.Cancel();
        await run;
        Assert.Equal(2, r.Phone.Snapshot().Cards.Count);
    }

    [Fact]
    public void DuplicateIdsFromOlderBoardsAreRepaired()
    {
        var doc = BoardStore.CreateEmpty();
        var id = Guid.NewGuid();
        doc.Cards.Add(new CardRecord { Id = id, Deleted = "000000000001-0000-aaaaaaaa" });
        doc.Cards.Add(new CardRecord { Id = id, Title = "live" });
        var cards = new BoardStore(doc, StoreRole.Hub).Snapshot().Cards;
        Assert.True(cards.Count == 2 && cards[0].Id != cards[1].Id);
        Assert.Contains(cards, c => c.Id == id && c.Deleted is not null);
    }

    [Fact]
    public void BackoffDoublesToAMinute() => Assert.Equal("2,4,8,16,32,60,60",
        string.Join(",", Enumerable.Range(1, 7).Select(n => SyncClient.Backoff(n).TotalSeconds)));
}
