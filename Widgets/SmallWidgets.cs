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
