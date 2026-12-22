using TaskBoard.Core;

namespace TaskBoard.Mobile.Services;

/// <summary>Keeps the sync token in Android's secure storage. It is never written to the board folder.</summary>
public sealed class SecureTokenStore : ITokenStore
{
    private const string Key = "taskboard.token";
    private readonly SemaphoreSlim _gate = new(1);
    private string? _token; // so background sync does not depend on reading the storage again and again

    public async Task<string?> GetAsync()
    {
        await _gate.WaitAsync();
        try { return _token ??= await SecureStorage.Default.GetAsync(Key); }
        // Counts as "not paired" for now. The stored token stays, because the next read may work;
        // if the keystore was really reset, pairing again replaces it.
        catch (Exception) { return null; }
        finally { _gate.Release(); }
    }

    public async Task SetAsync(string token)
    {
        await _gate.WaitAsync();
        try
        {
            try { await SecureStorage.Default.SetAsync(Key, token); }
            catch (Exception)
            {
                SecureStorage.Default.Remove(Key); // unreadable after a keystore reset: start afresh
                await SecureStorage.Default.SetAsync(Key, token);
            }
            _token = token;
        }
        finally { _gate.Release(); }
    }

    public async Task ClearAsync()
    {
        await _gate.WaitAsync();
        try
        {
            SecureStorage.Default.Remove(Key);
            _token = null;
        }
        finally { _gate.Release(); }
    }
}
