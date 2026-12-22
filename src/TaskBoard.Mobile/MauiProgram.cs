using CommunityToolkit.Maui;
using ZXing.Net.Maui.Controls;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Mobile.Services;
using TaskBoard.Mobile.Views;

namespace TaskBoard.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().UseMauiCommunityToolkit().UseBarcodeReader();

        // One board, kept in the app's private folder.
        builder.Services.AddSingleton(_ => PhoneBoard.Open(FileSystem.AppDataDirectory));
        builder.Services.AddSingleton<ITokenStore, SecureTokenStore>();
        builder.Services.AddSingleton(sp => PhoneSettings.Load(
            Path.Combine(sp.GetRequiredService<PhoneBoard>().Folder, "phone-settings.json")));
        // The timeout is infinite because the sync transport sets its own limits.
        builder.Services.AddSingleton(sp => new PairingService(
            sp.GetRequiredService<PhoneBoard>(), sp.GetRequiredService<ITokenStore>(), sp.GetRequiredService<PhoneSettings>(),
            host => new HttpSyncTransport(new HttpClient
                { BaseAddress = new Uri($"https://{host}"), Timeout = Timeout.InfiniteTimeSpan })));
        builder.Services.AddSingleton(sp => new PairingViewModel(
            sp.GetRequiredService<PairingService>(), Dialogs.AskReplaceAsync, DeviceInfo.Current.Name));
        builder.Services.AddSingleton(sp => new BoardPageViewModel(
            sp.GetRequiredService<PhoneBoard>().Store, action => MainThread.BeginInvokeOnMainThread(action)));
        builder.Services.AddSingleton(sp => new SettingsPageViewModel(
            AppInfo.Current.VersionString, sp.GetRequiredService<PhoneBoard>().Warning));
        builder.Services.AddSingleton<BoardPage>();
        builder.Services.AddSingleton<SettingsPage>();
        builder.Services.AddSingleton<AppTabs>();
        return builder.Build();
    }
}
