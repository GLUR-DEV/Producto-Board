using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace TaskBoard.Core;

public enum SyncStatus { Idle, Syncing, Offline, Unauthorized, UpdateRequired, ServerStarting, TooLarge }

/// <summary>sync-state.json on the phone.</summary>
public sealed class SyncState
{
    public long Cursor { get; set; }
    public long LastPushedSeq { get; set; }
    public long ClockOffsetMs { get; set; }

    public static SyncState Load(string path)
    {
        try { return JsonSerializer.Deserialize<SyncState>(File.ReadAllText(path)) ?? new(); }
        // Starting again from 0 is safe, because merging is idempotent
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string path)
    {
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, true);
    }
}

public sealed class SyncClient
{
    /// <summary>2 added steps, 3 added folders, phrases and running prompts, 4 added medication, 5 places and the version and kind of steps, 6 the Audit kind, 7 autoruns. A phone and PC that differ do not sync, because the older one would drop them.</summary>
    public const int Protocol = 7;
    private readonly BoardStore _store;
    private readonly ISyncTransport _transport;
    private readonly ITokenStore _tokens;
    private readonly string _statePath;
    private readonly SyncLog _log;
    private readonly Func<bool> _saveBoard;
    private readonly SemaphoreSlim _one = new(1);
    private readonly SyncState _state;

    public SyncStatus Status { get; private set; }
    /// <summary>With UpdateRequired: true if the phone is the older side.</summary>
    public bool PhoneIsOlder { get; private set; }
    public event Action<SyncStatus>? StatusChanged;

    /// <param name="saveBoard">Writes the board to disk (Autosave.Flush). The cursor only moves once it has.</param>
    public SyncClient(BoardStore store, ISyncTransport transport, ITokenStore tokens, string statePath,
        SyncLog log, Func<bool> saveBoard)
    {
        (_store, _transport, _tokens, _statePath, _log, _saveBoard) =
            (store, transport, tokens, statePath, log, saveBoard);
        _state = SyncState.Load(statePath);
        store.CorrectClock(DateTimeOffset.UtcNow.AddMilliseconds(_state.ClockOffsetMs));
    }

    /// <summary>2, 4, 8, 16, 32, then 60 seconds.</summary>
    public static TimeSpan Backoff(int failures) =>
        TimeSpan.FromSeconds(Math.Min(60, 1 << Math.Clamp(failures, 1, 6)));

    /// <summary>Returns the HTTP status: 200, 401 for a bad code, or 429.</summary>
    public async Task<int> PairAsync(string code, string deviceName, CancellationToken stop = default)
    {
        var (status, token) = await _transport.PairAsync(code, deviceName, _store.Snapshot().DeviceId, stop);
        if (status != 200 || token is null) return status;
        await _tokens.SetAsync(token);
        (_state.Cursor, _state.LastPushedSeq) = (0, 0); // a new PC has seen nothing
        _state.Save(_statePath);
        Set(SyncStatus.Idle);
        return status;
    }

