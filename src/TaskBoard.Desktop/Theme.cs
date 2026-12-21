using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using TaskBoard.Models;

namespace TaskBoard;

/// <summary>Colors and fonts taken from the dark blue mockup.</summary>
internal static class Theme
{
    private static Color C(string hex) => ColorTranslator.FromHtml(hex);

    // Surfaces
    public static readonly Color Window = C("#0F172A");
    public static readonly Color Chrome = C("#0B1220");        // title bar / status bar
    public static readonly Color Menu = C("#111C33");
    public static readonly Color MenuHover = C("#1F2F52");
    public static readonly Color Line = C("#22314F");
    public static readonly Color Column = C("#15203A");
    public static readonly Color ColumnBorder = C("#243557");
    public static readonly Color Card = C("#1C2B4D");
    public static readonly Color CardHover = C("#223460");
    public static readonly Color CardGhost = C("#17233F");     // card being dragged
    public static readonly Color CardBorder = C("#2D4170");
    public static readonly Color Field = C("#0D1730");

    // Text
    public static readonly Color Text = C("#E2E8F0");
    public static readonly Color TextSoft = C("#CBD5E1");
    public static readonly Color TextMuted = C("#A5B4D4");
    public static readonly Color TextDim = C("#9FB3D9");
    public static readonly Color TextDisabled = C("#5E6E91");
    public static readonly Color Error = C("#F26B6B");

    // Accents
    public static readonly Color Accent = C("#3B82F6");
    public static readonly Color AccentHover = C("#5393F7");
    public static readonly Color Grip = C("#6F86B8");
    public static readonly Color DropBorder = C("#4A6BB0");
    public static readonly Color DropText = C("#7D98CF");
    public static readonly Color ButtonFill = C("#1A2747");
    public static readonly Color ButtonHover = C("#22335A");

    // Priority labels
    private static readonly Color HighFill = C("#C9463D");
    private static readonly Color MediumFill = C("#D9A21B");
    private static readonly Color LowFill = C("#3A9A68");
    private static readonly Color MediumText = C("#2A2000");

    public static Color PriorityFill(Priority priority) => priority switch
    {
        Priority.High => HighFill,
        Priority.Medium => MediumFill,
        _ => LowFill
    };

    public static Color PriorityText(Priority priority) =>
        priority == Priority.Medium ? MediumText : Color.White;

    // Fonts (shared for the lifetime of the app)
    public static readonly Font Body = new("Segoe UI", 9f);
    public static readonly Font BodyUnderline = new("Segoe UI", 9f, FontStyle.Underline);
    public static readonly Font CardTitle = new("Segoe UI Semibold", 9f);
    public static readonly Font Header = new("Segoe UI Semibold", 9f);
    public static readonly Font Small = new("Segoe UI", 8f);

    // ---- Native helpers (dark title bar, dark scrollbars) -------------------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? subAppName, string? subIdList);

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    /// <summary>Dark caption bar; on Windows 11 the caption also takes the chrome color.</summary>
    public static void ApplyDarkTitleBar(IntPtr handle)
    {
        try
        {
            int on = 1;
            DwmSetWindowAttribute(handle, 20, ref on, sizeof(int));          // immersive dark mode
            int caption = ColorRef(Chrome);
            DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));     // caption color (Win 11)
            int text = ColorRef(Text);
            DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));        // caption text (Win 11)
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older Windows: keep the default title bar.
        }
    }

    /// <summary>Gives scrollbars / combo boxes a dark look on Windows 10 1809+ and Windows 11.</summary>
    public static void ApplyControlTheme(Control control, string themeName)
    {
        try
        {
            SetWindowTheme(control.Handle, themeName, null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }
}

internal static class Gfx
{
    public const ControlStyles PaintStyles =
        ControlStyles.UserPaint |
        ControlStyles.AllPaintingInWmPaint |
        ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.ResizeRedraw;

    public static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }

        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
