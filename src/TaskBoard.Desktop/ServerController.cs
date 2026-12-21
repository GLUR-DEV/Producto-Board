using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using TaskBoard.Core;
using TaskBoard.Models;
using TaskBoard.Server;

namespace TaskBoard;

/// <summary>Starts and stops the sync server inside the desktop app.</summary>
internal sealed class ServerController
{
    private readonly BoardStore _store;
    private readonly DesktopSettings _settings;
    private WebApplication? _app;

    public Pairing Pairing { get; }
    public SyncLog Log { get; }
    public bool Running => _app is not null;
    public string Status { get; private set; } = "Stopped";
    public DateTime? LastSync { get; private set; }

    /// <summary>The detected Tailscale name; empty falls back to the typed one.</summary>
    public string DetectedName { get; set; } = "";
    public string TailnetName => DetectedName.Length > 0 ? DetectedName : _settings.TailnetName;

    /// <summary>May be raised on a server thread.</summary>
    public event Action? Changed;

    public ServerController(BoardStore store, DesktopSettings settings)
    {
        (_store, _settings) = (store, settings);
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TaskBoard");
        Pairing = new Pairing(Path.Combine(folder, "devices.json"));
        Log = new SyncLog(Path.Combine(folder, "sync-log.json"));
        Log.Synced += _ => { LastSync = DateTime.Now; Changed?.Invoke(); };
    }

    public void Start()
    {
        Stop();
        if (_settings.ServerId.Length == 0)
        {
            _settings.ServerId = Guid.NewGuid().ToString();
            _settings.TrySave();
        }
        var app = SyncServer.Create(_store, Pairing, _settings.ServerId, _settings.Port, () => TailnetName, Log);
        try
        {
            // Task.Run keeps the server's continuations off the UI thread, so waiting cannot deadlock
            Task.Run(() => app.StartAsync()).GetAwaiter().GetResult();
            (_app, Status) = (app, "Listening");
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            Status = "Port in use";
            Task.Run(async () => await app.DisposeAsync()).Wait();
        }
        Changed?.Invoke();
        if (Running && DetectedName.Length == 0) _ = DetectAsync();
    }

    public async Task<TailscaleState> DetectAsync()
    {
        var (state, name) = await Tailscale.DetectAsync();
        DetectedName = name;
        return state;
    }

    /// <summary>Waits at most 5 seconds.</summary>
    public void Stop()
    {
        if (_app is not { } app) return;
        _app = null;
        Status = "Stopped";
        Task.Run(async () =>
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await app.StopAsync(limit.Token);
            await app.DisposeAsync();
        }).Wait(TimeSpan.FromSeconds(5));
        Changed?.Invoke();
    }
}
