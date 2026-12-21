using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>The Settings tab. In 1.1.1 it shows the app version, the pairing state and any start-up warning.</summary>
public sealed partial class SettingsPageViewModel : ObservableObject
{
    [ObservableProperty] private string _versionText;
    [ObservableProperty] private string _pairingText = "Not paired with a PC.";
    [ObservableProperty] private string? _warning;

    public SettingsPageViewModel(string version, string? warning)
    {
        _versionText = $"Task Board {version}";
        _warning = warning;
    }

    public bool HasWarning => !string.IsNullOrEmpty(Warning);

    partial void OnWarningChanged(string? value) => OnPropertyChanged(nameof(HasWarning));

    public void SetPaired(bool paired) =>
        PairingText = paired ? "Paired with a PC." : "Not paired with a PC.";
}
