using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using TaskBoard.Core;

namespace TaskBoard;

/// <summary>Runs prompts in the background with the claude.exe that comes with the Claude Code extension of VS Code.</summary>
internal sealed class ClaudeRunner : IClaude
{
    public string? FindFolder(string folder) =>
        Models.ResourceOpener.ResolvePath(folder) is { } path && Directory.Exists(path) ? path : null;

    public string? Problem(string folder) =>
        ClaudeCode.FindProgram() is null ? "The Claude Code extension was not found in Visual Studio Code on the PC."
        // It can bring its own settings, with programs to start
        : VsCodeTrust.IsTrusted(folder) == false ? "Visual Studio Code does not trust this folder yet. Open it there once and choose to trust it."
        : null;

    public Task<IReadOnlyList<string>?> ChangedFilesAsync(string folder) => Git.ChangedFilesAsync(folder);

    public async Task<ClaudeReply> RunAsync(ClaudeJob job, CancellationToken stop)
    {
        var start = new ProcessStartInfo(ClaudeCode.FindProgram() ?? throw new FileNotFoundException("Claude Code was not found."))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = job.Folder,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        // Nobody is there to say yes, so whatever is not allowed already is refused, and questions belong in the reply
        string without = job.Edits ? "AskUserQuestion" : "AskUserQuestion,Edit,Write,NotebookEdit";
        foreach (string argument in new[]
                 {
                     "--print", "--output-format", "json", "--permission-mode", job.Edits ? "acceptEdits" : "dontAsk",
                     "--disallowedTools", without, job.Resume ? "--resume" : "--session-id", job.Session
                 }) start.ArgumentList.Add(argument);
        if (job.Model.Length > 0)
        {
            start.ArgumentList.Add("--model");
            start.ArgumentList.Add(job.Model);
        }
        // Set when Task Board was started from inside VS Code or Claude Code
        foreach (string name in new[] { "CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_SSE_PORT", "ELECTRON_RUN_AS_NODE" })
            start.Environment.Remove(name);
        start.Environment["CLAUDE_NOTIFIER_DISABLE"] = "1"; // Task Board tells about these runs itself
        start.Environment["DISABLE_AUTOUPDATER"] = "1";

        using var group = new ProcessGroup();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Claude Code could not be started.");
        group.Add(process); // it waits for the prompt, so it has not started anything yet
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(stop);
            var errors = process.StandardError.ReadToEndAsync(stop);
            try
            {
                await process.StandardInput.WriteAsync(job.Prompt.AsMemory(), stop);
                process.StandardInput.Close();
            }
            catch (IOException) { } // it ended already, and says why
            await process.WaitForExitAsync(stop);
            // Something it left running could keep these open
            await Task.WhenAny(Task.WhenAll(output, errors), Task.Delay(TimeSpan.FromSeconds(5), stop));
            group.End();
            return ClaudeOutput.Read(await output, await errors, process.ExitCode);
        }
        catch (OperationCanceledException)
        {
            group.End();
            process.WaitForExit(5000);
            throw;
        }
    }

    /// <summary>Keeps Windows from going to sleep. Belongs to the calling thread, so call it on the UI thread only.</summary>
    public static void KeepAwake(bool on) => SetThreadExecutionState(on ? 0x80000001 : 0x80000000);

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
}

/// <summary>A process with everything it starts. Windows ends them all when this closes, also when Task Board crashes.</summary>
internal sealed class ProcessGroup : IDisposable
{
    private const int LimitInformation = 9;
    private const uint KillOnClose = 0x2000;
    private IntPtr _job;

    public ProcessGroup()
    {
        _job = CreateJobObject(IntPtr.Zero, null);
        var limits = new ExtendedLimits { Basic = { Flags = KillOnClose } };
        if (_job == IntPtr.Zero || !SetInformationJobObject(_job, LimitInformation, ref limits, Marshal.SizeOf<ExtendedLimits>()))
        {
            int error = Marshal.GetLastWin32Error();
            Dispose();
            throw new Win32Exception(error);
        }
    }

    public void Add(Process process)
    {
        if (AssignProcessToJobObject(_job, process.Handle) || process.HasExited) return;
        int error = Marshal.GetLastWin32Error();
        process.Kill(entireProcessTree: true); // it could not be stopped reliably later
        throw new Win32Exception(error);
    }

    public void End()
    {
        if (_job != IntPtr.Zero) TerminateJobObject(_job, 1);
    }

    public void Dispose()
    {
        if (_job != IntPtr.Zero) CloseHandle(_job);
        _job = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public UIntPtr MinWorkingSet, MaxWorkingSet;
        public uint Processes;
        public UIntPtr Affinity;
        public uint Priority, Scheduling;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateJobObject(IntPtr security, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits limits, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] private static extern bool TerminateJobObject(IntPtr job, uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
