using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using TaskBoard.Core;

namespace TaskBoard.ViewModels.Tests;

/// <summary>A PC that answers as told.</summary>
internal sealed class ScriptedTransport : ISyncTransport
{
    public int PairStatus = 200;
    public int SyncHttp = 200;
    public Exception? Throw;
    public int SyncCalls;
    public int Protocol = SyncClient.Protocol;
    /// <summary>When set, the events stream breaks with this exception.</summary>
    public TaskCompletionSource<Exception>? StreamDrop;

    public Task<(int Status, string? Token)> PairAsync(string code, string name, string id, CancellationToken stop) =>
        Task.FromResult<(int, string?)>((PairStatus, PairStatus == 200 ? "tok" : null));

    public Task<(int Status, string Body)> SyncAsync(string token, string request, CancellationToken stop)
    {
        Interlocked.Increment(ref SyncCalls);
        if (Throw is not null) throw Throw;
        return Task.FromResult((SyncHttp, SyncHttp == 200 ? OkBody() : ""));
    }

    public Task<int> PingAsync(CancellationToken stop) => Task.FromResult(Protocol);

    public async IAsyncEnumerable<long> EventsAsync(string token, [EnumeratorCancellation] CancellationToken stop)
    {
        if (StreamDrop is { } drop)
        {
            yield return 1;
            throw await drop.Task;
        }
        await Task.Delay(Timeout.Infinite, stop); // quiet until cancelled
        yield break;
    }

    /// <summary>An empty reply shaped like the server's.</summary>
    public static string OkBody()
    {
        var node = JsonNode.Parse(BoardSerializer.Serialize(new BoardDocument { DeviceId = "pc000000" }))!.AsObject();
        node.Remove("version");
        node.Remove("deviceId");
        node["cursor"] = 1;
        node["serverTime"] = DateTimeOffset.UtcNow;
        return node.ToJsonString();
    }
}

internal sealed class MemoryTokens : ITokenStore
{
    public string? Token;
    public Task<string?> GetAsync() => Task.FromResult(Token);
    public Task SetAsync(string token) { Token = token; return Task.CompletedTask; }
    public Task ClearAsync() { Token = null; return Task.CompletedTask; }
}

/// <summary>A phone: a board in a temporary folder, a token store and the controller under test.</summary>
internal sealed class PhoneRig : IDisposable
{
    public readonly PhoneBoard Board = PhoneBoard.Open(Path.Combine(Directory.CreateTempSubdirectory().FullName, "app"));
    public readonly MemoryTokens Tokens = new();
    public readonly PhoneSettings Settings;
    public readonly ScriptedTransport Pc = new();
    public readonly SyncController Sync;

    public PhoneRig(bool paired = true)
    {
        Settings = PhoneSettings.Load(Path.Combine(Board.Folder, "phone-settings.json"));
        if (paired)
        {
            Tokens.Token = "tok";
            Settings.Host = "pc.ts.net";
        }
        Sync = new SyncController(Board, Tokens, Settings, _ => Pc);
    }

    public void Dispose()
    {
        Sync.Dispose();
        Board.Dispose();
    }

    /// <summary>Waits for a condition that a background task makes true.</summary>
    public static async Task<bool> UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++) await Task.Delay(50);
        return condition();
    }
}
