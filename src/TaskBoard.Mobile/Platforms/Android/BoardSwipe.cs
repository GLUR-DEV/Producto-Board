using Android.App;
using Android.Views;
using Google.Android.Material.Tabs;
using TaskBoard.Mobile.Views;
using Rect = Android.Graphics.Rect;
using View = Android.Views.View;

namespace TaskBoard.Mobile;

/// <summary>
/// The board's sideways swipes, and dragging a card by its handle, also in the daily list. One that starts on the tab bar or near a screen edge changes the page;
/// one that starts on a card moves the card. Handled here, before the views see the touch, because
/// SwipeView does not get its touches reliably inside a refreshing list on a tabbed page.
/// </summary>
internal sealed class BoardSwipe(Activity activity)
{
    /// <summary>Wider than Android's own back gesture, which takes about the outer 24 dp.</summary>
    private const float EdgeDp = 40, PageSwipeDp = 48;

    private float _startX, _startY;
    private bool _watching, _swiping;
    private CardReorder? _reorder; // not null while a card is dragged by its handle
    private CardView? _card; // null while swiping means a page swipe

    /// <summary>True when the touch belongs to a swipe and must not reach the views.</summary>
    public bool Handle(MotionEvent e, Action<MotionEvent> sendToViews)
    {
        if (_reorder is not null) return HandleReorder(e);
        float density = activity.Resources?.DisplayMetrics?.Density ?? 1;
        float dx = e.RawX - _startX, dy = e.RawY - _startY;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                Reset();
                (_startX, _startY) = (e.RawX, e.RawY);
                if (Reorder is { } reorder && reorder.Start(e))
                {
                    _reorder = reorder;
                    return true;
                }
                if (Tabs is not { IsShowing: true } tabs) return false;
                _watching = InPageZone(e, density);
                if (!_watching)
                {
                    _card = tabs.FindCard(card => CardReorder.IsUnder(card, e));
                    _watching = _card is not null;
                }
                return false;
            case MotionEventActions.PointerDown when !_swiping:
                Reset();
                return false;
            case MotionEventActions.Move when _watching:
                float slop = ViewConfiguration.Get(activity)?.ScaledTouchSlop ?? 8 * density;
                if (Math.Abs(dy) > slop && Math.Abs(dy) >= Math.Abs(dx)) Reset(); // scrolling the list
                else if (Math.Abs(dx) > slop)
                {
                    (_watching, _swiping) = (false, true);
                    // Let go of whatever was pressed, so it is not also tapped
                    if (MotionEvent.Obtain(e) is { } cancel)
                    {
                        cancel.Action = MotionEventActions.Cancel;
                        sendToViews(cancel);
                        cancel.Recycle();
                    }
                }
                return _swiping;
            case MotionEventActions.Move when _swiping:
                _card?.Drag(dx / density);
                return true;
            case MotionEventActions.Up when _swiping:
                var swiped = _card;
                (_swiping, _card) = (false, null);
                if (swiped is not null) swiped.Release(dx / density);
                else if (Math.Abs(dx) >= PageSwipeDp * density) Tabs?.ShowNeighbour(next: dx < 0);
                return true;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                Reset();
                return false;
            default:
                return _swiping;
        }
    }

    /// <summary>Until the finger is lifted nothing else gets the touches.</summary>
    private bool HandleReorder(MotionEvent e)
    {
        switch (e.ActionMasked)
        {
            case MotionEventActions.Move:
                _reorder?.Move(e.RawY);
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                var reorder = _reorder;
                _reorder = null;
                reorder?.End(drop: e.ActionMasked == MotionEventActions.Up);
                break;
        }
        return true;
    }

    private void Reset()
    {
        if (_swiping) _card?.Release(0);
        (_watching, _swiping, _card) = (false, false, null);
    }

    private static Page? Shown =>
        (Microsoft.Maui.Controls.Application.Current?.Windows.LastOrDefault()?.Page as NavigationPage)?.CurrentPage;

    private static BoardTabs? Tabs => Shown as BoardTabs;

    /// <summary>The list on the screen whose cards can be put in order.</summary>
    private static CardReorder? Reorder => Shown switch
    {
        BoardTabs { IsShowing: true, CurrentPage: ColumnPage column } => column.Reorder,
        DailyTasksPage { Navigation.ModalStack.Count: 0 } daily => daily.Reorder,
        _ => null
    };

    private bool InPageZone(MotionEvent e, float density)
    {
        if (activity.Window?.DecorView is not { } root || FindTabs(root) is not { } bar) return false;
        var area = new Rect();
        if (!bar.GetGlobalVisibleRect(area) || e.GetY() < area.Top) return false; // the toolbar is not a swipe zone
        return e.GetY() <= area.Bottom || e.GetX() <= EdgeDp * density || e.GetX() >= root.Width - EdgeDp * density;
    }

    private static TabLayout? FindTabs(View view)
    {
        if (view is TabLayout tabs) return tabs;
        if (view is ViewGroup group)
            for (int i = 0; i < group.ChildCount; i++)
                if (group.GetChildAt(i) is { } child && FindTabs(child) is { } found) return found;
        return null;
    }
}
