using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TaskBoard;

internal enum ClaudeResult { Opened, NoVsCode, NoExtension, WindowNotFound, NotTrusted, NoAnswer }

/// <summary>
/// Opens a prompt in the Claude Code extension of VS Code. The extension fills in the prompt but never sends it.
/// Its link has no folder and goes to the VS Code window used last, so the folder is opened first.
/// </summary>
internal static class ClaudeCode
{
    private const string Link = "vscode://anthropic.claude-code/open";

    /// <summary>Windows allows 32,767 characters for a whole command line.</summary>
    private const int MaxLink = 30_000;

    public static bool Fits(string prompt) => LinkFor(prompt).Length <= MaxLink;

    private static string LinkFor(string prompt) =>
        prompt.Length == 0 ? Link : $"{Link}?prompt={Uri.EscapeDataString(prompt.ReplaceLineEndings("\n"))}";

    /// <summary>What is missing on this PC, or null.</summary>
    public static ClaudeResult? Missing() =>
        FindVsCode() is null ? ClaudeResult.NoVsCode : HasExtension() ? null : ClaudeResult.NoExtension;

    /// <summary>Opens a folder or workspace file in VS Code. When it is open already, its window comes to the front.</summary>
    public static bool OpenFolder(string folder) => FindVsCode() is { } code && Start(code, folder);

    /// <param name="folder">An existing folder or workspace file.</param>
    /// <param name="prompt">Empty opens an empty Claude Code tab.</param>
    public static async Task<ClaudeResult> OpenAsync(string folder, string prompt)
    {
        if (FindVsCode() is not { } code) return ClaudeResult.NoVsCode;
        if (!HasExtension()) return ClaudeResult.NoExtension;
        if (!Start(code, folder)) return ClaudeResult.NoVsCode;
        if (!await WaitForWindowAsync(folder)) return ClaudeResult.WindowNotFound;
        return Start(code, "--open-url", "--", LinkFor(prompt)) ? ClaudeResult.Opened : ClaudeResult.NoVsCode;
    }

    /// <summary>Waits until the window of the folder is in front. Without that the prompt could land in another project.</summary>
    private static async Task<bool> WaitForWindowAsync(string folder)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        if (name.Length == 0) name = folder; // the root of a drive
        if (name.EndsWith(".code-workspace", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name);
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(20);)
        {
            await Task.Delay(200);
            if (ForegroundTitle() is not { } title || !title.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
            // An already open window may only pass through the front, so it has to still be there a moment later
            await Task.Delay(400);
            if (ForegroundTitle() is { } still && still.Contains(name, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>The title of the window in front, if it belongs to VS Code.</summary>
    private static string? ForegroundTitle()
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out int id);
        try
        {
            using var process = Process.GetProcessById(id);
            if (!process.ProcessName.Equals("Code", StringComparison.OrdinalIgnoreCase)) return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
        var title = new StringBuilder(512);
        GetWindowText(window, title, title.Capacity);
        return title.ToString();
    }

    private static bool Start(string code, params string[] arguments)
    {
        var start = new ProcessStartInfo(code) { UseShellExecute = false };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        // Set when Task Board itself was started from inside VS Code, and then Code.exe would not open a window
        start.Environment.Remove("ELECTRON_RUN_AS_NODE");
        try
        {
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return false; }
    }

    /// <summary>The program that Windows uses for vscode:// links.</summary>
    private static string? FindVsCode()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = root.OpenSubKey(@"Software\Classes\vscode\shell\open\command");
            if (key?.GetValue(null) is not string command || !command.StartsWith('"')) continue;
            int end = command.IndexOf('"', 1);
            if (end > 1 && command[1..end] is var path && File.Exists(path)) return path;
        }
        return null;
    }

    private static bool HasExtension() => Extensions().Any();

    /// <summary>The claude.exe in the newest version of the extension, or null.</summary>
    public static string? FindProgram() => Extensions()
        .Select(folder => (Folder: folder, Version: Regex.Match(Path.GetFileName(folder), @"-(\d+\.\d+\.\d+)")))
        .Where(e => e.Version.Success)
        .OrderByDescending(e => Version.Parse(e.Version.Groups[1].Value))
        .Select(e => Path.Combine(e.Folder, "resources", "native-binary", "claude.exe"))
        .FirstOrDefault(File.Exists);

    private static string[] Extensions()
    {
        string folder = Environment.GetEnvironmentVariable("VSCODE_EXTENSIONS") is { Length: > 0 } custom ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode", "extensions");
        try { return Directory.GetDirectories(folder, "anthropic.claude-code-*"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, out int processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
}
