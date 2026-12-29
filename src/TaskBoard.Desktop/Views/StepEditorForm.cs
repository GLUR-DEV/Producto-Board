using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Edits one step: its text, its optional prompt and, on a card with a GitHub repository, its version and kind.</summary>
internal sealed class StepEditorForm : Form
{
    private readonly StepEditorViewModel _step;
    private readonly TextBox _text, _version, _prompt;
    private readonly ComboBox _kind;
    private readonly Label _error;
    private readonly VerticalScrollPanel _phrases = new() { Dock = DockStyle.Fill, BackColor = Theme.Window, Margin = Padding.Empty };
    private readonly Panel _setPhrases = new() { Dock = DockStyle.Fill, BackColor = Theme.Window, Margin = Padding.Empty };
    private bool _updating;   // true while the code (not the person) changes a box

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

        var text = _text = Box(step.Text, Limits.StepText, "Step");
        text.Dock = DockStyle.Fill;
        _prompt = Box(step.Prompt.ReplaceLineEndings("\r\n"), Limits.Prompt, "Prompt");
        _prompt.Multiline = _prompt.AcceptsReturn = true;
        _prompt.ScrollBars = ScrollBars.Vertical;
        _prompt.Dock = DockStyle.Fill;
        var error = _error = new Label { AutoSize = true, ForeColor = Theme.Error, Margin = new Padding(0, Dp(4), 0, 0) };
        text.TextChanged += (_, _) => Change(() => step.Text = text.Text);
        var version = _version = StepFields.Version();
        version.Text = step.Version;
        version.Width = Dp(64);
        version.Margin = new Padding(0, 0, Dp(8), 0);
        version.TextChanged += (_, _) => Change(() => step.Version = version.Text);
        var kind = _kind = StepFields.Kind();
        kind.Width = Dp(76);
        kind.Margin = new Padding(Dp(8), 0, 0, 0);
        kind.SelectedItem = step.Kind;
        kind.SelectedIndexChanged += (_, _) => Change(() =>
        {
            if (kind.SelectedItem is StepKind chosen) step.Kind = chosen;
        });
        version.Visible = kind.Visible = step.HasVersionAndKind;
        var line = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        line.Controls.Add(version, 0, 0);
        line.Controls.Add(text, 1, 0);
        line.Controls.Add(kind, 2, 0);
        _prompt.TextChanged += (_, _) => Change(() => step.Prompt = _prompt.Text);
        _phrases.ClientSizeChanged += (_, _) => ArrangePhrases();
        var savePhrase = new RoundedButton { Text = "Save new phrase...", Width = Dp(130), Height = Dp(26), Margin = new Padding(0, Dp(4), 0, 0) };
        savePhrase.Click += (_, _) =>
        {
            using (var dialog = new PhraseEditorForm(step.CreatePhraseEditor())) dialog.ShowDialog(this);
            step.ReloadPhrases();
            savePhrase.Enabled = step.CanSavePhrase;
            BuildPhrases();
        };
        savePhrase.Enabled = step.CanSavePhrase;

