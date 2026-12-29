using TaskBoard.Models;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>File > Settings > Autorun. Every change counts at once; turning something on asks first.</summary>
internal sealed class AutorunForm : Form
{
    private static readonly (string Name, string Value)[] Models =
        [("Claude Code default", ""), ("Fable", "fable"), ("Opus", "opus"), ("Sonnet", "sonnet"), ("Haiku", "haiku")];

    private readonly ComboBox _model = new();

    /// <param name="changed">Saves the settings and tells the phones.</param>
    public AutorunForm(DesktopSettings settings, Action changed)
    {
        Text = "Autorun";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        var root = new Stack(Dp(18), Dp(424)) { Dock = DockStyle.Fill };
        root.Add(new WrapText("Autorun sends a step's prompt to Claude Code in the background, and tells you when it is done. "
            + "Run keeps working as before: it only fills in the prompt.", Theme.Body, Theme.TextMuted), 14);
        Switch("Autorun on this PC", "Shows an Autorun button beside Run in a step's prompt.", settings.Autorun, false, on => settings.Autorun = on);
        Switch("Autorun prompts from the phone", "Lets your paired phones start prompts here, answer Claude and stop runs.", settings.AutorunPhone, true,
            on => settings.AutorunPhone = on);

        root.Add(new WrapText("Model for every autorun", Theme.Body, Theme.Text), 4, before: 4);
        _model.DropDownStyle = ComboBoxStyle.DropDownList;
        _model.FlatStyle = FlatStyle.Flat;
        (_model.BackColor, _model.ForeColor) = (Theme.Field, Theme.Text);
        _model.AccessibleName = "Model for every autorun";
        _model.Width = Dp(180);
        _model.Items.AddRange(Models.Select(m => (object)m.Name).ToArray());
        _model.SelectedIndex = Math.Max(0, Array.FindIndex(Models, m => m.Value == settings.AutorunModel));
        _model.SelectedIndexChanged += (_, _) =>
        {
            settings.AutorunModel = Models[_model.SelectedIndex].Value;
            changed();
        };
        root.Add(_model, 16);
        var close = new RoundedButton { Text = "Close", Width = Dp(88), DialogResult = DialogResult.Cancel };
        root.Add(close, 0, right: true);
        Controls.Add(root);
        ClientSize = new Size(Dp(460), root.ContentHeight);
        CancelButton = close;

        void Switch(string text, string hint, bool on, bool phone, Action<bool> set)
        {
            var box = new DarkCheckBox { Text = text, Checked = on, Width = Dp(424), AccessibleName = text, AccessibleRole = AccessibleRole.CheckButton };
            box.CheckedChanged += (_, _) =>
            {
                if (box.Checked)
                {
                    using var warning = new AutorunWarningForm(phone);
                    if (warning.ShowDialog(this) != DialogResult.OK) { box.Checked = false; return; }
                }
                set(box.Checked);
                changed();
            };
            root.Add(box, 0);
            root.Add(new WrapText(hint, Theme.Small, Theme.TextDim), 10, indent: Dp(26));
        }
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_model, "DarkMode_CFD");
    }
}

/// <summary>What Claude may do on its own. "Turn on" only works once "I understand" is ticked.</summary>
internal sealed class AutorunWarningForm : Form
{
    public AutorunWarningForm(bool phone)
    {
        Text = phone ? "Autorun prompts from the phone" : "Autorun on this PC";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        var root = new Stack(Dp(18), Dp(444)) { Dock = DockStyle.Fill };
        root.Add(new WrapText("Claude will work without anyone checking what it does", Theme.Header, Theme.Text), 10);
        List<string> points =
        [
            "Code steps, and steps without a type: Claude can change, move and delete files in the project folder without asking.",
            "Scope and Audit steps: Claude gets no tools for editing files, unless you allow edits in an answer.",
            "Every step: Claude runs the commands that your Claude Code settings allow. Other commands are refused.",
            "Nothing is committed or undone for you. Commit your own work first, so you can go back.",
            "Runs count towards the limits of your Claude plan."
        ];
        if (phone) points.Insert(0, "Anyone who can use your unlocked, paired phone can start prompts on this PC, also while you are away.");
        foreach (string point in points) root.Add(new WrapText("•  " + point, Theme.Body, Theme.TextSoft), 8);

        var turnOn = new RoundedButton { Text = "Turn on", Primary = true, Width = Dp(88), Enabled = false, DialogResult = DialogResult.OK };
        var understand = new DarkCheckBox
        {
            Text = "I understand", Width = Dp(200), AccessibleName = "I understand", AccessibleRole = AccessibleRole.CheckButton
        };
        understand.CheckedChanged += (_, _) => { turnOn.Enabled = understand.Checked; turnOn.Invalidate(); };
        root.Add(understand, 12, before: 6);
        var cancel = new RoundedButton { Text = "Cancel", Width = Dp(88), DialogResult = DialogResult.Cancel };
        var buttons = new Panel { Width = Dp(184), Height = Dp(30) };
        cancel.Left = 0;
        turnOn.Left = Dp(96);
        buttons.Controls.AddRange([cancel, turnOn]);
        root.Add(buttons, 0, right: true);
        Controls.Add(root);
        CancelButton = cancel;
        ClientSize = new Size(Dp(480), root.ContentHeight);
        ActiveControl = understand;
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
    }
}

/// <summary>Puts controls under each other at a fixed width.</summary>
internal sealed class Stack : Panel
{
    private readonly int _pad, _width;
    private int _y;

    public Stack(int pad, int width) => (_pad, _width, _y) = (pad, width, pad);

    public int ContentHeight => _y + _pad;

    public void Add(Control control, int after, int before = 0, int indent = 0, bool right = false)
    {
        _y += LogicalToDeviceUnits(before);
        if (control is WrapText text) text.Size = new Size(_width - indent, text.HeightFor(_width - indent));
        control.Location = new Point(right ? _pad + _width - control.Width : _pad + indent, _y);
        Controls.Add(control);
        _y += control.Height + LogicalToDeviceUnits(after);
    }
}
