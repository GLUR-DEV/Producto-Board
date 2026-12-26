using Android.Views;
using AndroidX.RecyclerView.Widget;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Mobile.Views;
using Rect = Android.Graphics.Rect;
using View = Microsoft.Maui.Controls.View;

namespace TaskBoard.Mobile;

/// <summary>
/// Drags a card up or down in its list by the handle at its right. The touches come from BoardSwipe, before the views see them, so
/// the list can scroll along and reuse the view of the dragged card without ending the drag.
/// </summary>
/// <param name="list">Holds the cards.</param>
/// <param name="shown">The cards as they are listed now.</param>
/// <param name="free">True for DONE, where priority does not limit the order.</param>
/// <param name="place">Puts the first card before the second, or at the end (null).</param>
public sealed class CardReorder(CollectionView list, Func<IReadOnlyList<CardDisplay>> shown, bool free, Action<Guid, Guid?> place)
{
    private readonly List<(View Card, View Handle)> _rows = [];   // the list reuses its few card views
    private Guid? _dragged, _before;
    private float _finger;
    private IDispatcherTimer? _scroll;

    /// <summary>Goes over the list, at the same place and size.</summary>
    public BoxView DropLine { get; } = new()
    {
        Color = Palette.Accent, HeightRequest = 2, Margin = new Thickness(16, 0), VerticalOptions = LayoutOptions.Start,
        InputTransparent = true, IsVisible = false
    };

    public void Add(View card, View handle) => _rows.Add((card, handle));

    /// <summary>True when the touch is on the handle of a card, which is then dragged.</summary>
    internal bool Start(MotionEvent e)
    {
        var row = _rows.Find(r => IsUnder(r.Handle, e));
        if (row.Card?.BindingContext is not CardDisplay card) return false;
        _dragged = card.Id;
        Move(e.RawY);
        _scroll = list.Dispatcher.CreateTimer();
        _scroll.Interval = TimeSpan.FromMilliseconds(30);
        _scroll.Tick += (_, _) => ScrollAlong();
        _scroll.Start();
        return true;
    }

    internal void Move(float finger)
    {
        _finger = finger;
        var cards = shown();
        if (cards.FirstOrDefault(c => c.Id == _dragged) is not { } dragged) { DropLine.IsVisible = false; return; }
        var others = cards.Where(c => c.Id != _dragged).ToList();

        var tops = new Dictionary<Guid, (double Top, double Height)>();
        foreach (var (view, _) in _rows)
        {
            bool visible = view.Handler?.PlatformView is Android.Views.View { IsAttachedToWindow: true, IsShown: true };
            if (!visible || view.BindingContext is not CardDisplay card) continue;
            view.Opacity = card.Id == _dragged ? 0.4 : 1;
            tops[card.Id] = (DragHandle.TopIn(list, view), view.Height);
        }

        double y = DragHandle.Within(list, finger);
        int at = others.FindIndex(c => tops.TryGetValue(c.Id, out var row) && y < row.Top + row.Height / 2);
        if (at < 0) at = others.FindLastIndex(c => tops.ContainsKey(c.Id)) + 1; // below the last one on the screen
        at = SortRules.Allowed(others.ConvertAll(c => c.Priority), dragged.Priority, at, free);
        _before = at < others.Count ? others[at].Id : null;

        double? line = at < others.Count && tops.TryGetValue(others[at].Id, out var next) ? next.Top - 6
            : at > 0 && tops.TryGetValue(others[at - 1].Id, out var last) ? last.Top + last.Height + 4 : null;
        DropLine.IsVisible = line is not null; // null: the place is beyond the edge of the screen
        if (line is { } top) DropLine.TranslationY = Math.Max(0, top);
    }

    /// <summary>Near the upper or lower edge the list scrolls along.</summary>
    private void ScrollAlong()
    {
        const double edge = 56, speed = 10;
        double y = DragHandle.Within(list, _finger);
        double by = y < edge ? -speed : y > list.Height - edge ? speed : 0;
        if (by == 0 || list.Handler?.PlatformView is not RecyclerView view) return;
        view.ScrollBy(0, (int)(by * (view.Resources?.DisplayMetrics?.Density ?? 1)));
        Move(_finger);
    }

    internal void End(bool drop)
    {
        _scroll?.Stop();
        _scroll = null;
        DropLine.IsVisible = false;
        foreach (var (view, _) in _rows) view.Opacity = 1;
        var dragged = _dragged;
        _dragged = null;
        if (drop && dragged is { } id && shown().Any(c => c.Id == id)) place(id, _before);
    }

    internal static bool IsUnder(View view, MotionEvent e)
    {
        var area = new Rect();
        return view.Handler?.PlatformView is Android.Views.View { IsAttachedToWindow: true, IsShown: true } platform
            && platform.GetGlobalVisibleRect(area) && area.Contains((int)e.GetX(), (int)e.GetY());
    }
}
