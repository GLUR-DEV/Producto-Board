using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using TaskBoard.Core;
using TaskBoard.Mobile.Views;
using Color = Android.Graphics.Color;

namespace TaskBoard.Mobile;

/// <summary>The home screen widget: the cards of one column. It only opens the app, it never changes a card.</summary>
[BroadcastReceiver(Name = "com.glursolutions.taskboard.BoardWidget", Label = "Task Board column", Exported = false)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/board_widget")]
public sealed class BoardWidget : AppWidgetProvider
{
    public const string RefreshAction = "refresh";

    /// <summary>Its own action, because Android would otherwise take its taps for those of a notification.</summary>
    private const string OpenAction = "com.glursolutions.taskboard.OPEN_FROM_WIDGET";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Action == RefreshAction) Work(); // the day changed, or the last sync is now long ago
        else base.OnReceive(context, intent);
    }

    // Also after a restart of the phone and an update of the app
    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids) => Work();

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? manager, int id, Bundle? options) => Work();

    public override void OnDeleted(Context? context, int[]? ids)
    {
        if (context is not null) WidgetOptions.Remove(context, ids ?? []);
    }

    public override void OnDisabled(Context? context) => Work(); // the last one has gone: also cancels the alarm

    /// <summary>Draws off the main thread, before Android may end the app.</summary>
    private void Work()
    {
        if (IPlatformApplication.Current?.Services is not { } services) return;
        var pending = GoAsync();
        _ = Task.Run(() =>
        {
            try { services.GetRequiredService<WidgetUpdates>().Draw(); }
            finally { pending?.Finish(); }
        });
    }

    // ---- What it looks like -------------------------------------------------

    private enum WidgetSize { Small, Medium, Large }

    /// <summary>In dp. The phone app is portrait only, and in portrait Android gives the smallest width and the largest height.</summary>
    private static WidgetSize SizeOf(Bundle? options)
    {
        int width = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) ?? 0;
        int height = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
        // Not told yet: the size at which it is added
        if (width == 0 || height == 0) return WidgetSize.Medium;
        return width < 180 ? WidgetSize.Small : height < 255 ? WidgetSize.Medium : WidgetSize.Large;
    }

    public static void Draw(Context context, AppWidgetManager manager, int id, Func<CardStatus, WidgetBoard> read)
    {
        var options = WidgetOptions.Load(context, id);
        var size = SizeOf(manager.GetAppWidgetOptions(id));
        var board = read(options.Column);
        bool small = size == WidgetSize.Small;

        var views = new RemoteViews(context.PackageName, small ? Resource.Layout.widget_small : Resource.Layout.widget_list);
        views.SetInt(Android.Resource.Id.Background, "setImageAlpha", options.Opacity * 255 / 100); // the text stays solid
        views.SetTextViewText(Resource.Id.widget_title, board.Title);
        views.SetTextViewText(Resource.Id.widget_count, $"{board.Count}");
        views.SetContentDescription(Resource.Id.widget_count, board.CountText);
        views.SetOnClickPendingIntent(small ? Resource.Id.widget_root : Resource.Id.widget_header, Open(context, new WidgetLink(board.Column)));
        if (small)
        {
            Show(views, Resource.Id.widget_overdue, board.OverdueText);
            manager.UpdateAppWidget(id, views);
            return;
        }

        Show(views, Resource.Id.widget_stale, board.StaleText);
        views.SetOnClickPendingIntent(Resource.Id.widget_add, Open(context, WidgetLink.NewCard));
        views.SetOnClickPendingIntent(Resource.Id.widget_empty, Open(context, new WidgetLink(board.Column)));
        // Android keeps one list for each address, so everything the list depends on is part of it
        var list = new Intent(context, typeof(WidgetListService));
        list.SetData(Android.Net.Uri.Parse($"widget://{id}/{board.Column}/{size == WidgetSize.Large}"));
#pragma warning disable CA1422 // the replacement of these two cannot be used before Android 12
        views.SetRemoteAdapter(Resource.Id.widget_list, list);
        views.SetEmptyView(Resource.Id.widget_list, Resource.Id.widget_empty);
        views.SetPendingIntentTemplate(Resource.Id.widget_list, Open(context, null));
        manager.UpdateAppWidget(id, views);
        manager.NotifyAppWidgetViewDataChanged(id, Resource.Id.widget_list);
#pragma warning restore CA1422
    }

    private static void Show(RemoteViews views, int id, string text)
    {
        views.SetTextViewText(id, text);
        views.SetViewVisibility(id, text.Length > 0 ? ViewStates.Visible : ViewStates.Gone);
    }

    /// <param name="link">Null for the list: each row then fills in its own.</param>
    private static PendingIntent Open(Context context, WidgetLink? link)
    {
        var open = new Intent(context, typeof(MainActivity)).SetAction(OpenAction)
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        if (link is not null) open.SetData(Android.Net.Uri.Parse(link.ToString()));
        var kind = link is not null ? PendingIntentFlags.Immutable
            : OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0;
        return PendingIntent.GetActivity(context, 0, open, kind | PendingIntentFlags.UpdateCurrent)!;
    }

    public static RemoteViews Row(Context context, WidgetCard card, bool large)
    {
        var row = new RemoteViews(context.PackageName, large ? Resource.Layout.widget_row_large : Resource.Layout.widget_row);
        row.SetInt(Resource.Id.row_priority, "setColorFilter", PriorityColor(card.Priority));
        row.SetTextViewText(Resource.Id.row_title, card.Title);
        row.SetContentDescription(Resource.Id.row, card.AccessibleText);
        if (large)
        {
            row.SetTextViewText(Resource.Id.row_date, card.DateText);
            row.SetTextColor(Resource.Id.row_date, new Color(context.GetColor(card.IsOverdue ? Resource.Color.widget_error : Resource.Color.widget_muted)));
            row.SetTextViewText(Resource.Id.row_steps, card.Steps);
        }
        return row;
    }

    public static RemoteViews MoreRow(Context context, string text)
    {
        var row = new RemoteViews(context.PackageName, Resource.Layout.widget_row_more);
        row.SetTextViewText(Resource.Id.row, text);
        return row;
    }

    public static RemoteViews Opening(RemoteViews row, WidgetLink link)
    {
        row.SetOnClickFillInIntent(Resource.Id.row, new Intent().SetData(Android.Net.Uri.Parse(link.ToString())));
        return row;
    }

    private static int PriorityColor(Priority priority)
    {
        var color = (Microsoft.Maui.Graphics.Color)new PriorityColorConverter(text: false)
            .Convert(priority, typeof(object), null, System.Globalization.CultureInfo.InvariantCulture);
        return color.ToInt();
    }
}

