using TaskBoard.Core;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>
/// Lists the prompts that a phone asked this PC to run. It shows above other windows but does not take the keyboard,
/// so typing elsewhere cannot press a button. Closing it is the same as Later for all of them.
/// </summary>
internal sealed class PromptQueueForm : Form
{
    private const int WS_EX_TOPMOST = 0x8;

    private readonly VerticalScrollPanel _scroll = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    private List<QueuedPrompt> _items = [];
    private bool _laying;

    public event Action<QueuedPrompt>? Run;
    public event Action<QueuedPrompt>? RunInNewTab;
    public event Action<QueuedPrompt>? Later;
    public event Action<QueuedPrompt>? Dismiss;

    public PromptQueueForm()
    {
        Text = "Prompts from your phone";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Controls.Add(_scroll);
        _scroll.ClientSizeChanged += (_, _) => Arrange();
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>Not the TopMost property, because setting that one activates the window.</summary>
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WS_EX_TOPMOST;
            return parameters;
        }
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    public IReadOnlyList<QueuedPrompt> Items => _items;

    public void SetItems(List<QueuedPrompt> items)
    {
        if (items.SequenceEqual(_items)) return;
        _items = items;
        _scroll.SuspendLayout();
        foreach (var old in _scroll.Controls.Cast<Control>().ToList()) old.Dispose();
        foreach (var item in items) AddItem(item);
        _scroll.ResumeLayout();

        // Bottom right, where notifications appear
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1024, 768);
        ClientSize = new Size(Dp(440), Math.Min(Dp(14) + items.Count * Dp(186), Math.Min(Dp(460), area.Height - Dp(80))));
        Location = new Point(area.Right - Width - Dp(12), area.Bottom - Height - Dp(12));
        Arrange();
    }

    private void AddItem(QueuedPrompt item)
    {
        Add(new WrapText(item.CardTitle, Theme.Small, Theme.TextDim), 2);
        Add(new WrapText(item.StepText, Theme.CardTitle, Theme.Text), 6);
        var prompt = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Field, ForeColor = Theme.TextSoft, Height = Dp(76), AccessibleName = "Prompt",
            Text = item.Prompt.ReplaceLineEndings("\r\n"), TabStop = false
        };
        prompt.HandleCreated += (_, _) => Theme.ApplyControlTheme(prompt, "DarkMode_Explorer");
        Add(prompt, 6);
        Add(new WrapText(item.Folder.Length > 0 ? item.Folder : "No project folder yet. Run asks for one.", Theme.Small, Theme.TextDim), 6);

        var buttons = new FlowLayoutPanel { Height = Dp(30), FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        void Button(string text, Func<Action<QueuedPrompt>?> clicked, bool primary = false)
        {
            var button = new RoundedButton
            {
                Text = text, Primary = primary, Width = Dp(80), Height = Dp(28), Margin = new Padding(Dp(8), 0, 0, 0),
                BackColor = Theme.Window, AccessibleName = $"{text}: {item.StepText}", AccessibleRole = AccessibleRole.PushButton
            };
            // After the click, because the list is rebuilt and this button goes
            button.Click += (_, _) => BeginInvoke(() => clicked()?.Invoke(item));
            if (primary) button.AddNewTabMenu(() => BeginInvoke(() => RunInNewTab?.Invoke(item)));
            buttons.Controls.Add(button);
        }
        Button("Run", () => Run, primary: true);
        Button("Later", () => Later);
        Button("Dismiss", () => Dismiss);
        Add(buttons, 16);
    }

    private void Add(Control control, int after)
    {
        control.Margin = new Padding(0, 0, 0, Dp(after));
        _scroll.Controls.Add(control);
    }

    private void Arrange()
    {
        if (_laying) return;
        _laying = true;
        try
        {
            int pad = Dp(14);
            for (int pass = 0; pass < 3; pass++)
            {
                int client = _scroll.ClientSize.Width, width = Math.Max(Dp(100), client - 2 * pad), y = pad;
                var origin = _scroll.AutoScrollPosition;
                foreach (Control control in _scroll.Controls)
                {
                    control.Bounds = new Rectangle(pad + origin.X, y + origin.Y, width,
                        control is WrapText text ? Math.Min(text.HeightFor(width), Dp(34)) : control.Height);
                    y += control.Height + control.Margin.Bottom;
                }
                _scroll.AutoScrollMinSize = new Size(0, y);
                if (_scroll.ClientSize.Width == client) break;
            }
        }
        finally { _laying = false; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_scroll, "DarkMode_Explorer");
    }
}
