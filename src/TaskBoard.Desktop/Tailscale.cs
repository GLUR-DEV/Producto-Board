using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace TaskBoard;

internal enum TailscaleState { NotFound, NotSignedIn, Ready }

/// <summary>Only ever runs "tailscale status --json". The serve command is for the person to run.</summary>
internal static class Tailscale
{
    public static async Task<(TailscaleState State, string Name)> DetectAsync()
    {
        string? exe = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale"))
            .Where(folder => folder.Length > 0)
            .Select(folder => Path.Combine(folder, "tailscale.exe"))
            .FirstOrDefault(File.Exists);
        if (exe is null) return (TailscaleState.NotFound, "");

        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, "status --json")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                string json = await process.StandardOutput.ReadToEndAsync(limit.Token);
                using var status = JsonDocument.Parse(json);
                var root = status.RootElement;
                if (root.GetProperty("BackendState").GetString() == "Running")
                {
                    string name = root.GetProperty("Self").GetProperty("DNSName").GetString()?.TrimEnd('.') ?? "";
                    if (name.Length > 0) return (TailscaleState.Ready, name);
                }
            }
            catch (OperationCanceledException) { process.Kill(); }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or JsonException
            or KeyNotFoundException or IOException)
        {
        }
        return (TailscaleState.NotSignedIn, "");
    }
}
