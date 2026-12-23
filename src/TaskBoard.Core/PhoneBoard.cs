namespace TaskBoard.Core;

/// <summary>
/// The phone's open board: loads board.json from the app's private folder, runs it as a Client store
/// and keeps it auto-saved. Platform-free so it can be tested.
/// </summary>
public sealed class PhoneBoard : IDisposable
{
    public BoardStore Store { get; }
    public Autosave Autosave { get; }
    public string Folder { get; }

    /// <summary>Something to tell the person after start-up (a damaged file was set aside), or null.</summary>
    public string? Warning { get; }

    /// <summary>First run: no usable board was found, so the board started empty.</summary>
    public bool IsNew { get; }

    public string BoardPath => Path.Combine(Folder, "board.json");
    public string SyncStatePath => Path.Combine(Folder, "sync-state.json");
    public string SyncLogPath => Path.Combine(Folder, "sync-log.json");

    private PhoneBoard(string folder)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
        var document = BoardFiles.Load(BoardPath, out string? warning);
        IsNew = document is null;
        Warning = warning;
        Store = new BoardStore(document ?? BoardStore.CreateEmpty(), StoreRole.Client);
        Store.ContinueAfter(SyncState.Load(SyncStatePath).LastPushedSeq);
        Autosave = new Autosave(Store, BoardPath);
        // A fresh board has its device id only in memory: write it now so it never changes.
        if (IsNew) Autosave.Flush(force: true);
    }

    public static PhoneBoard Open(string folder) => new(folder);

    /// <summary>Call when the app goes to the background. False means the last changes are not saved.</summary>
    public bool Flush() => Autosave.Flush();

    public void Dispose() => Autosave.Dispose();
}
