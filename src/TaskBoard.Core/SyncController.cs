using TaskBoard.Core.ViewModels;

namespace TaskBoard.Core;

/// <summary>
/// Owns the phone's long-lived SyncClient. While the app is in the foreground it keeps
/// SyncClient.RunAsync going; it stops when the app is hidden. Pairing, unpairing and a new PC
/// rebuild the client, because the client holds the sync cursor in memory.
/// </summary>
public sealed class SyncController(PhoneBoard board, ITokenStore tokens, PhoneSettings settings,
    Func<string, ISyncTransport> transportFor) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private SyncClient? _client;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private bool _foreground;

    /// <summary>The client's status, only meaningful while <see cref="IsPaired"/>.</summary>
    public SyncStatus Status { get; private set; }
    /// <summary>A token is held and a PC is known. A revoked token still counts: Status says Unauthorized then.</summary>
    public bool IsPaired { get; private set; }
    /// <summary>At least one sync finished since the client was built.</summary>
    public bool HasSynced { get; private set; }
    public bool PhoneIsOlder => _client?.PhoneIsOlder ?? false;

    /// <summary>Raised on any thread when the status or the paired state changes.</summary>
    public event Action? Changed;

    public StatusChip Chip => StatusChip.For(Status, IsPaired, PhoneIsOlder, HasSynced);

    /// <summary>The app came to the foreground: sync now and keep syncing.</summary>
    public void Start() => _ = StartAsync();

    /// <summary>The app was hidden: stop the foreground loop.</summary>
    public void Stop() => _ = StopAsync();

    public async Task StartAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _foreground = true;
            if (_client is null) await BuildClientAsync();
            StartLoop();
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _foreground = false;
            await StopLoopAsync();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Called before pairing or unpairing: nothing may sync while the token and cursor change.</summary>
    public async Task PauseAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await StopLoopAsync();
            _client = null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Called after pairing or unpairing: builds a client from the new state.</summary>
    public async Task ReconnectAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await StopLoopAsync();
            await BuildClientAsync();
            if (_foreground) StartLoop();
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    /// <summary>Pull to refresh and the Sync now button. One round trip, whatever the loop is doing.</summary>
    public async Task<SyncStatus> SyncNowAsync()
    {
        SyncClient? client;
        await _gate.WaitAsync();
        try
        {
            if (_client is null) await BuildClientAsync();
            client = _client;
        }
        finally { _gate.Release(); }
        if (client is null)
        {
            Changed?.Invoke();
            return SyncStatus.Unauthorized;
        }

        var status = await client.SyncAsync();
        if (status == SyncStatus.Idle)
        {
            // The loop ends when the PC refuses the phone. A good sync means it can run again.
            await _gate.WaitAsync();
            try { if (_foreground && ReferenceEquals(client, _client)) StartLoop(); }
            finally { _gate.Release(); }
        }
        return status;
    }

    private async Task BuildClientAsync()
    {
        if (_client is not null) _client.StatusChanged -= OnClientStatus;
        _client = null;
        HasSynced = false;
        Status = SyncStatus.Idle;
        IsPaired = await tokens.GetAsync() is not null && settings.Host.Length > 0;
        if (!IsPaired) return;
        var client = new SyncClient(board.Store, transportFor(settings.Host), tokens, board.SyncStatePath,
            new SyncLog(board.SyncLogPath), board.Flush);
        client.StatusChanged += OnClientStatus;
        _client = client;
    }

    private void OnClientStatus(SyncStatus status)
    {
        if (status == SyncStatus.Idle && Status == SyncStatus.Syncing) HasSynced = true;
        Status = status;
        Changed?.Invoke();
    }

    private void StartLoop()
    {
        if (_client is null || _loop is { IsCompleted: false }) return;
        _stop = new CancellationTokenSource();
        var (client, stop) = (_client, _stop.Token);
        _loop = Task.Run(async () =>
        {
            try { await client.RunAsync(stop); }
            catch (Exception) when (!stop.IsCancellationRequested) { /* the next start or Sync now tries again */ }
        });
    }

    private async Task StopLoopAsync()
    {
        _stop?.Cancel();
        if (_loop is not null)
        {
            try { await _loop; }
            catch (OperationCanceledException) { }
        }
        (_loop, _stop) = (null, null);
    }

    public void Dispose() => _stop?.Cancel();
}
