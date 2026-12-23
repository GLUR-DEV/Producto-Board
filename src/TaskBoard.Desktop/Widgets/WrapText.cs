using System.ComponentModel;

namespace TaskBoard.Widgets;

/// <summary>Text that wraps to its width, breaking long words too. With a click handler set it looks like a link.</summary>
internal sealed class WrapText : Control
{
    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
        TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.Left | TextFormatFlags.Top;

    private readonly Font _font;
    private readonly Action? _open;
    private bool _hover;

    public WrapText(string text, Font font, Color color, Action? open = null)
    {
        (_font, _open) = (font, open);
        SetStyle(Gfx.PaintStyles, true);
        SetStyle(ControlStyles.Selectable, open is not null);
        TabStop = open is not null;
        BackColor = Theme.Window;
        ForeColor = color;
        Text = AccessibleName = text;
        AccessibleRole = open is null ? AccessibleRole.StaticText : AccessibleRole.Link;
        if (open is not null) Cursor = Cursors.Hand;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Strikeout { get; set; }

    public int HeightFor(int width) =>
        TextRenderer.MeasureText(Text, _font, new Size(Math.Max(1, width), int.MaxValue), Flags).Height;

    /// <summary>The width the text needs on one line, for a link that should not be clickable beyond its text.</summary>
    public int NaturalWidth => TextRenderer.MeasureText(Text, _font, new Size(int.MaxValue, int.MaxValue),
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + LogicalToDeviceUnits(2);

    protected override void OnPaint(PaintEventArgs e)
    {
        var style = _font.Style | (Strikeout ? FontStyle.Strikeout : 0) | (_open is not null && (_hover || Focused) ? FontStyle.Underline : 0);
        using var font = new Font(_font, style);
        TextRenderer.DrawText(e.Graphics, Text, font, ClientRectangle, ForeColor, Flags);
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        _open?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_open is null || e.KeyCode != Keys.Space) return;
        e.Handled = true;
        _open();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
