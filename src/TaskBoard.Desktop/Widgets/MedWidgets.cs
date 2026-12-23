using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;
using TaskBoard.Core;

namespace TaskBoard.Widgets;

/// <summary>Draws the coloured shape of a medication, the same one as on the phone.</summary>
internal static class MedIcon
{
    private static readonly Dictionary<MedShape, GraphicsPath> Paths = [];

    public static Color Color(int color) => ColorTranslator.FromHtml(MedLook.Hex(color));

    public static void Draw(Graphics g, Rectangle bounds, int color, MedShape shape)
    {
        if (!Paths.TryGetValue(shape, out var path)) Paths[shape] = path = Parse(MedLook.Path(shape));
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(bounds.X, bounds.Y);
        g.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);
        using (var brush = new SolidBrush(Color(color))) g.FillPath(brush, path);
        g.Restore(state);
    }

    /// <summary>Reads the few path commands that <see cref="MedLook.Path"/> uses: M, L, C and Z, all absolute.</summary>
    private static GraphicsPath Parse(string text)
    {
        var path = new GraphicsPath(FillMode.Alternate);
        var at = PointF.Empty;
        foreach (string part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Aggregate(new List<string>(), (all, word) =>
                 {
                     if (char.IsLetter(word[0])) all.Add(word);
                     else all[^1] += " " + word;
                     return all;
                 }))
        {
            var points = part[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(','))
                .Select(p => new PointF(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture))).ToArray();
            switch (part[0])
            {
                case 'M': path.StartFigure(); break;
                case 'L': path.AddLine(at, points[0]); break;
                case 'C': path.AddBezier(at, points[0], points[1], points[2]); break;
                case 'Z': path.CloseFigure(); break;
                default: throw new FormatException($"Unknown path command {part[0]}.");
            }
            if (points.Length > 0) at = points[^1];
        }
        return path;
    }
}

/// <summary>A dose or a medication: its shape, a few lines of text, and buttons. A click or Enter opens it.</summary>
internal sealed class MedRowControl : Control
{
    private readonly int _color;
    private readonly MedShape _shape;
    private readonly List<WrapText> _lines = [];
    private readonly List<RoundedButton> _buttons = [];
    private WrapText? _state;

    public event Action? Opened;
    /// <summary>The menu was asked for, at this place on the screen.</summary>
    public event Action<Point>? MenuRequested;

    public MedRowControl(int color, MedShape shape, string accessibleName)
    {
        (_color, _shape) = (color, shape);
        SetStyle(Gfx.PaintStyles | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Theme.Window;
        Cursor = Cursors.Hand;
        AccessibleName = accessibleName;
        AccessibleRole = AccessibleRole.PushButton;
        Follow(this);
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    /// <summary>The texts lie on top of the row, so a click on them counts as one on the row.</summary>
    private void Follow(Control control)
    {
        control.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) { Focus(); Opened?.Invoke(); }
            else if (e.Button == MouseButtons.Right) MenuRequested?.Invoke(control.PointToScreen(e.Location));
        };
    }

    private WrapText NewText(string text, Font font, Color color)
    {
        var line = new WrapText(text, font, color) { BackColor = Theme.Card, Cursor = Cursors.Hand };
        Follow(line);
        Controls.Add(line);
        return line;
    }

    public void AddLine(string text, Font font, Color color)
    {
        if (text.Length > 0) _lines.Add(NewText(text, font, color));
    }

    /// <summary>Short text at the top right.</summary>
    public void SetState(string text, Color color)
    {
        if (text.Length > 0) _state = NewText(text, Theme.Body, color);
    }

    public void AddButton(string text, string accessibleName, bool primary, Action click)
    {
        var button = new RoundedButton
        {
            Text = text, Primary = primary, BackColor = Theme.Card, AccessibleName = accessibleName, AccessibleRole = AccessibleRole.PushButton
        };
        button.Click += (_, _) => click();
        _buttons.Add(button);
        Controls.Add(button);
    }

