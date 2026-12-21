using TaskBoard.Core;

namespace TaskBoard.Mobile.Services;

/// <summary>Keeps the sync token in Android's secure storage. It is never written to the board folder.</summary>
public sealed class SecureTokenStore : ITokenStore
{
    private const string Key = "taskboard.token";

    public async Task<string?> GetAsync()
    {
        try { return await SecureStorage.Default.GetAsync(Key); }
        catch (Exception)
        {
            // The keystore can be reset (for example after a lock screen change): treat it as "not paired".
            SecureStorage.Default.Remove(Key);
            return null;
        }
    }

    public Task SetAsync(string token) => SecureStorage.Default.SetAsync(Key, token);

    public Task ClearAsync()
    {
        SecureStorage.Default.Remove(Key);
        return Task.CompletedTask;
    }
}
