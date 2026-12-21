using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace TaskBoard.Core;

/// <summary>Where the phone app keeps its token, in secure storage.</summary>
public interface ITokenStore
{
    Task<string?> GetAsync();
    Task SetAsync(string token);
    /// <summary>Forgets the token (unpair, or the PC revoked it). The board is left alone.</summary>
    Task ClearAsync();
}

public interface ISyncTransport
{
    Task<(int Status, string? Token)> PairAsync(string code, string deviceName, string deviceId, CancellationToken stop);
    Task<(int Status, string Body)> SyncAsync(string token, string request, CancellationToken stop);
    /// <summary>The PC's protocol version.</summary>
    Task<int> PingAsync(CancellationToken stop);
    /// <summary>Yields each announced cursor until the stream drops.</summary>
    IAsyncEnumerable<long> EventsAsync(string token, CancellationToken stop);
}

/// <summary>The client's BaseAddress is https:// plus the tailnet name, and its Timeout infinite.</summary>
public sealed class HttpSyncTransport(HttpClient client) : ISyncTransport
{
    private static readonly TimeSpan RequestLimit = TimeSpan.FromSeconds(30), SilenceLimit = TimeSpan.FromSeconds(60);

    public async Task<(int, string?)> PairAsync(string code, string deviceName, string deviceId, CancellationToken stop)
    {
        using var limit = Limit(stop, RequestLimit);
        using var reply = await client.PostAsJsonAsync("/api/v1/pair", new { code, deviceName, deviceId }, limit.Token);
        if (!reply.IsSuccessStatusCode) return ((int)reply.StatusCode, null);
        var body = JsonNode.Parse(await reply.Content.ReadAsStringAsync(limit.Token));
        return (200, (string?)body?["token"]);
    }

    public async Task<(int, string)> SyncAsync(string token, string request, CancellationToken stop)
    {
        using var limit = Limit(stop, RequestLimit);
        using var message = Authorised(HttpMethod.Post, "/api/v1/sync", token);
        message.Content = new StringContent(request, Encoding.UTF8, "application/json");
        using var reply = await client.SendAsync(message, limit.Token);
        return ((int)reply.StatusCode, await reply.Content.ReadAsStringAsync(limit.Token));
    }

    public async Task<int> PingAsync(CancellationToken stop)
    {
        using var limit = Limit(stop, RequestLimit);
        var body = JsonNode.Parse(await client.GetStringAsync("/api/v1/ping", limit.Token));
        return (int?)body?["protocol"] ?? 0;
    }

    public async IAsyncEnumerable<long> EventsAsync(string token, [EnumeratorCancellation] CancellationToken stop)
    {
        using var limit = Limit(stop, SilenceLimit);
        using var message = Authorised(HttpMethod.Get, "/api/v1/events", token);
        using var reply = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        reply.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await reply.Content.ReadAsStreamAsync(limit.Token));
        while (await reader.ReadLineAsync(limit.Token) is { } line)
        {
            limit.CancelAfter(SilenceLimit); // keep-alives arrive every 25 s
            if (line.StartsWith("data: ") && long.TryParse(line.AsSpan(6), out long cursor)) yield return cursor;
        }
    }

    private static CancellationTokenSource Limit(CancellationToken stop, TimeSpan time)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(stop);
        source.CancelAfter(time);
        return source;
    }

    private static HttpRequestMessage Authorised(HttpMethod method, string path, string token) =>
        new(method, path) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) } };
}
