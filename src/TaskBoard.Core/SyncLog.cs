using System.Text.Json;

namespace TaskBoard.Core;

public enum SyncLogKind { Overwritten, EditDiscardedByDelete, RecordRejected }

public sealed record SyncLogEntry(DateTimeOffset Time, string Device, Guid? CardId, string Title,
    string Field, string LostValue, SyncLogKind Kind);

/// <summary>sync-log.json: replaced values, kept 30 days on this device and never synced.</summary>
public sealed class SyncLog
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly TimeProvider _time;
    private List<SyncLogEntry> _entries = new();

    public SyncLog(string path, TimeProvider? time = null)
    {
        _path = path;
        _time = time ?? TimeProvider.System;
        try
        {
            if (File.Exists(path))
                _entries = JsonSerializer.Deserialize<List<SyncLogEntry>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // An unreadable history must not stop the app
        }
    }

    /// <summary>Raised on a server thread for every sync, with the device name.</summary>
    public event Action<string>? Synced;

    public void Add(string device, IEnumerable<Overwrite> overwrites, IEnumerable<string> rejected)
    {
        Synced?.Invoke(device);
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            var added = overwrites.Select(o => new SyncLogEntry(now, device, o.CardId, o.Title, o.Field,
                    o.LostValue, o.ByDelete ? SyncLogKind.EditDiscardedByDelete : SyncLogKind.Overwritten))
                .Concat(rejected.Select(r => new SyncLogEntry(now, device, null, "", "record", r,
                    SyncLogKind.RecordRejected)))
                .ToList();
            if (added.Count == 0) return;
            _entries.AddRange(added);
            _entries.RemoveAll(e => now - e.Time > TimeSpan.FromDays(30));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
                File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_entries));
                File.Move(_path + ".tmp", _path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The sync already succeeded; the next entry tries the write again
            }
        }
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<SyncLogEntry> Recent(int count = 50)
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return _entries.Where(e => now - e.Time <= TimeSpan.FromDays(30)).Reverse().Take(count).ToList();
        }
    }
}
