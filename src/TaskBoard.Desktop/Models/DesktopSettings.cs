using System.Security;
using System.Text.Json;
using Microsoft.Win32;

namespace TaskBoard.Models;

/// <summary>Settings for this PC only, in %AppData%\TaskBoard\settings.json. Never synced.</summary>
internal sealed class DesktopSettings
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>When true, closing the window (X) hides the app in the system tray instead of quitting.</summary>
    public bool MinimizeToTray { get; set; }

    public bool ServerEnabled { get; set; }
    public int Port { get; set; } = 47820;
    public string ServerId { get; set; } = "";

    /// <summary>Typed by hand, used only if Tailscale detection fails.</summary>
    public string TailnetName { get; set; } = "";

    /// <summary>Shows Autorun beside Run.</summary>
    public bool Autorun { get; set; }
    /// <summary>Paired phones may start autoruns.</summary>
    public bool AutorunPhone { get; set; }
    /// <summary>The name for claude --model. Empty for Claude Code's own setting.</summary>
    public string AutorunModel { get; set; } = "";

    /// <summary>Where the medication window was last. Null until it has been closed once.</summary>
    public WindowPlace? MedicationWindow { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskBoard", "settings.json");

    public static DesktopSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new DesktopSettings();
            return JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(FilePath), Options)
                   ?? new DesktopSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new DesktopSettings();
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
}

/// <summary>A window's place and size on the screen, in pixels.</summary>
internal sealed record WindowPlace(int X, int Y, int Width, int Height);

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

    /// <summary>Rewrites the startup entry if the program it points to no longer exists.</summary>
    public static void RepairPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(ValueName) is string stored && !File.Exists(stored.Trim('"'))) SetEnabled(true);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException
                                       or InvalidOperationException)
        {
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
