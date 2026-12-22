using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>What the phone's system does for background sync.</summary>
public interface IBackgroundSync
{
    bool NotificationsAllowed { get; }
    /// <summary>The app is exempt from battery optimisation.</summary>
    bool BatteryExempt { get; }
    Task AskNotificationsAsync();
    /// <summary>Shows the system's question. The answer is known when the app returns.</summary>
    void AskBattery();
    /// <summary>Starts or stops the periodic and live sync to match the settings and the pairing.</summary>
    Task ApplyAsync();
}

/// <summary>The background sync part of Settings. Live sync needs background sync, so one switch turns everything off.</summary>
public sealed partial class BackgroundSyncViewModel : ObservableObject
{
    private readonly PhoneSettings _settings;
    private readonly IBackgroundSync _system;

    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _isLive;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNote))] private string _note = "";

    public BackgroundSyncViewModel(PhoneSettings settings, IBackgroundSync system)
    {
        (_settings, _system) = (settings, system);
        _isOn = settings.BackgroundSync;
        _isLive = settings.BackgroundSync && settings.LiveSync;
        Refresh();
    }

    public bool HasNote => Note.Length > 0;

    /// <summary>The work started by the last switch change. For tests.</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    partial void OnIsOnChanged(bool value)
    {
        if (!value) IsLive = false;
        Working = ChangeAsync(turnedOn: value);
    }

    partial void OnIsLiveChanged(bool value)
    {
        if (value && !IsOn) IsLive = false;
        else if (IsOn) Working = ChangeAsync(turnedOn: false);
    }

    private async Task ChangeAsync(bool turnedOn)
    {
        (_settings.BackgroundSync, _settings.LiveSync) = (IsOn, IsOn && IsLive);
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Note = "This setting could not be saved, so it lasts only until the app closes.";
            return;
        }
        if (turnedOn)
        {
            // Before anything can want to notify. The battery question comes last, as it leaves the app.
            if (!_system.NotificationsAllowed) await _system.AskNotificationsAsync();
            await _system.ApplyAsync();
            if (IsOn && !_system.BatteryExempt) _system.AskBattery();
        }
        else await _system.ApplyAsync();
        Refresh();
    }

    /// <summary>Also call it when the app returns, because the person may have changed Android's settings.</summary>
    public void Refresh()
    {
        var notes = new List<string>();
        if (IsOn && !_system.NotificationsAllowed)
            notes.Add("Notifications are off for Task Board, so you won't be told about new cards or sync problems. You can allow them in Android's settings.");
        if (IsOn && !_system.BatteryExempt)
            notes.Add("Android may delay or stop background sync to save battery. To avoid that, set Task Board's battery use to unrestricted in Android's settings.");
        Note = string.Join("\n", notes);
    }
}
