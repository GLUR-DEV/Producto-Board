using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Edits one step: its text and its optional prompt.</summary>
internal sealed class StepEditorForm : Form
{
    private readonly TextBox _prompt;

    /// <summary>True when the step was deleted on another device, so nothing was saved.</summary>
    public bool WasDeleted { get; private set; }

    /// <param name="promptFirst">Starts in the prompt instead of the text.</param>
    public StepEditorForm(StepEditorViewModel step, bool promptFirst)
    {
        Text = "Edit step";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(520), Dp(400));

        var text = Box(step.Text, Limits.StepText, "Step");
        text.Dock = DockStyle.Fill;
        _prompt = Box(step.Prompt.ReplaceLineEndings("\r\n"), Limits.Prompt, "Prompt");
        _prompt.Multiline = _prompt.AcceptsReturn = true;
        _prompt.ScrollBars = ScrollBars.Vertical;
        _prompt.Dock = DockStyle.Fill;
        var error = new Label { AutoSize = true, ForeColor = Theme.Error, Margin = new Padding(0, Dp(4), 0, 0) };
        text.TextChanged += (_, _) => error.Text = "";

        var save = new RoundedButton { Text = "Save", Primary = true, Width = Dp(88), Margin = new Padding(Dp(8), 0, 0, 0) };
        save.Click += (_, _) =>
        {
            (step.Text, step.Prompt) = (text.Text, _prompt.Text);
            var result = step.Save();
            error.Text = step.Error;
            if (result == SaveResult.Invalid) { text.Focus(); return; }
            WasDeleted = result == SaveResult.DeletedElsewhere;
            DialogResult = DialogResult.OK;
        };
        var cancel = new RoundedButton { Text = "Cancel", Width = Dp(88), Margin = Padding.Empty, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Margin = new Padding(0, Dp(8), 0, 0)
        };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(Dp(18)) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 6; row++)
            root.RowStyles.Add(row == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        root.Controls.Add(Caption("Step", 0), 0, 0);
        root.Controls.Add(text, 0, 1);
        root.Controls.Add(Caption("Prompt (optional)", Dp(10)), 0, 2);
        root.Controls.Add(_prompt, 0, 3);
        root.Controls.Add(error, 0, 4);
        root.Controls.Add(buttons, 0, 5);
        Controls.Add(root);
        AcceptButton = save;
        CancelButton = cancel;
        if (promptFirst) ActiveControl = _prompt;
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    private Label Caption(string text, int top) =>
        new() { Text = text, AutoSize = true, ForeColor = Theme.TextMuted, Margin = new Padding(0, top, 0, Dp(4)) };

    private static TextBox Box(string text, int maxLength, string name) => new()
    {
        Text = text, MaxLength = maxLength, AccessibleName = name, BackColor = Theme.Field, ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle, Margin = Padding.Empty
    };

    /// <summary>Entering a box selects all of it, and then one key would replace a long prompt.</summary>
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (ActiveControl is TextBox box) box.Select(box.TextLength, 0);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_prompt, "DarkMode_Explorer");
    }
}
