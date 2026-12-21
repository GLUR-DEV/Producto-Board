using System.Runtime.InteropServices;

namespace TaskBoard;

/// <summary>One running copy, because two would fight over the port and the board file.</summary>
internal static class SingleInstance
{
    private const string MutexName = @"Local\TaskBoard.Running", SignalName = @"Local\TaskBoard.Show";

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Null if another copy is running; that copy is told to come to the front.</summary>
    public static IDisposable? TryClaim()
    {
        var mutex = new Mutex(true, MutexName, out bool first);
        if (first) return mutex;
        mutex.Dispose();
        AllowSetForegroundWindow(-1);
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        signal.Set();
        return null;
    }

    public static IDisposable OnShowRequested(Action show)
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        var wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => show(), null, Timeout.Infinite, false);
        return new Listener(signal, wait);
    }

    private sealed class Listener(EventWaitHandle signal, RegisteredWaitHandle wait) : IDisposable
    {
        public void Dispose()
        {
            wait.Unregister(null);
            signal.Dispose();
        }
    }
}
