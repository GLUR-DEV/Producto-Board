using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using TaskBoard.Core;

namespace TaskBoard;

internal enum PlaceResult { Placed, NoChat, NotInFront, NoAnswer }

/// <summary>
/// Finds the open VS Code windows and puts prompts into their Claude Code chat. DevAssist (1.1.0 or newer) does that inside
/// VS Code and listens on a named pipe for each window. Windows without it are found through the files Claude Code keeps.
/// </summary>
internal static class CodeWindows
{
    private const string PipePrefix = "taskboard-prompts-";
    private const int Protocol = 1;

    public static async Task<List<CodeWindow>> FindAsync()
    {
        var windows = (await Task.WhenAll(Pipes().Select(DescribeAsync))).OfType<CodeWindow>().ToList();
        foreach (var other in FromClaudeCode())
            if (!windows.Exists(w => w.Folders.Any(f => CodeWindow.IsSame(f, other.Open))))
                windows.Add(other);
        return windows;
    }

    /// <summary>Waits until the window is in front, then adds the prompt to its chat. The window must be coming forward already.</summary>
    public static async Task<PlaceResult> PlaceAsync(CodeWindow window, string prompt, string step)
    {
        const int wait = 20_000;
        var reply = await AskAsync(window.Pipe!, new { type = "prompt", text = prompt, step, wait }, wait + 8_000);
        return (reply is { } r && r.TryGetProperty("result", out var result) ? result.GetString() : null) switch
        {
            "placed" => PlaceResult.Placed,
            "no-chat" => PlaceResult.NoChat,
            "not-in-front" => PlaceResult.NotInFront,
            _ => PlaceResult.NoAnswer
        };
    }

    // ---- DevAssist ----------------------------------------------------------

    private static List<string> Pipes()
    {
        try { return Directory.EnumerateFiles(@"\\.\pipe\", PipePrefix + "*").Select(p => Path.GetFileName(p)).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return []; }
    }

    private static async Task<CodeWindow?> DescribeAsync(string pipe)
    {
        if (await AskAsync(pipe, new { type = "hello" }, 1500) is not { } about) return null;
        try
        {
            if (about.GetProperty("protocol").GetInt32() != Protocol || about.GetProperty("open").GetString() is not { } open) return null;
            var folders = about.GetProperty("folders").EnumerateArray().Select(f => f.GetString() ?? "").ToList();
            return folders.Count == 0 ? null : new CodeWindow(open, folders, about.GetProperty("chat").GetBoolean(), pipe);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>One line of JSON each way. Null when there is no proper answer in time; hanging up also calls the request off.</summary>
    private static async Task<JsonElement?> AskAsync(string pipe, object request, int milliseconds)
    {
        using var stop = new CancellationTokenSource(milliseconds);
        try
        {
            // CurrentUserOnly: never hand a prompt to a pipe that belongs to someone else on this PC
            await using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(stop.Token);
            await client.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request) + "\n"), stop.Token);
            using var reader = new StreamReader(client, Encoding.UTF8);
            if (await reader.ReadLineAsync(stop.Token) is not { } line) return null;
            using var reply = JsonDocument.Parse(line);
            return reply.RootElement.ValueKind == JsonValueKind.Object ? reply.RootElement.Clone() : null;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // ---- Claude Code --------------------------------------------------------

    /// <summary>Claude Code writes a small file for each window it runs in. One can be left behind after a crash.</summary>
    private static List<CodeWindow> FromClaudeCode()
    {
        var result = new List<CodeWindow>();
        string home = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } custom ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        string[] files;
        try { files = Directory.GetFiles(Path.Combine(home, "ide"), "*.lock"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return result; }
        foreach (string file in files)
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(file));
                var window = json.RootElement;
                if (window.GetProperty("ideName").GetString() != "Visual Studio Code" || !IsVsCode(window.GetProperty("pid").GetInt32())) continue;
                var folders = window.GetProperty("workspaceFolders").EnumerateArray().Select(f => f.GetString() ?? "").ToList();
                // With more folders it is a workspace, and its file, which is needed to bring it forward, is not listed
                if (folders is [{ Length: > 0 } folder]) result.Add(new CodeWindow(folder, folders));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException
                                           or InvalidOperationException or FormatException) { }
        }
        return result;
    }

    private static bool IsVsCode(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName.Equals("Code", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }
}
