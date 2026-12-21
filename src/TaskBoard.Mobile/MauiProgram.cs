using CommunityToolkit.Maui;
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
        builder.UseMauiApp<App>().UseMauiCommunityToolkit();

        // One board, kept in the app's private folder.
        builder.Services.AddSingleton(_ => PhoneBoard.Open(FileSystem.AppDataDirectory));
        builder.Services.AddSingleton<ITokenStore, SecureTokenStore>();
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
