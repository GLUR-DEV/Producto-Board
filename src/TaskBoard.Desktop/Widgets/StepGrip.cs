using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace TaskBoard.Widgets;

/// <summary>The dots before a step, to drag it by. It only reports the mouse; the card view decides where the step lands.</summary>
internal sealed class StepGrip : Control
{
    private bool _down, _dragging, _hover;
    private Point _start;

    public event Action? Started;
    public event Action? Moved;
    /// <summary>True when the step was dropped, false when the drag was cancelled.</summary>
    public event Action<bool>? Ended;

    public StepGrip()
    {
        SetStyle(Gfx.PaintStyles, true);
        SetStyle(ControlStyles.Selectable, false); // the keyboard has Alt+Up and Alt+Down
        TabStop = false;
        BackColor = Theme.Window;
        Cursor = Cursors.SizeNS;
        AccessibleRole = AccessibleRole.Grip;
    }

    /// <summary>Where the mouse was last, on the screen.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Point Mouse { get; private set; }

    public void Cancel() => End(false);

    private void End(bool drop)
    {
        bool dragged = _dragging;
        _down = _dragging = false;
        if (dragged) Ended?.Invoke(drop);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) (_down, _start) = (true, e.Location);
        else Cancel();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Mouse = PointToScreen(e.Location);
        if (_down && !_dragging && Math.Abs(e.Y - _start.Y) >= SystemInformation.DragSize.Height)
        {
            _dragging = true;
            Started?.Invoke();
        }
        if (_dragging) Moved?.Invoke();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) End(true);
    }

    /// <summary>Another window took the mouse. After a drop this does nothing, because the drag has ended.</summary>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        Cancel();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(_hover || _dragging ? Theme.Accent : Theme.Grip);
        float dot = LogicalToDeviceUnits(2), step = LogicalToDeviceUnits(5);
        float left = (Width - step - dot) / 2f, top = (Height - 2 * step - dot) / 2f;
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 2; column++)
                e.Graphics.FillEllipse(brush, left + column * step, top + row * step, dot, dot);
    }
}
