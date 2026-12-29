using System.Text.Json;

namespace TaskBoard.Core;

/// <summary>phone-settings.json: the PC this phone last paired with, the phone's name, the sync switches and the medication reminders. No token here.</summary>
public sealed class PhoneSettings
{
    private readonly object _gate = new(); // background sync saves from its own threads
    private string _path = "";

    /// <summary>Kept after unpairing, so a different PC can be told apart.</summary>
    public string Host { get; set; } = "";
    public string ServerId { get; set; } = "";
    public string DeviceName { get; set; } = "";

    /// <summary>Sync about every 15 minutes while the app is closed.</summary>
    public bool BackgroundSync { get; set; }
    /// <summary>Keep the connection open while the app is closed. Only counts while BackgroundSync is on.</summary>
    public bool LiveSync { get; set; }

    /// <summary>Medication reminders on this phone. Null until the person has chosen.</summary>
    public bool? MedReminders { get; set; }
    /// <summary>When the phone tells that a medication runs low, as HH:mm.</summary>
    public string RefillTime { get; set; } = "10:00";

    /// <summary>The last good sync with the paired PC, for the home screen widget. Null when not paired.</summary>
    public DateTimeOffset? LastSync { get; set; }

    /// <summary>When the PC stopped being reachable, or null while syncing works.</summary>
    public DateTimeOffset? FailingSince { get; set; }
    /// <summary>The problem the person was last told about, so each is told once. Null while syncing works.</summary>
    public SyncStatus? ToldAbout { get; set; }

    public static PhoneSettings Load(string path)
    {
        PhoneSettings settings;
        try { settings = JsonSerializer.Deserialize<PhoneSettings>(File.ReadAllText(path)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            settings = new();
        }
        settings._path = path;
        return settings;
    }

    public void Save()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(this));
            File.Move(_path + ".tmp", _path, true);
        }
    }
}
