using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.TestHost;
using TaskBoard.Core;
using TaskBoard.Server;
using Xunit;

namespace TaskBoard.Server.Tests;

public class SyncServerTests
{
    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static string TempFile() => Path.Combine(Directory.CreateTempSubdirectory().FullName, "data.json");

    private static async Task Run(Func<HttpClient, BoardStore, Pairing, SyncLog, Task> test)
    {
        var store = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub);
        var pairing = new Pairing(TempFile());
        var log = new SyncLog(TempFile());
        await using var app = SyncServer.Create(store, pairing, "id", 0, () => "pc.tail.ts.net", log,
            web => web.UseTestServer());
        await app.StartAsync();
        await test(app.GetTestClient(), store, pairing, log);
    }

    private static async Task SignIn(HttpClient client, Pairing pairing)
    {
        var reply = await client.PostAsJsonAsync("/api/v1/pair", new { code = pairing.NewCode(), deviceName = "test" });
        var body = await reply.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", body!["token"]);
    }

    private static Task<HttpResponseMessage> Sync(HttpClient client, string changes = "{}", int protocol = SyncClient.Protocol) =>
        client.PostAsync("/api/v1/sync", new StringContent(
            $"{{\"protocol\":{protocol},\"sinceCursor\":0,\"changes\":{changes}}}", Encoding.UTF8, "application/json"));

    [Fact]
    public Task SyncsUntilRevoked() => Run(async (client, store, pairing, log) =>
    {
        store.AddCard(new CardRecord { Title = "from the PC" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(client)).StatusCode);
        await SignIn(client, pairing);
        Assert.Contains("from the PC", await (await Sync(client)).Content.ReadAsStringAsync());
        pairing.Revoke(pairing.Devices[0].TokenHash);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Sync(client)).StatusCode);
    });

    [Fact]
    public Task RemembersWhenAPhoneLastSynced() => Run(async (client, store, pairing, log) =>
    {
        await SignIn(client, pairing);
        Assert.Null(pairing.Devices[0].LastSync);
        Assert.Equal(HttpStatusCode.UpgradeRequired, (await Sync(client, protocol: 2)).StatusCode);
        Assert.Null(pairing.Devices[0].LastSync); // seen, but its changes did not arrive
        DateTimeOffset? whenTold = null;
        log.Synced += _ => whenTold = pairing.Devices[0].LastSync;
        await Sync(client);
        Assert.NotNull(whenTold);
    });

    [Fact]
    public void LastSyncSurvivesARestartAndIsMissingInOlderFiles()
    {
        string path = TempFile();
        File.WriteAllText(path, """[{"Name":"a","TokenHash":"x","Created":"2026-12-01T00:00:00+00:00","LastSeen":"2026-12-01T00:00:00+00:00"}]""");
        var pairing = new Pairing(path);
        Assert.Null(Assert.Single(pairing.Devices).LastSync);
        pairing.Synced("x");
        pairing.Synced("unknown");
        Assert.NotNull(Assert.Single(new Pairing(path).Devices).LastSync);
    }

    [Fact]
    public Task RefusesBadRequests() => Run(async (client, store, pairing, log) =>
    {
        await SignIn(client, pairing);
        Assert.Equal(HttpStatusCode.UpgradeRequired, (await Sync(client, protocol: 2)).StatusCode);
        var huge = await Sync(client, "{\"x\":\"" + new string('a', 6 << 20) + "\"}");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, huge.StatusCode);

        async Task<HttpResponseMessage> Ping(string host)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/ping");
            request.Headers.Host = host;
            request.Headers.Add("Origin", "http://evil.example");
            return await client.SendAsync(request);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Ping("evil.example")).StatusCode);
        var good = await Ping("pc.tail.ts.net");
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        Assert.False(good.Headers.Contains("Access-Control-Allow-Origin"));
    });

    [Fact]
    public Task LogsOverwrittenAndRejectedRecords() => Run(async (client, store, pairing, log) =>
    {
        var id = store.AddCard(new CardRecord { Title = "old" });
        await SignIn(client, pairing);
        var reply = await Sync(client, $$$"""
            {"cards":[{"id":"{{{id}}}","title":"new","stamps":{"title":"ffffffffffff-0000-aaaaaaaa","priority":null}},
                      {"id":"{{{Guid.NewGuid()}}}","priority":"Urgent"}]}
            """);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.Equal("new", store.Snapshot().Cards[0].Title);
        Assert.Contains("old", string.Join(",", log.Recent().Select(e => e.LostValue)));
        Assert.Contains(log.Recent(), e => e.Kind == SyncLogKind.RecordRejected);
    });

    [Fact]
    public Task EventsStreamStopsAfterRevoke() => Run(async (client, store, pairing, log) =>
    {
        await SignIn(client, pairing);
        var response = await client.GetAsync("/api/v1/events", HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        Task<string?> Line() => reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("event: changed", await Line());
        await Line();
        await Line();
        pairing.Revoke(pairing.Devices[0].TokenHash);
        store.AddCard(new CardRecord { Title = "secret" });
        Assert.True(await Line() is null);
    });

    [Fact]
    public void CodesExpireLockAndRateLimit()
    {
        var time = new FakeTime();
        var pairing = new Pairing(TempFile(), time);

        string code = pairing.NewCode();
        time.Now += TimeSpan.FromMinutes(6);
        Assert.Equal(401, pairing.Pair(code, "late").Status);

        code = pairing.NewCode();
        for (int i = 0; i < 5; i++) pairing.Pair("00000-00000", "guess");
        Assert.Equal(401, pairing.Pair(code, "locked").Status);

        for (int i = 0; i < 4; i++) pairing.Pair("x", "guess");
        Assert.Equal(429, pairing.Pair(pairing.NewCode(), "limited").Status);
        time.Now += TimeSpan.FromMinutes(2);
        Assert.Equal(200, pairing.Pair(pairing.NewCode(), "later").Status);
    }
}