    public void AddMenuButton(string accessibleName)
    {
        AddButton("...", accessibleName, false, () => { });
        var button = _buttons[^1];
        button.Click += (_, _) => MenuRequested?.Invoke(button.PointToScreen(new Point(0, button.Height)));
    }

    /// <summary>Places everything for this width and sets the height to fit.</summary>
    public void Arrange(int width)
    {
        int pad = Dp(12), gap = Dp(8), left = pad + Dp(24) + Dp(12), right = width - pad;
        int ButtonWidth(RoundedButton b) => b.Text == "..." ? Dp(30) : Dp(64);
        int buttons = _buttons.Sum(ButtonWidth) + Math.Max(0, _buttons.Count - 1) * gap;
        int state = _state is null ? 0 : Math.Min(_state.NaturalWidth, (right - left) / 2);

        int rightY = pad;
        if (_state is not null)
        {
            _state.SetBounds(right - state, pad, state, _state.HeightFor(state));
            rightY += _state.Height + (_buttons.Count > 0 ? Dp(6) : 0);
        }
        int x = right - buttons;
        foreach (var button in _buttons)
        {
            button.SetBounds(x, rightY, ButtonWidth(button), Dp(26));
            x += button.Width + gap;
        }
        if (_buttons.Count > 0) rightY += Dp(26);

        int y = pad, textWidth = Math.Max(Dp(60), right - Math.Max(buttons, state) - gap - left);
        foreach (var line in _lines)
        {
            line.SetBounds(left, y, textWidth, line.HeightFor(textWidth));
            y += line.Height + Dp(2);
        }
        Size = new Size(width, Math.Max(Math.Max(y - Dp(2), rightY), pad + Dp(24)) + pad);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space) Opened?.Invoke();
        else if (e.KeyCode == Keys.Apps || e is { KeyCode: Keys.F10, Shift: true }) MenuRequested?.Invoke(PointToScreen(new Point(Dp(48), Height / 2)));
        else return;
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Gfx.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), Dp(9)))
        using (var brush = new SolidBrush(Theme.Card))
        using (var pen = new Pen(Focused ? Theme.Accent : Theme.CardBorder))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        MedIcon.Draw(g, new Rectangle(Dp(12), Dp(12), Dp(24), Dp(24)), _color, _shape);
    }
}

/// <summary>Takes a time as text, such as "8:30 pm" or "20:30". It starts empty, and one that could be morning or evening is not accepted.</summary>
internal sealed class TimeBox : TextBox
{
    public const string Unclear = "Type the time with am or pm, such as 8:30 pm.";

    public TimeBox(TimeSpan? value, string accessibleName)
    {
        BackColor = Theme.Field;
        ForeColor = Theme.Text;
        BorderStyle = BorderStyle.FixedSingle;
        PlaceholderText = "Time, am or pm";
        MaxLength = 10;
        AccessibleName = accessibleName;
        Value = value;
        if (value is { } time) Text = MedText.Time(TimeOnly.FromTimeSpan(time));
    }

    /// <summary>Null when it is empty or unclear.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TimeSpan? Value { get; private set; }

    /// <summary>Something is typed that is not a clear time.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsUnclear => Value is null && Text.Trim().Length > 0;

    public event Action? ValueChanged;

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        ForeColor = Theme.Text;
        TimeSpan? value = MedText.TryTime(Text, out var time) ? time.ToTimeSpan() : null;
        if (value == Value) return;
        Value = value;
        ValueChanged?.Invoke();
    }

    /// <summary>Shows how it was understood.</summary>
    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        if (Value is { } value) Text = MedText.Time(TimeOnly.FromTimeSpan(value));
        else if (IsUnclear) ForeColor = Theme.Error;
    }
}

/// <summary>One colour or shape to choose.</summary>
internal sealed class LookButton : Control
{
    private readonly Action<Graphics, Rectangle> _draw;
    private bool _chosen;

