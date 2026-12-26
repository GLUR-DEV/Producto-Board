using Android.Views;
using View = Microsoft.Maui.Controls.View;

namespace TaskBoard.Mobile;

/// <summary>
/// Lets a view be dragged up and down inside a page that scrolls. It reads Android's touches itself, because with a pan gesture the
/// page would take over and scroll as soon as the finger moves up or down.
/// </summary>
internal static class DragHandle
{
    /// <param name="started">False when nothing can be dragged now.</param>
    /// <param name="moved">Gets the height of the finger on the screen, for <see cref="Within"/>.</param>
    /// <param name="ended">True when it was let go, false when Android took the touch away.</param>
    public static void Attach(View handle, Func<bool> started, Action<float> moved, Action<bool> ended)
    {
        bool dragging = false;
        handle.HandlerChanged += (_, _) =>
        {
            if (handle.Handler?.PlatformView is Android.Views.View view) view.Touch += OnTouch;
        };

        void OnTouch(object? sender, Android.Views.View.TouchEventArgs e)
        {
            if (e.Event is not { } touch) return;
            e.Handled = true;
            switch (touch.ActionMasked)
            {
                case MotionEventActions.Down:
                    (sender as Android.Views.View)?.Parent?.RequestDisallowInterceptTouchEvent(true);
                    dragging = started();
                    if (dragging) moved(touch.RawY);
                    break;
                case MotionEventActions.Move when dragging:
                    moved(touch.RawY);
                    break;
                case MotionEventActions.Up or MotionEventActions.Cancel when dragging:
                    dragging = false;
                    ended(touch.ActionMasked == MotionEventActions.Up);
                    break;
            }
        }
    }

    /// <summary>How far the top of a view is below that of another, in the units of the layout.</summary>
    public static double TopIn(View list, View view)
    {
        if (view.Handler?.PlatformView is not Android.Views.View platform) return 0;
        var at = new int[2];
        platform.GetLocationOnScreen(at);
        return Within(list, at[1]);
    }

    /// <summary>A height on the screen as a distance from the top of a view, in the units of the layout.</summary>
    public static double Within(View view, float screenY)
    {
        if (view.Handler?.PlatformView is not Android.Views.View platform) return 0;
        var at = new int[2];
        platform.GetLocationOnScreen(at);
        return (screenY - at[1]) / (platform.Resources?.DisplayMetrics?.Density ?? 1);
    }
}
