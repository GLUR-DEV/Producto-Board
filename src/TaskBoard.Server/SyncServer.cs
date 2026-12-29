using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TaskBoard.Core;

namespace TaskBoard.Server;

public sealed record PairRequest(string? Code, string? DeviceName, string? DeviceId);

public static class SyncServer
{
    private const int Protocol = SyncClient.Protocol, MaxBody = 5 * 1024 * 1024;

    /// <param name="tailnetName">Read on each request, so a changed name applies at once.</param>
    /// <param name="activity">Records overwritten values and rejected records.</param>
    public static WebApplication Create(BoardStore store, Pairing pairing, string serverId, int port,
        Func<string?> tailnetName, SyncLog activity,
        Action<IWebHostBuilder>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, port));
        configure?.Invoke(builder.WebHost);
        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            string host = context.Request.Host.Host;
            if (host is "localhost" or "127.0.0.1" or "[::1]"
                || host.Equals(tailnetName(), StringComparison.OrdinalIgnoreCase))
                await next(context);
            else context.Response.StatusCode = 400;
        });

        app.MapGet("/api/v1/ping", () => Results.Json(new { name = Environment.MachineName, protocol = Protocol }));

        app.MapPost("/api/v1/pair", (PairRequest request) =>
        {
            var (status, token) = pairing.Pair(request.Code ?? "", request.DeviceName ?? "Phone");
            return status == 200 ? Results.Json(new { token, serverId }) : Results.StatusCode(status);
        });

        app.MapPost("/api/v1/sync", async (HttpContext context) =>
        {
            var device = Authorise(context, pairing);
            if (device is null) return Results.StatusCode(401);

            var body = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
            {
                if (body.Length + read > MaxBody) return Results.StatusCode(413);
                body.Write(buffer, 0, read);
            }

            BoardDocument incoming;
            long since;
            var rejected = new List<string>();
            try
            {
                var request = JsonNode.Parse(body.ToArray())!.AsObject();
                if (request["protocol"]?.GetValue<int>() != Protocol) return Results.StatusCode(426);
                since = request["sinceCursor"]?.GetValue<long>() ?? 0;
                var changes = request["changes"]!.DeepClone().AsObject();
                changes["version"] = BoardDocument.CurrentVersion;
                incoming = BoardSerializer.Deserialize(changes.ToJsonString(),
                    new HybridClock("00000000"), _ => ResourceKind.Path, rejected);
                if (incoming.Categories is null || incoming.DailyDays is null || incoming.DailyTime is null)
                    return Results.StatusCode(400);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException
                or InvalidDataException or FormatException or NullReferenceException)
            {
                return Results.StatusCode(400);
            }

            var log = store.MergeFrom(incoming);
            pairing.Synced(device.TokenHash); // before the log, which tells the app that a phone has synced
            activity.Add(device.Name, log, rejected);
            return Results.Text(Reply(store, since), "application/json");
        });

        app.MapGet("/api/v1/events", async (HttpContext context) =>
        {
            if (Authorise(context, pairing) is not { } device) { context.Response.StatusCode = 401; return; }
            var signal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
                { FullMode = BoundedChannelFullMode.DropWrite });
            void OnChanged(bool remote, long version) => signal.Writer.TryWrite(true);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(
                context.RequestAborted, app.Lifetime.ApplicationStopping);
            store.Changed += OnChanged;
            try
            {
                context.Response.ContentType = "text/event-stream";
                signal.Writer.TryWrite(true); // send the current cursor on connect
                var waiting = signal.Reader.ReadAsync(stop.Token).AsTask();
                while (!stop.IsCancellationRequested)
                {
                    string message = ": keep-alive\n\n";
                    if (await Task.WhenAny(waiting, Task.Delay(25_000, stop.Token)) == waiting)
                    {
                        await waiting;
                        message = $"event: changed\ndata: {Cursor(store.Snapshot())}\n\n";
                        waiting = signal.Reader.ReadAsync(stop.Token).AsTask();
                    }
                    if (!pairing.IsPaired(device.TokenHash)) break; // revoked while connected
                    await context.Response.WriteAsync(message, stop.Token);
                    await context.Response.Body.FlushAsync(stop.Token);
                }
            }
            catch (OperationCanceledException) { }
            finally { store.Changed -= OnChanged; }
        });

        return app;
    }

    private static Device? Authorise(HttpContext context, Pairing pairing)
    {
        string header = context.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.Ordinal) ? pairing.Find(header[7..]) : null;
    }

    private static long Cursor(BoardDocument d) => d.Cards.Concat(d.DailyTasks).Select(c => c.Seq)
        .Concat(d.Categories.Select(c => c.Seq)).Concat(d.Phrases.Select(p => p.Seq))
        .Concat(d.Medications.Select(m => m.Seq)).Concat(d.Doses.Select(x => x.Seq))
        .Concat(d.Runs.Select(r => r.Seq)).Append(d.AutorunPhone.Seq).Append(d.DailyDays.Seq).Append(d.DailyTime.Seq)
        .Max() ?? 0;

    private static string Reply(BoardStore store, long since)
    {
        var d = store.Snapshot();
        long cursor = Cursor(d);
        if (since > cursor) since = 0; // the PC restored a backup

        // Records loaded without a number count as 1, so a first sync (cursor 0) includes them
        bool Old(long? seq) => (seq ?? 1) <= since;
        d.Cards.RemoveAll(c => Old(c.Seq));
        d.DailyTasks.RemoveAll(c => Old(c.Seq));
        d.Categories.RemoveAll(c => Old(c.Seq));
        d.Phrases.RemoveAll(p => Old(p.Seq));
        d.Medications = d.Medications.Where(m => !Old(m.Seq)).Select(m => m with { Seq = null }).ToList();
        d.Doses = d.Doses.Where(x => !Old(x.Seq)).Select(x => x with { Seq = null }).ToList();
        d.Runs = d.Runs.Where(r => !Old(r.Seq)).Select(r => r with { Seq = null }).ToList();
        d.Asks.Clear(); // they are for the PC only
        if (Old(d.AutorunPhone.Seq)) d.AutorunPhone = new();
        if (Old(d.DailyDays.Seq)) d.DailyDays = new();
        if (Old(d.DailyTime.Seq)) d.DailyTime = new();

        foreach (var c in d.Cards.Concat(d.DailyTasks)) c.Seq = null;
        foreach (var c in d.Categories) c.Seq = null;
        foreach (var p in d.Phrases) p.Seq = null;
        d.DailyDays.Seq = d.DailyTime.Seq = d.AutorunPhone.Seq = null;

        var reply = JsonNode.Parse(BoardSerializer.Serialize(d))!.AsObject();
        reply.Remove("version");
        reply.Remove("deviceId");
        reply["cursor"] = cursor;
        reply["serverTime"] = DateTimeOffset.UtcNow;
        return reply.ToJsonString();
    }
}
