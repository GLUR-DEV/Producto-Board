using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Edits one step: its text, its optional prompt and, on a card with a GitHub repository, its version and kind.</summary>
internal sealed class StepEditorForm : Form
{
    private readonly StepEditorViewModel _step;
    private readonly TextBox _prompt;
    private readonly ComboBox _kind;
    private readonly VerticalScrollPanel _phrases = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    private bool _updating;   // true while the code (not the person) changes the prompt or the tick boxes

    /// <summary>True when the step was deleted on another device, so nothing was saved.</summary>
    public bool WasDeleted { get; private set; }

    /// <param name="promptFirst">Starts in the prompt instead of the text.</param>
    public StepEditorForm(StepEditorViewModel step, bool promptFirst)
    {
        _step = step;
        Text = "Edit step";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(520), Dp(540));

        var text = Box(step.Text, Limits.StepText, "Step");
        text.Dock = DockStyle.Fill;
        _prompt = Box(step.Prompt.ReplaceLineEndings("\r\n"), Limits.Prompt, "Prompt");
        _prompt.Multiline = _prompt.AcceptsReturn = true;
        _prompt.ScrollBars = ScrollBars.Vertical;
        _prompt.Dock = DockStyle.Fill;
        var error = new Label { AutoSize = true, ForeColor = Theme.Error, Margin = new Padding(0, Dp(4), 0, 0) };
        text.TextChanged += (_, _) => { step.Text = text.Text; error.Text = ""; };
        var version = StepFields.Version();
        version.Text = step.Version;
        version.Width = Dp(64);
        version.Margin = new Padding(0, 0, Dp(8), 0);
        version.TextChanged += (_, _) => { step.Version = version.Text; ShowPrompt(); error.Text = step.Error; };
        var kind = _kind = StepFields.Kind();
        kind.Width = Dp(76);
        kind.Margin = new Padding(Dp(8), 0, 0, 0);
        kind.SelectedItem = step.Kind;
        kind.SelectedIndexChanged += (_, _) =>
        {
            if (kind.SelectedItem is StepKind chosen) step.Kind = chosen;
            ShowPrompt();
            error.Text = step.Error;
        };
        version.Visible = kind.Visible = step.HasVersionAndKind;
        var line = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        line.Controls.Add(version, 0, 0);
        line.Controls.Add(text, 1, 0);
        line.Controls.Add(kind, 2, 0);
        _prompt.TextChanged += (_, _) =>
        {
            if (_updating) return;
            error.Text = "";
            step.Prompt = _prompt.Text;
            ShowTicks();
        };
        _phrases.ClientSizeChanged += (_, _) => ArrangePhrases();
        var savePhrase = new RoundedButton { Text = "Save new phrase...", Width = Dp(130), Height = Dp(26), Margin = new Padding(0, Dp(4), 0, 0) };
        savePhrase.Click += (_, _) =>
        {
            using (var dialog = new PhraseEditorForm(step.CreatePhraseEditor())) dialog.ShowDialog(this);
            step.ReloadPhrases();
            savePhrase.Enabled = step.CanSavePhrase;
            BuildPhrases(error);
        };
        savePhrase.Enabled = step.CanSavePhrase;

        var save = new RoundedButton { Text = "Save", Primary = true, Width = Dp(88), Margin = new Padding(Dp(8), 0, 0, 0) };
        save.Click += (_, _) =>
        {
            (step.Text, step.Prompt) = (text.Text, _prompt.Text);
            var result = step.Save();
            error.Text = step.Error;
            if (result == SaveResult.Invalid) { (step.Text.Trim().Length == 0 ? text : version).Focus(); return; }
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

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9, Padding = new Padding(Dp(18)) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 9; row++)
            root.RowStyles.Add(row switch
            {
                3 => new RowStyle(SizeType.Percent, 100),
                5 => new RowStyle(SizeType.Absolute, Dp(108)),
                _ => new RowStyle(SizeType.AutoSize)
            });
        root.Controls.Add(Caption("Step", 0), 0, 0);
        root.Controls.Add(line, 0, 1);
        root.Controls.Add(Caption("Prompt (optional)", Dp(10)), 0, 2);
        root.Controls.Add(_prompt, 0, 3);
        root.Controls.Add(Caption("Phrases to add at the end", Dp(10)), 0, 4);
        root.Controls.Add(_phrases, 0, 5);
        root.Controls.Add(savePhrase, 0, 6);
        root.Controls.Add(error, 0, 7);
        root.Controls.Add(buttons, 0, 8);
        Controls.Add(root);
        AcceptButton = save;
        CancelButton = cancel;
        if (promptFirst) ActiveControl = _prompt;
        BuildPhrases(error);
    }

    // ---- Phrases ------------------------------------------------------------

    private void BuildPhrases(Label error)
    {
        foreach (var old in _phrases.Controls.Cast<Control>().ToList()) old.Dispose();
        foreach (var phrase in _step.Phrases)
        {
            var box = new DarkCheckBox
            {
                Text = phrase.Name, Checked = phrase.IsOn, Tag = phrase, BackColor = Theme.Window,
                AccessibleName = phrase.Name, AccessibleDescription = phrase.Text, AccessibleRole = AccessibleRole.CheckButton
            };
            box.CheckedChanged += (_, _) =>
            {
                if (_updating) return;
                _step.SetPhrase(phrase, box.Checked);
                error.Text = _step.Error;
                ShowPrompt();
            };
            _phrases.Controls.Add(box);
        }
        ArrangePhrases();
    }

    /// <summary>After the prompt was changed for the person.</summary>
    private void ShowPrompt()
    {
        string text = _step.Prompt.ReplaceLineEndings("\r\n");
        if (_prompt.Text == text) return;
        _updating = true;
        try { _prompt.Text = text; }
        finally { _updating = false; }
        _prompt.Select(_prompt.TextLength, 0);
        _prompt.ScrollToCaret(); // so an added phrase is seen
        ShowTicks();
    }

    private void ShowTicks()
    {
        _updating = true;
        try
        {
            foreach (Control control in _phrases.Controls)
                if (control is DarkCheckBox { Tag: PhraseTick phrase } box) box.Checked = phrase.IsOn;
        }
        finally { _updating = false; }
    }

    /// <summary>Two columns.</summary>
    private void ArrangePhrases()
    {
        int width = _phrases.ClientSize.Width / 2, height = Dp(26);
        var origin = _phrases.AutoScrollPosition;
        for (int i = 0; i < _phrases.Controls.Count; i++)
            _phrases.Controls[i].SetBounds(origin.X + i % 2 * width, origin.Y + i / 2 * height, width - Dp(8), height);
        _phrases.AutoScrollMinSize = new Size(0, (_phrases.Controls.Count + 1) / 2 * height);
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
        Theme.ApplyControlTheme(_phrases, "DarkMode_Explorer");
        Theme.ApplyControlTheme(_kind, "DarkMode_CFD");
    }
}
