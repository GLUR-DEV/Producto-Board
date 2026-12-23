using TaskBoard.Core;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Asks which VS Code window gets a prompt, when several fit the project folder equally well.</summary>
internal sealed class WindowPickerForm : Form
{
    private readonly ListBox _list = new();

    public CodeWindow? Picked => _list.SelectedIndex >= 0 ? _windows[_list.SelectedIndex] : null;
    private readonly IReadOnlyList<CodeWindow> _windows;

    public WindowPickerForm(string cardTitle, IReadOnlyList<CodeWindow> windows)
    {
        _windows = windows;
        Text = "Which window?";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(480), Dp(270));

        var intro = new WrapText($"More than one open Visual Studio Code window fits \"{cardTitle}\". Which one gets the prompt?",
            Theme.Body, Theme.TextMuted) { Dock = DockStyle.Fill, Margin = Padding.Empty };
        _list.Items.AddRange(windows.Select(w => (object)w.Open).ToArray());
        _list.SelectedIndex = 0;
        _list.Dock = DockStyle.Fill;
        _list.Margin = new Padding(0, Dp(8), 0, 0);
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.BackColor = Theme.Field;
        _list.ForeColor = Theme.Text;
        _list.IntegralHeight = false;
        _list.HorizontalScrollbar = true;
        _list.AccessibleName = "Open windows";
        _list.DoubleClick += (_, _) => { if (Picked is not null) DialogResult = DialogResult.OK; };
        var hint = new WrapText("Task Board remembers this for the card until it restarts.", Theme.Small, Theme.TextDim)
            { Dock = DockStyle.Fill, Margin = new Padding(0, Dp(6), 0, 0) };

        var use = new RoundedButton { Text = "Use", Primary = true, Width = Dp(88), Margin = new Padding(Dp(8), 0, 0, 0), DialogResult = DialogResult.OK };
        var cancel = new RoundedButton { Text = "Cancel", Width = Dp(88), Margin = Padding.Empty, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.Add(use);
        buttons.Controls.Add(cancel);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(Dp(18)) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dp(38)));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dp(32)));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Dp(32)));
        root.Controls.Add(intro, 0, 0);
        root.Controls.Add(_list, 0, 1);
        root.Controls.Add(hint, 0, 2);
        root.Controls.Add(buttons, 0, 3);
        Controls.Add(root);
        ActiveControl = _list;
        AcceptButton = use;
        CancelButton = cancel;
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_list, "DarkMode_Explorer");
    }
}
