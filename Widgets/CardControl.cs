using System.ComponentModel;
using System.Drawing.Drawing2D;
using TaskBoard.Models;

namespace TaskBoard.Widgets;

/// <summary>Holds the card currently being dragged (drags never leave this process).</summary>
internal static class DragContext
{
    public static TaskItem? Item { get; set; }
}

/// <summary>A rounded card: grip, title, description, priority label and date.</summary>
internal sealed class CardControl : Control
{
    private const TextFormatFlags Flags =
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top;

    private readonly record struct Metrics(Rectangle Title, Rectangle Description, Rectangle Pill, Rectangle Date, int Height);

    private bool _selected;
    private bool _hover;
    private bool _dragSource;
    private bool _mouseDown;
    private Point _downPoint;

    public event Action<TaskItem>? CardSelected;
    public event Action<TaskItem>? EditRequested;

    public CardControl(TaskItem item)
    {
        Item = item;
        SetStyle(Gfx.PaintStyles, true);
        BackColor = Theme.Column;
        Margin = new Padding(0, 0, 0, Dp(8));
        Width = Dp(200);
    }

    public TaskItem Item { get; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
        }
    }

    /// <summary>Call after the underlying item was edited.</summary>
    public void UpdateFromItem()
    {
        SetBounds(Left, Top, Width, Height, BoundsSpecified.Height);
        Invalidate();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        // The height always follows from the width and the text.
        if (Item is not null)
            height = Compute(width).Height;
        base.SetBoundsCore(x, y, width, height, specified);
    }

    private static int LineHeight(Font font) =>
        TextRenderer.MeasureText("Ag", font, new Size(int.MaxValue, int.MaxValue), Flags).Height;

    private Metrics Compute(int width)
    {
        int padH = Dp(10);
        int padV = Dp(8);
        int left = padH + Dp(14);                       // room for the grip
        int contentWidth = Math.Max(Dp(40), width - left - padH);
        int y = padV;

        int titleHeight = LineHeight(Theme.CardTitle);
        var title = new Rectangle(left, y, contentWidth, titleHeight);
        y += titleHeight + Dp(2);

        var description = Rectangle.Empty;
        if (!string.IsNullOrWhiteSpace(Item.Description))
        {
            int lineHeight = LineHeight(Theme.Body);
            int full = TextRenderer.MeasureText(
                Item.Description, Theme.Body, new Size(contentWidth, int.MaxValue),
                Flags | TextFormatFlags.WordBreak).Height;
            int height = Math.Min(full, lineHeight * 3);     // at most three lines
            description = new Rectangle(left, y, contentWidth, height);
            y += height + Dp(6);
        }
        else
        {
            y += Dp(4);
        }

        int labelWidth = TextRenderer.MeasureText(
            Item.Priority.ToString(), Theme.Small, new Size(int.MaxValue, int.MaxValue), Flags).Width;
        int pillHeight = LineHeight(Theme.Small) + Dp(3);
        var pill = new Rectangle(left, y, labelWidth + Dp(16), pillHeight);
        int dateLeft = pill.Right + Dp(8);
        var date = new Rectangle(dateLeft, y, Math.Max(0, left + contentWidth - dateLeft), pillHeight);

        return new Metrics(title, description, pill, date, y + pillHeight + padV);
    }

    private string DateText => Item.Status == CardStatus.Done
        ? $"Done {(Item.CompletedDate ?? Item.DueDate):dd MMM yyyy}"
        : $"Due {Item.DueDate:dd MMM yyyy}";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var m = Compute(Width);

        Color fill = _dragSource ? Theme.CardGhost : _hover ? Theme.CardHover : Theme.Card;
        Color border = _selected ? Theme.Accent : Theme.CardBorder;

        using (var path = Gfx.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), Dp(8)))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border, _selected ? 1.5f : 1f))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        // Grip: 2 x 3 dots
        using (var gripBrush = new SolidBrush(Theme.Grip))
        {
            int dot = Math.Max(2, Dp(3));
            int gap = Dp(5);
            int gx = Dp(10);
            int gy = (Height - (2 * gap + dot)) / 2;
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 2; col++)
                    g.FillEllipse(gripBrush, gx + col * gap, gy + row * gap, dot, dot);
        }

        TextRenderer.DrawText(g, Item.Title, Theme.CardTitle, m.Title, Theme.Text,
            Flags | TextFormatFlags.EndEllipsis);

        if (!m.Description.IsEmpty)
            TextRenderer.DrawText(g, Item.Description, Theme.Body, m.Description, Theme.TextMuted,
                Flags | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);

        using (var pillPath = Gfx.RoundRect(m.Pill, m.Pill.Height / 2))
        using (var pillBrush = new SolidBrush(Theme.PriorityFill(Item.Priority)))
            g.FillPath(pillBrush, pillPath);

        TextRenderer.DrawText(g, Item.Priority.ToString(), Theme.Small, m.Pill,
            Theme.PriorityText(Item.Priority),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        TextRenderer.DrawText(g, DateText, Theme.Small, m.Date, Theme.TextDim,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    // ---- Mouse: select, edit and drag ---------------------------------------

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        CardSelected?.Invoke(Item);
        if (e.Button == MouseButtons.Left)
        {
            _mouseDown = true;
            _downPoint = e.Location;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _mouseDown = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_mouseDown || e.Button != MouseButtons.Left) return;

        var drag = SystemInformation.DragSize;
        if (Math.Abs(e.X - _downPoint.X) < drag.Width && Math.Abs(e.Y - _downPoint.Y) < drag.Height)
            return;

        _mouseDown = false;
        BeginDrag();
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        base.OnDoubleClick(e);
        EditRequested?.Invoke(Item);
    }

    private void BeginDrag()
    {
        DragContext.Item = Item;
        _dragSource = true;
        Invalidate();
        try
        {
            DoDragDrop(Item.Title, DragDropEffects.Move);
        }
        finally
        {
            DragContext.Item = null;
            _dragSource = false;
            if (!IsDisposed) Invalidate();
        }
    }
}
