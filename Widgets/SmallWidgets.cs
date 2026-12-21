using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace TaskBoard.Widgets;

/// <summary>The dashed "Drop card here" slot shown while dragging.</summary>
internal sealed class DropZone : Control
{
    public DropZone()
    {
        SetStyle(Gfx.PaintStyles, true);
        BackColor = Theme.Column;
        Height = LogicalToDeviceUnits(44);
        Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var path = Gfx.RoundRect(new Rectangle(1, 1, Width - 3, Height - 3), LogicalToDeviceUnits(8)))
        using (var pen = new Pen(Theme.DropBorder, 1.5f) { DashStyle = DashStyle.Dash })
            g.DrawPath(pen, path);

        TextRenderer.DrawText(g, "Drop card here", Theme.Small, ClientRectangle, Theme.DropText,
            TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>A flat rounded button that can also act as a dialog's Accept/Cancel button.</summary>
internal sealed class RoundedButton : Control, IButtonControl
{
    private bool _hover;
    private bool _isDefault;

    public RoundedButton()
    {
        SetStyle(Gfx.PaintStyles | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Height = LogicalToDeviceUnits(30);
    }

    /// <summary>Accent-colored (blue) instead of the neutral fill.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Primary { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DialogResult DialogResult { get; set; }

    public void NotifyDefault(bool value)
    {
        _isDefault = value;
        Invalidate();
    }

    public void PerformClick() => OnClick(EventArgs.Empty);

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (DialogResult != DialogResult.None && FindForm() is { } form)
            form.DialogResult = DialogResult;
    }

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

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space)
        {
            e.Handled = true;
            OnClick(EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color fill = Primary
            ? (_hover ? Theme.AccentHover : Theme.Accent)
            : (_hover ? Theme.ButtonHover : Theme.ButtonFill);
        Color border = Focused || _isDefault ? Theme.Accent : Primary ? fill : Theme.CardBorder;

        using (var path = Gfx.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(7)))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Primary ? Color.White : Theme.TextSoft,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>A dark, rounded check box: box + label, toggles on click or Space.</summary>
internal sealed class DarkCheckBox : Control
{
    private bool _checked;
    private bool _hover;

    public DarkCheckBox()
    {
        SetStyle(Gfx.PaintStyles | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Height = LogicalToDeviceUnits(24);
    }

    public event EventHandler? CheckedChanged;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Focus();
        Checked = !Checked;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space)
        {
            e.Handled = true;
            Checked = !Checked;
        }
    }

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

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int size = LogicalToDeviceUnits(16);
        var box = new Rectangle(0, (Height - size) / 2, size, size);
        Color fill = _checked ? (_hover ? Theme.AccentHover : Theme.Accent) : (_hover ? Theme.ButtonHover : Theme.Field);
        Color border = Focused || _checked ? Theme.Accent : Theme.CardBorder;

        using (var path = Gfx.RoundRect(new Rectangle(box.X, box.Y, box.Width - 1, box.Height - 1), LogicalToDeviceUnits(4)))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        if (_checked)
        {
            using var tick = new Pen(Color.White, 1.8f);
            g.DrawLines(tick, new[]
            {
                new PointF(box.Left + box.Width * 0.25f, box.Top + box.Height * 0.52f),
                new PointF(box.Left + box.Width * 0.43f, box.Top + box.Height * 0.70f),
                new PointF(box.Left + box.Width * 0.76f, box.Top + box.Height * 0.30f)
            });
        }

        var textBounds = new Rectangle(box.Right + LogicalToDeviceUnits(10), 0,
            Math.Max(0, Width - box.Right - LogicalToDeviceUnits(10)), Height);
        TextRenderer.DrawText(g, Text, Font, textBounds, Theme.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
