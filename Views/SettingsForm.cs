using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>File > Settings: Run on startup, Minimize to tray when closed.</summary>
internal sealed class SettingsForm : Form
{
    private readonly DarkCheckBox _startup = new() { Text = "Run on startup" };
    private readonly DarkCheckBox _tray = new() { Text = "Minimize to tray when closed" };
    private readonly RoundedButton _save = new();
    private readonly RoundedButton _cancel = new();

    public SettingsForm(bool runOnStartup, bool minimizeToTray)
    {
        Text = "Settings";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(400), Dp(200));

        _startup.Checked = runOnStartup;
        _startup.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _startup.Margin = new Padding(0, 0, 0, Dp(8));

        _tray.Checked = minimizeToTray;
        _tray.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _tray.Margin = new Padding(0, 0, 0, Dp(12));

        var hint = new Label
        {
            Text = "Closing the window with X sends Task Board to the system tray. File > Exit always quits.",
            AutoSize = true,
            MaximumSize = new Size(Dp(360), 0),
            ForeColor = Theme.TextMuted,
            Margin = Padding.Empty
        };

        _save.Text = "Save";
        _save.Primary = true;
        _save.Width = Dp(88);
        _save.Margin = new Padding(Dp(8), 0, 0, 0);
        _save.DialogResult = DialogResult.OK;

        _cancel.Text = "Cancel";
        _cancel.Width = Dp(88);
        _cancel.Margin = Padding.Empty;
        _cancel.DialogResult = DialogResult.Cancel;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, Dp(6), 0, 0)
        };
        buttons.Controls.Add(_save);
        buttons.Controls.Add(_cancel);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(Dp(18)),
            BackColor = Theme.Window
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(_startup, 0, 0);
        root.Controls.Add(_tray, 0, 1);
        root.Controls.Add(hint, 0, 2);
        root.Controls.Add(buttons, 0, 3);
        Controls.Add(root);

        AcceptButton = _save;
        CancelButton = _cancel;
    }

    public bool RunOnStartup => _startup.Checked;
    public bool MinimizeToTray => _tray.Checked;

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
    }
}
