using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using TaskBoard.Core;

namespace TaskBoard;

/// <summary>Only runs Git commands that read. Nothing is fetched, and Git never asks for a sign-in.</summary>
internal static class Git
{
    /// <summary>The checkout that holds the folder, or null.</summary>
    public static async Task<RepoInfo?> ReadFolderAsync(string folder)
    {
        var limit = TimeSpan.FromSeconds(10);
        // Without optional locks, so it never gets in the way of a Git command the person is running.
        // A repository can name a program as its fsmonitor; showing a card must not start it.
        string[] inFolder = ["--no-optional-locks", "-c", "core.fsmonitor=false", "-C", folder];
        if (await RunAsync(limit, [.. inFolder, "status", "--porcelain=v2", "--branch", "--untracked-files=all"]) is not { } status)
            return null;
        string? tag = await RunAsync(limit, [.. inFolder, "describe", "--tags", "--abbrev=0"]); // fails when there is no tag
        return RepoInfo.FromStatus(status, tag ?? "");
    }

    /// <summary>The files of the checkout that are not committed, or null when the folder is in none.</summary>
    public static async Task<IReadOnlyList<string>?> ChangedFilesAsync(string folder) =>
        (await RunAsync(TimeSpan.FromSeconds(10), ["--no-optional-locks", "-c", "core.fsmonitor=false", "-c", "core.quotePath=false",
            "-C", folder, "status", "--porcelain"]))?
        .Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => line.Length > 3).Select(line => line[3..].Trim().Trim('"')).ToList();

    /// <summary>The repository on GitHub, or null. A private one is only found when Git is already signed in to it.</summary>
    public static async Task<RepoInfo?> ReadGitHubAsync(string repo) =>
        await RunAsync(TimeSpan.FromSeconds(20), ["-c", "core.askPass=", "-c", "versionsort.suffix=-", "ls-remote", "--symref",
            "--sort=-v:refname", GitHubRepo.ToUrl(repo), "HEAD", "refs/tags/*"]) is { } refs ? RepoInfo.FromRemote(refs) : null;

    /// <summary>What Git printed, or null when it is not installed, failed or took too long.</summary>
    private static async Task<string?> RunAsync(TimeSpan limit, string[] arguments)
    {
        if (Find() is not { } exe) return null;
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        // Set when Task Board was started from a Git hook or a VS Code terminal: another repository, or a sign-in window
        foreach (string name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_ASKPASS", "SSH_ASKPASS" })
            start.Environment.Remove(name);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "never";
        try
        {
            using var process = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(limit);
            try
            {
                string output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                return process.ExitCode == 0 ? output : null;
            }
            catch (OperationCanceledException) { process.Kill(entireProcessTree: true); }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or AggregateException)
        {
        }
        return null;
    }

    private static string? Find() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"))
        .Where(Path.IsPathFullyQualified)
        .Select(folder => Path.Combine(folder, "git.exe"))
        .FirstOrDefault(File.Exists);
}