    /// <summary>One round trip. On failure nothing changes.</summary>
    public async Task<SyncStatus> SyncAsync(CancellationToken stop = default)
    {
        await _one.WaitAsync(stop);
        try
        {
            if (await _tokens.GetAsync() is not { } token) return Set(SyncStatus.Unauthorized);
            Set(SyncStatus.Syncing);
            bool again;
            do
            {
                var changes = _store.GetChangesSince(_state.LastPushedSeq);
                long pushed = changes.Cards.Concat(changes.DailyTasks).Select(c => c.Seq)
                    .Concat(changes.Categories.Select(c => c.Seq)).Concat(changes.Phrases.Select(p => p.Seq))
                    .Concat(changes.Medications.Select(m => m.Seq)).Concat(changes.Doses.Select(d => d.Seq))
                    .Concat(changes.Asks.Select(a => a.Seq))
                    .Append(changes.DailyDays.Seq).Append(changes.DailyTime.Seq)
                    .Append(_state.LastPushedSeq).Max() ?? 0;

                var (status, body) = await _transport.SyncAsync(token, Request(changes, _state.Cursor), stop);
                if (status == 426)
                {
                    PhoneIsOlder = await _transport.PingAsync(stop) > Protocol;
                    return Set(SyncStatus.UpdateRequired);
                }
                if (status != 200)
                    return Set(status switch
                    {
                        401 => SyncStatus.Unauthorized,
                        413 => SyncStatus.TooLarge,
                        503 => SyncStatus.ServerStarting,
                        _ => SyncStatus.Offline
                    });

                var reply = JsonNode.Parse(body)!.AsObject();
                long cursor = (long)reply["cursor"]!;
                var serverTime = reply["serverTime"]!.Deserialize<DateTimeOffset>();
                reply["version"] = BoardDocument.CurrentVersion;
                var rejected = new List<string>();
                var incoming = BoardSerializer.Deserialize(reply.ToJsonString(),
                    new HybridClock("00000000"), _ => ResourceKind.Path, rejected);

                _store.CorrectClock(serverTime);
                _log.Add("PC", _store.MergeFrom(incoming), rejected);
                if (!_saveBoard()) return Set(SyncStatus.Offline);

                // A cursor that went backwards means the PC restored a backup: send everything again
                again = cursor < _state.Cursor;
                _state.Cursor = cursor;
                _state.LastPushedSeq = again ? 0 : pushed;
                _state.ClockOffsetMs = (long)(serverTime - DateTimeOffset.UtcNow).TotalMilliseconds;
                _state.Save(_statePath);
            } while (again);
            return Set(SyncStatus.Idle);
        }
        // Any failure, because Android's network code also throws Java exceptions that share no .NET type
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            return Set(SyncStatus.Offline);
        }
        finally { _one.Release(); }
    }

    /// <summary>The foreground loop. Ends when cancelled, or when retrying cannot help.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        var wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
            { FullMode = BoundedChannelFullMode.DropWrite });
        void Wake() => wake.Writer.TryWrite(true);
        using var debounce = new Timer(_ => Wake());
        void OnChanged(bool remote, long version)
        {
            if (!remote) debounce.Change(2000, Timeout.Infinite);
        }
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Task? events = null;
        bool streamUp = false;
        int failures = 0;

        async Task Listen(string token)
        {
            try
            {
                await foreach (long cursor in _transport.EventsAsync(token, ended.Token))
                {
                    streamUp = true;
                    if (cursor != _state.Cursor) Wake();
                }
            }
            catch (Exception) { } // whatever broke the stream, the loop must wake up and try again
            streamUp = false;
            if (!ended.IsCancellationRequested) Wake(); // the sync then finds out whether the PC is gone
        }

        _store.Changed += OnChanged;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var status = await SyncAsync(stop);
                if (status is SyncStatus.Unauthorized or SyncStatus.UpdateRequired or SyncStatus.TooLarge) return;
                if (status != SyncStatus.Idle)
                {
                    await Task.Delay(Backoff(++failures), stop);
                    continue;
                }
                failures = 0;
                if (events is null or { IsCompleted: true }) events = Listen((await _tokens.GetAsync())!);

                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                if (!streamUp) limit.CancelAfter(TimeSpan.FromMinutes(5));
                try { await wake.Reader.ReadAsync(limit.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
                // A dropped stream must not spin when syncing still works
                if (events.IsCompleted) await Task.Delay(Backoff(1), stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            _store.Changed -= OnChanged;
            ended.Cancel();
            if (events is not null) await events;
        }
    }

    private static string Request(BoardDocument changes, long since)
    {
        var node = JsonNode.Parse(BoardSerializer.Serialize(changes))!.AsObject();
        var device = (string?)node["deviceId"];
        node.Remove("deviceId");
        node.Remove("version");
        // Sequence numbers are local only
        foreach (var list in new[] { "cards", "dailyTasks", "categories", "phrases", "medications", "doses", "asks" })
            foreach (var item in node[list]!.AsArray()) item!.AsObject().Remove("seq");
        node.Remove("runs");
        node.Remove("autorunPhone");
        node["dailyDays"]!.AsObject().Remove("seq");
        node["dailyTime"]!.AsObject().Remove("seq");
        return new JsonObject
        {
            ["protocol"] = Protocol, ["deviceId"] = device,
            ["sinceCursor"] = since, ["changes"] = node
        }.ToJsonString();
    }

    private SyncStatus Set(SyncStatus status)
    {
        if (Status != status)
        {
            Status = status;
            StatusChanged?.Invoke(status);
        }
        return status;
    }
}