    public LookButton(string name, Action<Graphics, Rectangle> draw)
    {
        _draw = draw;
        SetStyle(Gfx.PaintStyles | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        BackColor = Theme.Window;
        AccessibleName = name;
        AccessibleRole = AccessibleRole.RadioButton;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Chosen
    {
        get => _chosen;
        set
        {
            _chosen = value;
            AccessibleDescription = value ? "Chosen" : "";
            Invalidate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode != Keys.Space) return;
        e.Handled = true;
        OnClick(EventArgs.Empty);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int side = Math.Min(Width, Height) - 1, inset = LogicalToDeviceUnits(6);
        var box = new Rectangle((Width - side) / 2, (Height - side) / 2, side, side);
        if (_chosen || Focused)
            using (var path = Gfx.RoundRect(box, LogicalToDeviceUnits(7)))
            using (var pen = new Pen(_chosen ? Color.White : Theme.Accent, _chosen ? LogicalToDeviceUnits(2) : 1) { Alignment = PenAlignment.Inset })
                g.DrawPath(pen, path);
        _draw(g, Rectangle.Inflate(box, -inset, -inset));
    }
}

/// <summary>The title of a part of a form that opens and closes. Closed, it still says what is set inside.</summary>
internal sealed class FoldHeader : Control
{
    private readonly string _title;
    private readonly Control _content;
    private string _summary = "";

    public FoldHeader(string title, Control content)
    {
        (_title, _content) = (title, content);
        SetStyle(Gfx.PaintStyles | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        BackColor = Theme.Window;
        Height = LogicalToDeviceUnits(32);
        AccessibleRole = AccessibleRole.OutlineButton;
        content.Visible = false;
        ShowState();
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Summary
    {
        get => _summary;
        set
        {
            _summary = value.ReplaceLineEndings(" ");
            ShowState();
        }
    }

    private bool _open;

    private void ShowState()
    {
        AccessibleName = $"{_title}, {_summary}";
        AccessibleDescription = _open ? "Open" : "Closed";
        Invalidate();
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Focus();
        _content.Visible = _open = !_open;
        ShowState();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode != Keys.Space) return;
        e.Handled = true;
        OnClick(EventArgs.Empty);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int pad = LogicalToDeviceUnits(10), arrow = LogicalToDeviceUnits(4);
        using (var path = Gfx.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(6)))
        using (var brush = new SolidBrush(Theme.Column))
        using (var pen = new Pen(Focused ? Theme.Accent : Theme.ColumnBorder))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        float x = pad + arrow, y = Height / 2f;
        using (var brush = new SolidBrush(Theme.TextMuted))
            g.FillPolygon(brush, _open
                ? [new PointF(x - arrow, y - arrow / 2f), new PointF(x + arrow, y - arrow / 2f), new PointF(x, y + arrow / 2f + 1)]
                : new[] { new PointF(x - arrow / 2f, y - arrow), new PointF(x + arrow / 2f + 1, y), new PointF(x - arrow / 2f, y + arrow) });
        int left = pad + 3 * arrow, title = TextRenderer.MeasureText(g, _title, Theme.Body, Size.Empty, flags).Width;
        TextRenderer.DrawText(g, _title, Theme.Body, new Rectangle(left, 0, title, Height), Theme.Text, flags);
        int from = left + title + pad;
        TextRenderer.DrawText(g, _summary, Theme.Body, new Rectangle(from, 0, Math.Max(0, Width - pad - from), Height), Theme.TextMuted,
            flags | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Questions with more to choose from than yes and no.</summary>
internal static class Ask
{
    /// <summary>The place of the chosen option, or -1 for Cancel.</summary>
    public static int Choose(IWin32Window owner, string heading, string text, params string[] options)
    {
        var buttons = options.Select(o => new TaskDialogCommandLinkButton(o)).ToArray();
        var page = new TaskDialogPage
        {
            Caption = "Task Board", Heading = heading, Text = text, AllowCancel = true, DefaultButton = TaskDialogButton.Cancel
        };
        foreach (var button in buttons) page.Buttons.Add(button);
        page.Buttons.Add(TaskDialogButton.Cancel);
        return Array.IndexOf(buttons, TaskDialog.ShowDialog(owner, page));
    }
}
