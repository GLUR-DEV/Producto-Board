using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>The pairing part of the Settings tab.</summary>
public sealed class PairingViewModel : ObservableObject
{
    private readonly PairingService _service;
    private readonly Func<Task<ReplaceChoice>> _askReplace;
    private readonly Func<Task>? _beforeChange, _afterChange;
    private string _host = "", _code = "", _deviceName = "", _status = "", _linkHost = "";
    private string? _linkServerId;
    private bool _busy, _paired;

    /// <param name="askReplace">Asked when the PC is not the one the phone was last paired with.</param>
    /// <param name="beforeChange">Awaited before the token or board changes (pairing or unpairing), so nothing syncs meanwhile.</param>
    /// <param name="afterChange">Awaited once pairing or unpairing has finished, whatever the result.</param>
    public PairingViewModel(PairingService service, Func<Task<ReplaceChoice>> askReplace, string defaultDeviceName,
        Func<Task>? beforeChange = null, Func<Task>? afterChange = null)
    {
        (_service, _askReplace, _beforeChange, _afterChange) = (service, askReplace, beforeChange, afterChange);
        _host = service.Settings.Host;
        _deviceName = service.Settings.DeviceName.Length > 0 ? service.Settings.DeviceName : defaultDeviceName;
    }

    public string Host
    {
        get => _host;
        set
        {
            if (!SetProperty(ref _host, value)) return;
            if (PairLink.NormaliseHost(value) != _linkHost) _linkServerId = null; // typed over the QR's host
        }
    }

    public string Code { get => _code; set => SetProperty(ref _code, value); }
    public string DeviceName { get => _deviceName; set => SetProperty(ref _deviceName, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    public bool IsBusy
    {
        get => _busy;
        private set { if (SetProperty(ref _busy, value)) OnPropertyChanged(nameof(CanEdit)); }
    }

    public bool CanEdit => !IsBusy;

    public bool IsPaired
    {
        get => _paired;
        private set
        {
            if (!SetProperty(ref _paired, value)) return;
            OnPropertyChanged(nameof(PairedText));
            OnPropertyChanged(nameof(IsUnpaired));
        }
    }

    public bool IsUnpaired => !IsPaired;
    public string PairedText => IsPaired ? $"Paired with {_service.Settings.Host}." : "Not paired with a PC.";

    /// <summary>For problems the view model cannot see itself, such as a refused camera permission.</summary>
    public void Report(string message) => Status = message;

    public async Task InitAsync() => IsPaired = await _service.IsPairedAsync();

    /// <summary>Fills the fields from a scanned QR code or an opened link. The person still taps Pair.</summary>
    public bool ApplyLink(string? text)
    {
        if (PairLink.Parse(text) is not { } link)
        {
            Status = "That is not a Task Board pairing code.";
            return false;
        }
        Host = link.Host;
        _linkHost = link.Host;
        _linkServerId = link.ServerId;
        Code = link.Code;
        Status = "Code received. Check the phone's name, then tap Pair.";
        return true;
    }

    public async Task PairAsync()
    {
        string host = PairLink.NormaliseHost(Host);
        string? code = PairLink.NormaliseCode(Code);
        string name = DeviceName.Trim();
        if (host.Length == 0) { Status = "Enter the PC's tailnet name, for example pc.tail1234.ts.net."; return; }
        if (code is null) { Status = "The code has 10 letters and digits, like 7M3Q9-4XK2B."; return; }
        if (name.Length == 0) { Status = "Enter a name for this phone."; return; }
        if (name.Length > 40) name = name[..40];

        IsBusy = true;
        bool paused = false;
        try
        {
            bool wipe = false;
            if (_service.IsDifferentPc(host, _linkServerId))
            {
                var choice = await _askReplace();
                if (choice == ReplaceChoice.Cancel) { Status = "Pairing cancelled."; return; }
                wipe = choice == ReplaceChoice.Wipe;
            }
            if (_beforeChange is not null) { await _beforeChange(); paused = true; }
            Status = "Pairing...";
            var result = await _service.PairAsync(host, code, name, _linkServerId, wipe);
            Status = result switch
            {
                PairResult.Paired => $"Paired with {host}.",
                PairResult.WrongCode => "That code was not accepted. It may have expired: show a new one in File > Sync on the PC.",
                PairResult.TooManyAttempts => "Too many attempts. Wait a minute and try again.",
                PairResult.Unreachable => "Can't reach the PC. Check that Tailscale is on, the PC app is running and Sync is switched on.",
                _ => "The PC refused the request."
            };
            if (result == PairResult.Paired)
            {
                IsPaired = true;
                Code = "";
                DeviceName = name;
            }
        }
        finally
        {
            if (paused && _afterChange is not null) await _afterChange();
            IsBusy = false;
        }
    }

    public async Task UnpairAsync()
    {
        if (_beforeChange is not null) await _beforeChange();
        try { await _service.UnpairAsync(); }
        finally { if (_afterChange is not null) await _afterChange(); }
        IsPaired = false;
        Status = "Unpaired. The board on this phone was kept.";
    }
}
