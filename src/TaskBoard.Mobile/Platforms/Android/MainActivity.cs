using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using TaskBoard.Mobile.Services;

namespace TaskBoard.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ScreenOrientation = ScreenOrientation.Portrait,
    LaunchMode = LaunchMode.SingleTop, WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode
        | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
    DataScheme = "taskboard", DataHost = "pair")]
public class MainActivity : MauiAppCompatActivity
{
    private BoardSwipe? _boardSwipe;

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        _boardSwipe ??= new BoardSwipe(this);
        if (e is not null && _boardSwipe.Handle(e, cancel => base.DispatchTouchEvent(cancel))) return true;
        return base.DispatchTouchEvent(e);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // A restored activity still holds the old intent; only a fresh start counts as a new link.
        if (savedInstanceState is null) PairLinkInbox.Offer(Intent?.DataString);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        PairLinkInbox.Offer(intent?.DataString);
    }
}

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    public override void OnCreate()
    {
        base.OnCreate();
        // Android allows these only for a running app, not in the manifest
        RegisterReceiver(new UnlockReceiver(), new IntentFilter(Intent.ActionUserPresent));
        var screen = new IntentFilter(Intent.ActionUserPresent);
        screen.AddAction(Intent.ActionScreenOff);
        screen.AddAction(Intent.ActionScreenOn);
        RegisterReceiver(new LockReceiver(), screen);
    }
}
