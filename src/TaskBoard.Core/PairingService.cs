namespace TaskBoard.Core;

public enum PairResult { Paired, WrongCode, TooManyAttempts, Unreachable, Failed }
public enum ReplaceChoice { Cancel, KeepAndMerge, Wipe }

/// <summary>Pairs the phone with a PC and unpairs it. The board is kept unless the person chooses to wipe it.</summary>
public sealed class PairingService(PhoneBoard board, ITokenStore tokens, PhoneSettings settings,
    Func<string, ISyncTransport> transportFor)
{
    public PhoneSettings Settings => settings;

    public async Task<bool> IsPairedAsync() => await tokens.GetAsync() is not null && settings.Host.Length > 0;

    /// <summary>True if this is not the PC the phone was last paired with (even if it has since been unpaired).</summary>
    public bool IsDifferentPc(string host, string? serverId)
    {
        if (settings.Host.Length == 0) return false;
        if (settings.ServerId.Length > 0 && !string.IsNullOrEmpty(serverId))
            return settings.ServerId != serverId;
        return !settings.Host.Equals(host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The wipe happens only after the PC has accepted the code, so a failed pairing loses nothing.</summary>
    public async Task<PairResult> PairAsync(string host, string code, string deviceName, string? serverId,
        bool wipe, CancellationToken stop = default)
    {
        var client = new SyncClient(board.Store, transportFor(host), tokens, board.SyncStatePath,
            new SyncLog(board.SyncLogPath), board.Flush);
        int status;
        try { status = await client.PairAsync(code, deviceName, stop); }
        catch (Exception ex) when (ex is HttpRequestException or IOException
            || (ex is OperationCanceledException && !stop.IsCancellationRequested))
        {
            return PairResult.Unreachable;
        }
        if (status != 200)
            return status switch { 401 => PairResult.WrongCode, 429 => PairResult.TooManyAttempts, _ => PairResult.Failed };

        if (wipe)
        {
            board.Store.Clear();
            board.Flush();
        }
        else board.Store.ForgetRuns(); // the PC sends its own
        (settings.Host, settings.ServerId, settings.DeviceName, settings.LastSync) = (host, serverId ?? "", deviceName, null);
        settings.Save();
        return PairResult.Paired;
    }

    /// <summary>Forgets the token only. The board and the last PC's details stay.</summary>
    public async Task UnpairAsync()
    {
        await tokens.ClearAsync();
        board.Store.ForgetRuns();
        settings.LastSync = null;
        settings.Save();
    }
}
