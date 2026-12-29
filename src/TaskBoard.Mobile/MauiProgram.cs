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
        Func<string, ISyncTransport> transportFor = host => new HttpSyncTransport(new HttpClient
            { BaseAddress = new Uri($"https://{host}"), Timeout = Timeout.InfiniteTimeSpan });
        builder.Services.AddSingleton(sp => new PairingService(
            sp.GetRequiredService<PhoneBoard>(), sp.GetRequiredService<ITokenStore>(), sp.GetRequiredService<PhoneSettings>(),
            transportFor));
        builder.Services.AddSingleton(sp => new SyncController(
            sp.GetRequiredService<PhoneBoard>(), sp.GetRequiredService<ITokenStore>(), sp.GetRequiredService<PhoneSettings>(),
            transportFor));
        builder.Services.AddSingleton(sp =>
        {
            var sync = sp.GetRequiredService<SyncController>();
            return new PairingViewModel(sp.GetRequiredService<PairingService>(),
                () => Dialogs.AskReplaceAsync(sp.GetRequiredService<PhoneBoard>().Store.Medication().Meds.Count > 0),
                DeviceInfo.Current.Name, sync.PauseAsync, async () =>
                {
                    await sync.ReconnectAsync();
                    await sp.GetRequiredService<IBackgroundSync>().ApplyAsync();
                });
        });
        builder.Services.AddSingleton(sp => new BoardPageViewModel(
            sp.GetRequiredService<PhoneBoard>().Store, sp.GetRequiredService<SyncController>(),
            action => MainThread.BeginInvokeOnMainThread(action)));
        builder.Services.AddSingleton(sp => new SettingsPageViewModel(
            AppInfo.Current.VersionString, sp.GetRequiredService<PhoneBoard>().Warning));
        builder.Services.AddSingleton(sp => new CategoriesViewModel(
            sp.GetRequiredService<PhoneBoard>().Store, action => MainThread.BeginInvokeOnMainThread(action)));
        builder.Services.AddSingleton(sp => new ScheduleViewModel(
            sp.GetRequiredService<PhoneBoard>().Store, action => MainThread.BeginInvokeOnMainThread(action)));
        builder.Services.AddSingleton(sp => new DailyTasksViewModel(
            sp.GetRequiredService<PhoneBoard>().Store, action => MainThread.BeginInvokeOnMainThread(action)));
        builder.Services.AddSingleton(sp => new PhrasesViewModel(
            sp.GetRequiredService<PhoneBoard>().Store, action => MainThread.BeginInvokeOnMainThread(action)));
        builder.Services.AddSingleton<Notifications>();
        builder.Services.AddSingleton<BackgroundSync>();
        builder.Services.AddSingleton<IBackgroundSync>(sp => sp.GetRequiredService<BackgroundSync>());
        builder.Services.AddSingleton(sp => new SyncNotices(
            sp.GetRequiredService<PhoneBoard>().Store, sp.GetRequiredService<SyncController>(),
            sp.GetRequiredService<PhoneSettings>(), sp.GetRequiredService<Notifications>()));
        builder.Services.AddSingleton<BackgroundSyncViewModel>();
        builder.Services.AddSingleton<MedNotifications>();
        builder.Services.AddSingleton(sp => new MedReminders(
            sp.GetRequiredService<PhoneBoard>().Store, sp.GetRequiredService<PhoneSettings>(), sp.GetRequiredService<MedNotifications>(),
            Path.Combine(sp.GetRequiredService<PhoneBoard>().Folder, "med-reminders.json")));
        builder.Services.AddSingleton(sp => new MedsViewModel(
            sp.GetRequiredService<PhoneBoard>().Store, sp.GetRequiredService<PhoneSettings>(), sp.GetRequiredService<MedReminders>(),
            sp.GetRequiredService<MedNotifications>(), action => MainThread.BeginInvokeOnMainThread(action)));
        builder.Services.AddSingleton(sp => new WidgetUpdates(
            sp.GetRequiredService<PhoneBoard>().Store, sp.GetRequiredService<SyncController>(), sp.GetRequiredService<PhoneSettings>()));
        // One set of pages for each window
        builder.Services.AddScoped<DailyTasksPage>();
        builder.Services.AddScoped<PhrasesPage>();
        builder.Services.AddScoped<MedsPage>();
        builder.Services.AddScoped<SettingsPage>();
        builder.Services.AddScoped<BoardTabs>();
        builder.Services.AddScoped(sp => new NavigationPage(sp.GetRequiredService<BoardTabs>())
            { BarBackgroundColor = Palette.Chrome, BarTextColor = Palette.Text });
        return builder.Build();
    }
}
