using System.Drawing.Drawing2D;

namespace TaskBoard.Widgets;

/// <summary>Dark blue look for the menu strip, drop-downs, context menu and status bar.</summary>
internal sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
{
    public DarkToolStripRenderer() : base(new DarkColorTable())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item switch
        {
            { Enabled: false } => Theme.TextDisabled,
            ToolStripStatusLabel => Theme.TextDim,
            _ => Theme.TextSoft
        };
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = (e.Item?.Enabled ?? true) ? Theme.TextSoft : Theme.TextDisabled;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Theme.Line);
        var strip = e.ToolStrip;
        if (strip is ToolStripDropDown)
            e.Graphics.DrawRectangle(pen, 0, 0, strip.Width - 1, strip.Height - 1);
        else if (strip is StatusStrip)
            e.Graphics.DrawLine(pen, 0, 0, strip.Width, 0);
        else
            e.Graphics.DrawLine(pen, 0, strip.Height - 1, strip.Width, strip.Height - 1);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var r = e.ImageRectangle;
        r.Inflate(-2, -2);

        using (var path = Gfx.RoundRect(r, 3))
        using (var brush = new SolidBrush(Theme.Accent))
            g.FillPath(brush, path);

        using var pen = new Pen(Color.White, 1.8f);
        g.DrawLines(pen, new[]
        {
            new PointF(r.Left + r.Width * 0.25f, r.Top + r.Height * 0.52f),
            new PointF(r.Left + r.Width * 0.43f, r.Top + r.Height * 0.70f),
            new PointF(r.Left + r.Width * 0.76f, r.Top + r.Height * 0.30f)
        });
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public DarkColorTable()
        {
            UseSystemColors = false;
        }

        public override Color MenuStripGradientBegin => Theme.Menu;
        public override Color MenuStripGradientEnd => Theme.Menu;
        public override Color StatusStripGradientBegin => Theme.Chrome;
        public override Color StatusStripGradientEnd => Theme.Chrome;
        public override Color ToolStripDropDownBackground => Theme.Menu;
        public override Color ImageMarginGradientBegin => Theme.Menu;
        public override Color ImageMarginGradientMiddle => Theme.Menu;
        public override Color ImageMarginGradientEnd => Theme.Menu;
        public override Color MenuBorder => Theme.Line;
        public override Color MenuItemBorder => Theme.MenuHover;
        public override Color MenuItemSelected => Theme.MenuHover;
        public override Color MenuItemSelectedGradientBegin => Theme.MenuHover;
        public override Color MenuItemSelectedGradientEnd => Theme.MenuHover;
        public override Color MenuItemPressedGradientBegin => Theme.MenuHover;
        public override Color MenuItemPressedGradientMiddle => Theme.MenuHover;
        public override Color MenuItemPressedGradientEnd => Theme.MenuHover;
        public override Color SeparatorDark => Theme.Line;
        public override Color SeparatorLight => Theme.Line;
        public override Color CheckBackground => Theme.Accent;
        public override Color CheckSelectedBackground => Theme.Accent;
        public override Color CheckPressedBackground => Theme.Accent;
    }
}

/// <summary>A SplitContainer that draws a slim rounded bar instead of the default splitter.</summary>
internal sealed class SplitterHost : SplitContainer
{
    public SplitterHost()
    {
        DoubleBuffered = true;
        BackColor = Theme.Window;
        Panel1.BackColor = Theme.Window;
        Panel2.BackColor = Theme.Window;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var s = SplitterRectangle;
        int inset = LogicalToDeviceUnits(14);
        int width = Math.Min(LogicalToDeviceUnits(4), s.Width);
        var bar = new Rectangle(s.X + (s.Width - width) / 2, s.Y + inset, width, Math.Max(0, s.Height - 2 * inset));
        if (bar.Height <= 0) return;

        using var path = Gfx.RoundRect(bar, width / 2);
        using var brush = new SolidBrush(Theme.Line);
        g.FillPath(brush, path);
    }
}