        var save = new RoundedButton { Text = "Save", Primary = true, Width = Dp(88), Margin = new Padding(Dp(8), 0, 0, 0) };
        save.Click += (_, _) =>
        {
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
                5 => new RowStyle(SizeType.Absolute, 3 * RowHeight),
                _ => new RowStyle(SizeType.AutoSize)
            });
        root.Controls.Add(Caption("Step", 0), 0, 0);
        root.Controls.Add(line, 0, 1);
        root.Controls.Add(Caption("Prompt (optional)", Dp(10)), 0, 2);
        root.Controls.Add(_prompt, 0, 3);
        // The set phrases are apart from the person's own: in a narrow column at the right, behind a line
        TableLayoutPanel Columns(Control own, Control set, Color line, bool fill)
        {
            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = !fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            columns.RowStyles.Add(fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, step.HasVersionAndKind ? Dp(21) : 0));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, step.HasVersionAndKind ? Dp(84) : 0));
            columns.Controls.Add(own, 0, 0);
            columns.Controls.Add(new Panel { Size = new Size(1, 1), Dock = DockStyle.Fill, BackColor = line, Margin = new Padding(Dp(10), 0, Dp(10), 0) }, 1, 0);
            columns.Controls.Add(set, 2, 0);
            set.Visible = step.HasVersionAndKind;
            return columns;
        }
        root.Controls.Add(Columns(Caption("Phrases to add at the end", Dp(10)), Caption("Type", Dp(10)), Theme.Window, fill: false), 0, 4);
        root.Controls.Add(Columns(_phrases, _setPhrases, Theme.CardBorder, fill: true), 0, 5);
        root.Controls.Add(savePhrase, 0, 6);
        root.Controls.Add(error, 0, 7);
        root.Controls.Add(buttons, 0, 8);
        Controls.Add(root);
        AcceptButton = save;
        CancelButton = cancel;
        if (promptFirst) ActiveControl = _prompt;
        BuildPhrases();
    }

    // ---- Keeping the boxes in step ------------------------------------------

    /// <summary>Passes on what the person did, then shows what else it changed.</summary>
    /// <param name="toEnd">Shows the end of a changed prompt.</param>
    private void Change(Action change, bool toEnd = false)
    {
        if (_updating) return;
        change();
        ShowStep(toEnd);
    }

    private void ShowStep(bool toEnd)
    {
        _updating = true;
        try
        {
            // The box that the person types in may hold spaces at the ends, or a version that is not complete
            if (_text.Text.Trim() != _step.Text.Trim()) _text.Text = _step.Text;
            if (_version.Text.Trim() != _step.Version.Trim()) _version.Text = _step.Version;
            if (_kind.SelectedItem is not StepKind shown || shown != _step.Kind) _kind.SelectedItem = _step.Kind;
            string prompt = _step.Prompt.ReplaceLineEndings("\r\n");
            if (_prompt.Text != prompt)
            {
                _prompt.Text = prompt;
                _prompt.Select(toEnd ? _prompt.TextLength : 0, 0);
                _prompt.ScrollToCaret(); // so the change is seen
            }
            foreach (var box in _phrases.Controls.OfType<DarkCheckBox>().Concat(_setPhrases.Controls.OfType<DarkCheckBox>()))
                if (box.Tag is PhraseTick phrase) box.Checked = phrase.IsOn;
        }
        finally { _updating = false; }
        _error.Text = _step.Error;
    }

    // ---- Phrases ------------------------------------------------------------

    private int RowHeight => Dp(26);

    private void BuildPhrases()
    {
        Build(_phrases, _step.Phrases);
        Build(_setPhrases, _step.SetPhrases);
        for (int i = 0; i < _setPhrases.Controls.Count; i++) _setPhrases.Controls[i].SetBounds(0, i * RowHeight, Dp(84), RowHeight);
        ArrangePhrases();
    }

    private void Build(Control panel, IEnumerable<PhraseTick> phrases)
    {
        foreach (var old in panel.Controls.Cast<Control>().ToList()) old.Dispose();
        foreach (var phrase in phrases)
        {
            var box = new DarkCheckBox
            {
                Text = phrase.Name, Checked = phrase.IsOn, Tag = phrase, BackColor = Theme.Window,
                AccessibleName = phrase.Name, AccessibleDescription = phrase.Text, AccessibleRole = AccessibleRole.CheckButton
            };
            box.CheckedChanged += (_, _) => Change(() => _step.SetPhrase(phrase, box.Checked), toEnd: phrase.Kind == StepKind.None);
            panel.Controls.Add(box);
        }
    }

    private void ArrangePhrases()
    {
        var origin = _phrases.AutoScrollPosition;
        for (int i = 0; i < _phrases.Controls.Count; i++)
            _phrases.Controls[i].SetBounds(origin.X, origin.Y + i * RowHeight, _phrases.ClientSize.Width, RowHeight);
        _phrases.AutoScrollMinSize = new Size(0, _phrases.Controls.Count * RowHeight);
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