/// <summary>Gives Android the rows of a widget's list.</summary>
[Service(Name = "com.glursolutions.taskboard.WidgetListService", Permission = "android.permission.BIND_REMOTEVIEWS", Exported = false)]
public sealed class WidgetListService : RemoteViewsService
{
    public override IRemoteViewsFactory OnGetViewFactory(Intent? intent)
    {
        var path = intent?.Data?.PathSegments;
        var column = Enum.TryParse<CardStatus>(path?[0], out var known) ? known : CardStatus.Todo;
        return new Rows(ApplicationContext!, column, large: path?[1] == bool.TrueString);
    }

    private sealed class Rows(Context context, CardStatus column, bool large) : Java.Lang.Object, IRemoteViewsFactory
    {
        private WidgetBoard? _board;

        // Called on a background thread
        public void OnDataSetChanged() => _board = IPlatformApplication.Current?.Services.GetRequiredService<WidgetUpdates>().Read(column);

        private bool HasMore => _board?.MoreText.Length > 0;
        public int Count => _board is { } board ? board.Cards.Count + (HasMore ? 1 : 0) : 0;

        public RemoteViews? GetViewAt(int position)
        {
            if (_board is not { } board || position < 0 || position >= Count) return null;
            return position < board.Cards.Count
                ? BoardWidget.Opening(BoardWidget.Row(context, board.Cards[position], large), new WidgetLink(column, board.Cards[position].Id))
                : BoardWidget.Opening(BoardWidget.MoreRow(context, board.MoreText), new WidgetLink(column));
        }

        public long GetItemId(int position) => _board is { } board && position >= 0 && position < board.Cards.Count
            ? BitConverter.ToInt64(board.Cards[position].Id.ToByteArray()) : -1;

        public bool HasStableIds => true;
        public int ViewTypeCount => 2;
        public RemoteViews? LoadingView => null;
        public void OnCreate() { }
        public void OnDestroy() { }
    }
}

/// <summary>What was chosen on the setup screen of one widget. Kept on this phone only.</summary>
public sealed record WidgetOptions(CardStatus Column, int Opacity)
{
    private static ISharedPreferences File(Context context) => context.GetSharedPreferences("widgets", FileCreationMode.Private)!;

    public static WidgetOptions Load(Context context, int id)
    {
        var file = File(context);
        int column = file.GetInt($"{id}.column", (int)CardStatus.Todo);
        return new(Enum.IsDefined((CardStatus)column) ? (CardStatus)column : CardStatus.Todo,
            WidgetBoard.Opacity(file.GetInt($"{id}.opacity", WidgetBoard.MaxOpacity)));
    }

    public void Save(Context context, int id) =>
        File(context).Edit()!.PutInt($"{id}.column", (int)Column)!.PutInt($"{id}.opacity", Opacity)!.Commit();

    public static void Remove(Context context, IEnumerable<int> ids)
    {
        var edit = File(context).Edit()!;
        foreach (int id in ids) edit.Remove($"{id}.column")!.Remove($"{id}.opacity");
        edit.Apply();
    }
}
