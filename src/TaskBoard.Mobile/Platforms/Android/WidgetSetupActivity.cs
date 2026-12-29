using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Widget;
using TaskBoard.Core;

namespace TaskBoard.Mobile;

/// <summary>Chooses the column and opacity of one widget. Android opens it when a widget is added, and from its long-press menu.</summary>
[Activity(Name = "com.glursolutions.taskboard.WidgetSetupActivity", Label = "Task Board widget", Theme = "@style/WidgetSetup",
    Exported = true, ExcludeFromRecents = true, ScreenOrientation = ScreenOrientation.Portrait)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetConfigure })]
public sealed class WidgetSetupActivity : Activity
{
    private int _id;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _id = Intent?.GetIntExtra(AppWidgetManager.ExtraAppwidgetId, AppWidgetManager.InvalidAppwidgetId) ?? AppWidgetManager.InvalidAppwidgetId;
        SetResult(Result.Canceled, Answer()); // leaving without Save adds nothing
        // Other apps can open this screen too, so only for a widget of this app
        if (AppWidgetManager.GetInstance(this)?.GetAppWidgetInfo(_id)?.Provider?.PackageName != PackageName)
        {
            Finish();
            return;
        }

        SetContentView(Resource.Layout.widget_setup);
        var columns = FindViewById<RadioGroup>(Resource.Id.setup_columns)!;
        var slider = FindViewById<SeekBar>(Resource.Id.setup_opacity)!;
        var percent = FindViewById<TextView>(Resource.Id.setup_percent)!;
        int Opacity() => WidgetBoard.MinOpacity + slider.Progress * WidgetBoard.OpacityStep;
        void ShowPercent() => percent.Text = slider.ContentDescription = $"Background opacity: {Opacity()}%";

        var options = WidgetOptions.Load(this, _id);
        slider.Max = (WidgetBoard.MaxOpacity - WidgetBoard.MinOpacity) / WidgetBoard.OpacityStep;
        slider.ProgressChanged += (_, _) => ShowPercent();
        if (savedInstanceState is null)
        {
            slider.Progress = (options.Opacity - WidgetBoard.MinOpacity) / WidgetBoard.OpacityStep;
            columns.Check(options.Column switch
            {
                CardStatus.Doing => Resource.Id.setup_doing, CardStatus.Done => Resource.Id.setup_done, _ => Resource.Id.setup_todo
            });
        }
        ShowPercent();

        FindViewById<Android.Widget.Button>(Resource.Id.setup_cancel)!.Click += (_, _) => Finish();
        FindViewById<Android.Widget.Button>(Resource.Id.setup_save)!.Click += (_, _) =>
        {
            int chosen = columns.CheckedRadioButtonId;
            var column = chosen == Resource.Id.setup_doing ? CardStatus.Doing : chosen == Resource.Id.setup_done ? CardStatus.Done : CardStatus.Todo;
            new WidgetOptions(column, Opacity()).Save(this, _id);
            IPlatformApplication.Current?.Services.GetRequiredService<WidgetUpdates>().Refresh();
            SetResult(Result.Ok, Answer());
            Finish();
        };
    }

    private Intent Answer() => new Intent().PutExtra(AppWidgetManager.ExtraAppwidgetId, _id);
}
