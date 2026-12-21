using System.Diagnostics;
using TaskBoard.Core;

namespace TaskBoard;

/// <summary>The desktop's open board: migration, loading, auto-save, Import and Export.</summary>
internal sealed class BoardSession : IDisposable
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskBoard");

    public BoardStore Store { get; }
    public Autosave Autosave { get; }

    /// <summary>No usable board was found: offer Import or Start empty.</summary>
    public bool IsNew { get; }

    /// <summary>Something to tell the person after start-up, or null.</summary>
    public string? Warning { get; }

    private BoardSession(BoardDocument? document, string? warning)
    {
        IsNew = document is null;
        Warning = warning;
        Store = new BoardStore(document ?? BoardStore.CreateEmpty(), StoreRole.Hub);
        Autosave = new Autosave(Store, Path.Combine(Folder, "board.json"));
    }

    /// <summary>
    /// Throws if migration or reading fails. The app must then stop, because saving an empty board
    /// would prevent the migration from ever running again.
    /// </summary>
    public static BoardSession Open()
    {
        var rejected = new List<string>();
        SettingsMigration.Run(Folder, Classify, rejected);
        var document = BoardFiles.Load(Path.Combine(Folder, "board.json"), out string? warning);
        if (rejected.Count > 0)
            warning = $"{rejected.Count} daily task(s) could not be migrated. See settings.v3.json.bak.";
        return new BoardSession(document, warning);
    }

    /// <summary>Returns the number of records that could not be read.</summary>
    public int Import(string path, bool cards, bool dailyTasks, bool schedule)
    {
        var rejected = new List<string>();
        var file = BoardSerializer.Deserialize(File.ReadAllText(path),
            new HybridClock("00000000"), Classify, rejected);
        Store.Import(file, cards, dailyTasks, schedule);
        return rejected.Count;
    }

    public void Export(string path) =>
        File.WriteAllText(path, BoardSerializer.Serialize(Store.Snapshot(), forExport: true));

    /// <summary>Call on exit and shutdown. Tries for 2 seconds; false means changes are not saved.</summary>
    public bool Flush()
    {
        var watch = Stopwatch.StartNew();
        while (!Autosave.Flush())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(2)) return false;
            Thread.Sleep(200);
        }
        return true;
    }

    private static ResourceKind Classify(string address) =>
        Models.ResourceOpener.IsPath(address) ? ResourceKind.Path : ResourceKind.Web;

    public void Dispose() => Autosave.Dispose();
}
