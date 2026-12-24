using TaskBoard.Core;
using TaskBoard.Models;

namespace TaskBoard;

/// <summary>
/// Remembers the Git info of the repositories on cards and reads it again when it is old. The project folder comes
/// first; GitHub is only asked when that is not a checkout. Use it on the UI thread only.
/// </summary>
internal sealed class RepoWatch
{
    private static readonly TimeSpan GitHubAge = TimeSpan.FromMinutes(10);

    private sealed class Entry
    {
        public RepoInfo? Info;
        public bool Reading;
        public DateTime ReadAt = DateTime.MinValue;
    }

    private readonly Dictionary<(string Folder, string Repo), Entry> _entries = new();
    private readonly SemaphoreSlim _slots = new(4);

    /// <summary>Raised on the UI thread when the info of any repository changed, or was read for the first time.</summary>
    public event Action? Changed;

    public RepoInfo? Info(string folder, string gitHub) => _entries.GetValueOrDefault(Key(folder, gitHub))?.Info;

    /// <summary>True until the first read is over.</summary>
    public bool IsFirstRead(string folder, string gitHub) =>
        _entries.GetValueOrDefault(Key(folder, gitHub)) is not { } entry || entry.ReadAt == DateTime.MinValue;

    /// <param name="folderAge">How old the info of a project folder may be. GitHub is asked at most every 10 minutes.</param>
    public void Refresh(IEnumerable<(string Folder, string GitHub)> cards, TimeSpan folderAge)
    {
        foreach (var key in cards.Select(c => Key(c.Folder, c.GitHub)).Distinct())
        {
            if (key is ("", "")) continue;
            if (!_entries.TryGetValue(key, out var entry)) _entries[key] = entry = new Entry();
            bool gitHub = key.Repo.Length > 0 && entry.Info is not { FromGitHub: false };
            if (!entry.Reading && DateTime.UtcNow - entry.ReadAt >= (gitHub ? GitHubAge : folderAge)) _ = ReadAsync(key, entry);
        }
    }

    private async Task ReadAsync((string Folder, string Repo) key, Entry entry)
    {
        entry.Reading = true;
        bool first = entry.ReadAt == DateTime.MinValue;
        var before = entry.Info;
        await _slots.WaitAsync();
        try
        {
            // On another thread, because even looking for a folder on a network drive can take long
            var info = await Task.Run(async () =>
                (key.Folder.Length > 0 && Directory.Exists(key.Folder) ? await Git.ReadFolderAsync(key.Folder) : null)
                ?? (key.Repo.Length > 0 ? await Git.ReadGitHubAsync(key.Repo) : null));
            // Offline, what GitHub last said is still the best answer
            if (info is not null || before is not { FromGitHub: true }) entry.Info = info;
        }
        finally
        {
            _slots.Release();
            entry.ReadAt = DateTime.UtcNow;
            entry.Reading = false;
        }
        if (first || entry.Info != before) Changed?.Invoke();
    }

    private static (string Folder, string Repo) Key(string folder, string gitHub) =>
        (ResourceOpener.ResolvePath(folder) ?? "", GitHubRepo.IsValid(gitHub.Trim()) ? gitHub.Trim() : "");
}
