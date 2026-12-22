using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>The Settings tab. Shows the app version and any start-up warning. Pairing has its own view model.</summary>
public sealed partial class SettingsPageViewModel : ObservableObject
{
    [ObservableProperty] private string _versionText;
    [ObservableProperty] private string? _warning;

    public SettingsPageViewModel(string version, string? warning)
    {
        _versionText = $"Task Board {version}";
        _warning = warning;
    }

    public bool HasWarning => !string.IsNullOrEmpty(Warning);

    partial void OnWarningChanged(string? value) => OnPropertyChanged(nameof(HasWarning));
}
