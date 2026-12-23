using System.Runtime.InteropServices;

namespace TaskBoard.Widgets;

/// <summary>Scrolls vertically only: it never shows a horizontal scrollbar.</summary>
internal sealed class VerticalScrollPanel : Panel
{
    private const int WM_NCCALCSIZE = 0x0083;
    private const int SB_HORZ = 0;

    [DllImport("user32.dll")]
    private static extern bool ShowScrollBar(IntPtr hWnd, int bar, bool show);

    public VerticalScrollPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        AutoScroll = false;
        HorizontalScroll.Enabled = false;
        HorizontalScroll.Visible = false;
        HorizontalScroll.Maximum = 0;
        AutoScroll = true;
    }

    protected override void WndProc(ref Message m)
    {
        // Windows recalculates the scrollbars on this message; keep the horizontal one hidden.
        if (m.Msg == WM_NCCALCSIZE && IsHandleCreated)
            ShowScrollBar(Handle, SB_HORZ, false);
        base.WndProc(ref m);
    }
}
