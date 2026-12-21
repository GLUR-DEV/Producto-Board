using System.Security;
using System.Text.Json;
using Microsoft.Win32;

namespace TaskBoard.Models;

/// <summary>Per-user app settings, stored in %AppData%\TaskBoard\settings.json.</summary>
internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>When true, closing the window (X) hides the app in the system tray instead of quitting.</summary>
    public bool MinimizeToTray { get; set; }

    /// <summary>Categories that were used before, offered in the card editor's drop-down.</summary>
    public List<string> Categories { get; set; } = new();

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskBoard", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options)
                           ?? new AppSettings();
            settings.Categories ??= new List<string>();
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public bool TrySave()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Adds the category to the remembered list. Returns true if the list changed.</summary>
    public bool RememberCategory(string category)
    {
        category = category.Trim();
        if (category.Length == 0) return false;
        if (Categories.Contains(category, StringComparer.OrdinalIgnoreCase)) return false;
        Categories.Add(category);
        return true;
    }
}

/// <summary>"Run on startup" is a value under the current user's Run registry key.</summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "TaskBoard";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>Throws UnauthorizedAccessException, SecurityException or IOException if the registry can't be written.</summary>
    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            var path = Environment.ProcessPath
                       ?? throw new InvalidOperationException("The path of the running program is unknown.");
            key.SetValue(ValueName, $"\"{path}\"");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
