using System.Text.Json;

namespace TaskBoard.Core;

/// <summary>phone-settings.json: the PC this phone last paired with and the phone's name. No token here.</summary>
public sealed class PhoneSettings
{
    private string _path = "";

    /// <summary>Kept after unpairing, so a different PC can be told apart.</summary>
    public string Host { get; set; } = "";
    public string ServerId { get; set; } = "";
    public string DeviceName { get; set; } = "";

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
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(_path + ".tmp", _path, true);
    }
}
