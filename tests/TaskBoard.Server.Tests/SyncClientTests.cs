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
        public Pairing Pairing = null!;
        public BoardStore Pc = new(BoardStore.CreateEmpty(), StoreRole.Hub);
        public BoardStore Phone;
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
            Pairing = new Pairing(Path.Combine(_folder, "devices.json"));
            _app = SyncServer.Create(Pc, Pairing, "id", 0, () => null,
                new SyncLog(Path.Combine(_folder, "pc-log.json")), web => web.UseTestServer());
            await _app.StartAsync();
            Client = new(Phone, new HttpSyncTransport(_app.GetTestClient()), Token,
                Path.Combine(_folder, "sync-state.json"), Log, () => true);
            if (await Token.GetAsync() is null)
                Assert.Equal(200, await Client.PairAsync(Pairing.NewCode(), "phone"));
        }

        /// <summary>Closes the phone app and opens it again from its files.</summary>
        public async Task RestartPhone()
        {
            string board = Path.Combine(_folder, "phone-board.json");
            File.WriteAllText(board, Phone.ToJson());
            Phone = new(BoardFiles.Load(board, out _)!, StoreRole.Client, PhoneTime);
            await Start();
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
    public async Task AutorunRequestsReachThePcOnceAndItsRunsComeBack()
    {
        await using var r = await Shared();
        var card = First(r.Pc).Id;
        var step = r.Pc.AddStep(card, "a", "prompt")!.Value;
        r.Pc.SetAutorunPhone(true);
        await r.Sync();
        Assert.True(r.Phone.AutorunPhone);
        Assert.True(r.Phone.Ask(card, step, RunAction.Start));
        await r.Sync();
        var ask = Assert.Single(r.Pc.Asks());
        Assert.Equal((RunAction.Start, step), (ask.Action, ask.StepId));
        Assert.Single(r.Phone.Asks()); // until the PC has dealt with it
        await r.RestartPhone();
        r.Pc.SaveRun(new RunRecord { StepId = step, CardId = card, State = RunState.Running, Folder = "C:\\a", Device = ask.Device, Since = DateTimeOffset.UtcNow }, ask, started: true);
        await r.Sync();
        await r.Sync();
        Assert.Empty(r.Phone.Asks());
        Assert.Empty(r.Pc.Asks());
        Assert.Equal(RunState.Running, r.Phone.FindRun(step)!.State);
        r.Pc.SetAutorunPhone(false);
        await r.Sync();
        Assert.False(r.Phone.AutorunPhone);
        r.Phone.ForgetRuns();
        Assert.Empty(r.Phone.Runs());
    }

    [Fact]
    public async Task StepsChangedOnBothSidesAreAllKept()
    {
        await using var r = await Shared();
        var card = First(r.Pc).Id;
        var a = r.Pc.AddStep(card, "a", "prompt")!.Value;
        var b = r.Pc.AddStep(card, "b")!.Value;
        await r.Sync();
        r.Pc.SetStepDone(card, a, true);
        r.Phone.SetStepDone(card, b, true);
        r.Pc.AddStep(card, "pc");
        r.Phone.AddStep(card, "phone");
        await r.Sync();
        foreach (var s in new[] { r.Pc, r.Phone })
        {
            Assert.Equal("2/4 steps", Steps.Progress(First(s)));
            Assert.Equal("prompt", Steps.Live(First(s))[0].Prompt);
        }
        Assert.Equal(Steps.Live(First(r.Pc)).Select(s => s.Text), Steps.Live(First(r.Phone)).Select(s => s.Text));
        r.Phone.DeleteStep(card, a);
        await r.Sync();
        Assert.Equal("1/3 steps", Steps.Progress(First(r.Pc)));
    }

    [Fact]
    public async Task APromptQueuedOnThePhoneIsRunOnThePc()
    {
        await using var r = await Shared();
        var card = First(r.Pc).Id;
        var step = r.Pc.AddStep(card, "a", "prompt")!.Value;
        await r.Sync();
        r.Phone.SetStepQueued(card, step, true);
        await r.Sync();
        Assert.Equal("prompt", Assert.Single(PromptQueue.All(r.Pc.Snapshot())).Prompt);
        r.Pc.SetFolder(card, "C:\\Code");
        r.Pc.MarkStepRun(card, step, DateTimeOffset.UtcNow);
        await r.Sync();
        Assert.Empty(PromptQueue.All(r.Phone.Snapshot()));
        Assert.NotNull(First(r.Phone).Steps[0].LastRun);
        Assert.Equal("C:\\Code", First(r.Phone).Folder);
    }

    [Fact]
    public async Task PhrasesSyncBothWaysAndStartersAreNotDoubled()
    {
        await using var r = await Shared();
        Assert.Equal(3, Phrases.Own(r.Phone.Snapshot()).Count);
        r.Phone.AddPhrase("phone", "from the phone", true);
        r.Pc.RemovePhrase(Phrases.Own(r.Pc.Snapshot())[0].Id);
        await r.Sync();
        await r.RestartPhone(); // the removed starter must not come back
        await r.Sync();
        foreach (var s in new[] { r.Pc, r.Phone })
        {
            var live = Phrases.Own(s.Snapshot());
            Assert.Equal(3, live.Count);
            Assert.Equal("from the phone", live[^1].Text);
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

    [Fact]
    public async Task DailyTasksAndEachPartOfTheScheduleSyncBothWays()
    {
        await using var r = await Shared();
        var fromPc = r.Pc.AddDaily(new CardRecord { Title = "pc daily" });
        r.Phone.AddDaily(new CardRecord { Title = "phone daily" });
        r.Pc.SetSchedule([DayOfWeek.Monday, DayOfWeek.Friday], null);
        r.Phone.SetSchedule(null, "07:30");
        await r.Sync();
        foreach (var s in new[] { r.Pc, r.Phone })
        {
            var board = s.Snapshot();
            Assert.Equal(new[] { "pc daily", "phone daily" }, SortRules.Daily(board.DailyTasks).Select(t => t.Title));
            Assert.Equal(new[] { DayOfWeek.Monday, DayOfWeek.Friday }, board.DailyDays.Value);
            Assert.Equal("07:30", board.DailyTime.Value);
        }

        r.Phone.Delete(fromPc, daily: true);
        await r.Sync();
        Assert.Equal("phone daily", Assert.Single(SortRules.Daily(r.Pc.Snapshot().DailyTasks)).Title);
    }

    [Fact]
    public async Task ACategoryRemovedOnOneSideGoesOnTheOther()
    {
        await using var r = await Shared();
        r.Pc.AddCategory("Work");
        r.Phone.AddCategory("Home");
        await r.Sync();
        r.Phone.RemoveCategory("Work");
        r.Pc.RemoveCategory("Home");
        await r.Sync();
        Assert.Empty(KnownCategories.Stored(r.Pc.Snapshot()));
        Assert.Empty(KnownCategories.Stored(r.Phone.Snapshot()));
    }

    [Fact]
    public async Task OfflineEditsSurviveARestartAndThenSync()
    {
        await using var r = await Shared();
        Edit(r.Phone, c => c.Title = "edited offline");
        r.Phone.AddCard(new CardRecord { Title = "added offline" });
        Edit(r.Pc, c => c.Description = "meanwhile on the PC");
        await r.RestartPhone();
        await r.Sync();
        Assert.Equal("edited offline", First(r.Pc).Title);
        Assert.Equal("meanwhile on the PC", First(r.Phone).Description);
        Assert.Contains(r.Pc.Snapshot().Cards, c => c.Title == "added offline");
    }

    [Fact]
    public async Task ARevokedPhoneKeepsItsEditsAndSyncsThemAfterPairingAgain()
    {
        await using var r = await Shared();
        r.Pairing.Revoke(r.Pairing.Devices[0].TokenHash);
        Edit(r.Phone, c => c.Title = "while revoked");
        r.Pc.AddCard(new CardRecord { Title = "not for the phone yet" });
        Assert.Equal(SyncStatus.Unauthorized, await r.Client.SyncAsync());
        Assert.Equal("card", First(r.Pc).Title);
        Assert.Single(r.Phone.Snapshot().Cards);

        Assert.Equal(200, await r.Client.PairAsync(r.Pairing.NewCode(), "phone"));
        await r.Sync();
        Assert.Equal("while revoked", First(r.Pc).Title);
        Assert.Equal(2, r.Phone.Snapshot().Cards.Count);
    }
}
