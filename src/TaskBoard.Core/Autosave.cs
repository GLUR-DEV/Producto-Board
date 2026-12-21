namespace TaskBoard.Core;

/// <summary>Writes 500 ms after the last change, and retries every 30 s after a failure.</summary>
public sealed class Autosave : IDisposable
{
    private readonly object _gate = new();
    private readonly BoardStore _store;
    private readonly string _path;
    private readonly Timer _timer;
    private long _saved;

    /// <summary>True after a save, false after a failure. Raised on a background thread.</summary>
    public event Action<bool>? Saved;

    public Autosave(BoardStore store, string path)
    {
        (_store, _path, _saved) = (store, path, store.Version);
        _timer = new Timer(_ => Flush());
        store.Changed += OnChanged;
    }

    private void OnChanged(bool remote, long version) => _timer.Change(500, Timeout.Infinite);

    /// <param name="force">Write even if nothing changed, for first-run migration.</param>
    public bool Flush(bool force = false)
    {
        bool ok = true;
        lock (_gate)
        {
            long version = _store.Version;
            if (!force && version == _saved) return true;
            try
            {
                string temp = _path + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
                File.WriteAllText(temp, _store.ToJson());
                if (File.Exists(_path)) File.Replace(temp, _path, _path + ".bak");
                else File.Move(temp, _path);
                _saved = version;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ok = false;
                _timer.Change(30_000, Timeout.Infinite);
            }
        }
        Saved?.Invoke(ok);
        return ok;
    }

    public void Dispose()
    {
        _store.Changed -= OnChanged;
        _timer.Dispose();
    }
}
