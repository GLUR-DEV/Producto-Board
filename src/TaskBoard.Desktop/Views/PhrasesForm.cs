using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>File > Settings > Saved phrases: add, edit, move and delete. Every change is saved at once.</summary>
internal sealed class PhrasesForm : Form
{
    private readonly PhrasesViewModel _phrases;
    private readonly VerticalScrollPanel _scroll = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    private readonly RoundedButton _add = new() { Text = "Add phrase", Primary = true };
    private readonly ContextMenuStrip _menu = new() { ShowImageMargin = false, Renderer = new DarkToolStripRenderer() };
    private bool _laying, _pending;

    /// <param name="phrases">Disposed by the caller.</param>
    public PhrasesForm(PhrasesViewModel phrases)
    {
        _phrases = phrases;
        Text = "Saved phrases";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(500), Dp(440));

        var close = new RoundedButton { Text = "Close", Width = Dp(88), DialogResult = DialogResult.Cancel, Margin = new Padding(Dp(8), 0, 0, 0) };
        _add.Width = Dp(100);
        _add.Margin = Padding.Empty;
        _add.Click += (_, _) => Edit(null);
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = Dp(54), FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new Padding(Dp(18), Dp(12), Dp(18), Dp(12)), BackColor = Theme.Chrome
        };
        bar.Controls.Add(close);
        bar.Controls.Add(_add);
        Controls.Add(_scroll);
        Controls.Add(bar);
        CancelButton = close;

        _scroll.ClientSizeChanged += (_, _) => Arrange();
        phrases.PropertyChanged += OnChanged;
        Rebuild();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_pending || !IsHandleCreated) return;
        _pending = true;
        BeginInvoke(() => { _pending = false; Rebuild(); });
    }

    private void Rebuild()
    {
        int scroll = -_scroll.AutoScrollPosition.Y;
        _scroll.SuspendLayout();
        foreach (var old in _scroll.Controls.Cast<Control>().ToList()) old.Dispose();
        Add(new WrapText("Tick these under a prompt to add them to it.", Theme.Body, Theme.TextMuted));
        void AddRow(PhraseRecord phrase)
        {
            var row = new Row(phrase);
            row.More.Click += (_, _) => ShowMenu(phrase, row.More);
            Add(row);
        }
        Add(new WrapText("Set phrases, for the type of a step", Theme.Body, Theme.Accent));
        foreach (var phrase in _phrases.SetItems) AddRow(phrase);
        Add(new WrapText("Your phrases", Theme.Body, Theme.Accent));
        foreach (var phrase in _phrases.Items) AddRow(phrase);
        if (_phrases.Items.Count == 0) Add(new WrapText("No phrases yet.", Theme.Body, Theme.TextDim));
        _add.Enabled = _phrases.CanAdd;
        _scroll.ResumeLayout();
        Arrange();
        _scroll.AutoScrollPosition = new Point(0, scroll);
    }

    private void Add(Control control) => _scroll.Controls.Add(control);

    private void Arrange()
    {
        if (_laying) return;
        _laying = true;
        try
        {
            int pad = Dp(18);
            for (int pass = 0; pass < 3; pass++)
            {
                int client = _scroll.ClientSize.Width, width = Math.Max(Dp(100), client - 2 * pad), y = pad;
                var origin = _scroll.AutoScrollPosition;
                foreach (Control control in _scroll.Controls)
                {
                    if (control is Row row) row.Arrange(width);
                    else if (control is WrapText text) text.Size = new Size(width, text.HeightFor(width));
                    control.Location = new Point(pad + origin.X, y + origin.Y);
                    y += control.Height + Dp(14);
                }
                _scroll.AutoScrollMinSize = new Size(0, y);
                if (_scroll.ClientSize.Width == client) break;
            }
        }
        finally { _laying = false; }
    }

    private void ShowMenu(PhraseRecord phrase, Control under)
    {
        int at = _phrases.Items.ToList().FindIndex(p => p.Id == phrase.Id);
        _menu.Items.Clear();
        _menu.Items.Add("&Edit...", null, (_, _) => Edit(phrase));
        if (Phrases.KindOf(phrase.Id) != StepKind.None)
        {
            _menu.Items.Add("&Restore original", null, (_, _) =>
            {
                if (MessageBox.Show(this, $"Give \"{phrase.Name}\" its original wording? Prompts that already contain yours keep it.", "Restore phrase",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    _phrases.Restore(phrase.Id);
            }).Enabled = PhrasesViewModel.CanRestore(phrase);
            _menu.Show(under, new Point(0, under.Height));
            return;
        }
        _menu.Items.Add("Move &up", null, (_, _) => _phrases.Move(phrase.Id, up: true)).Enabled = at > 0;
        _menu.Items.Add("Move &down", null, (_, _) => _phrases.Move(phrase.Id, up: false)).Enabled = at < _phrases.Items.Count - 1;
        _menu.Items.Add("&Delete", null, (_, _) =>
        {
            if (MessageBox.Show(this, $"Delete \"{phrase.Name}\"? Prompts that already contain it keep it.", "Delete phrase",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                _phrases.Remove(phrase.Id);
        });
        _menu.Show(under, new Point(0, under.Height));
    }

    private void Edit(PhraseRecord? phrase)
    {
        using var dialog = new PhraseEditorForm(_phrases.CreateEditor(phrase));
        dialog.ShowDialog(this);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_scroll, "DarkMode_Explorer");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _phrases.PropertyChanged -= OnChanged;
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class Row : Control
    {
        private readonly WrapText _name, _text;
        public RoundedButton More { get; }

        public Row(PhraseRecord phrase)
        {
            BackColor = Theme.Window;
            _name = new WrapText(phrase.Name + (phrase.OnByDefault ? "  (on by default)" : ""), Theme.CardTitle, Theme.Text);
            _text = new WrapText(phrase.Text, Theme.Body, Theme.TextMuted);
            More = new RoundedButton
            {
                Text = "...", BackColor = Theme.Window, AccessibleName = $"Actions for {phrase.Name}", AccessibleRole = AccessibleRole.PushButton
            };
            Controls.AddRange([_name, _text, More]);
        }

        public void Arrange(int width)
        {
            int Dp(int value) => LogicalToDeviceUnits(value);
            int text = width - Dp(38);
            _name.SetBounds(0, 0, text, _name.HeightFor(text));
            _text.SetBounds(0, _name.Height + Dp(2), text, _text.HeightFor(text));
            More.SetBounds(width - Dp(30), 0, Dp(30), Dp(24));
            Size = new Size(width, Math.Max(More.Height, _text.Bottom));
        }
    }
}

/// <summary>Adds or edits one saved phrase.</summary>
internal sealed class PhraseEditorForm : Form
{
    public PhraseEditorForm(PhraseEditorViewModel phrase)
    {
        Text = phrase.Heading;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(440), Dp(290));

        TextBox Box(string text, int max, string name) => new()
        {
            Text = text, MaxLength = max, AccessibleName = name, Dock = DockStyle.Fill, Margin = Padding.Empty,
            BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle
        };
        Label Caption(string text, int top) =>
            new() { Text = text, AutoSize = true, ForeColor = Theme.TextMuted, Margin = new Padding(0, top, 0, Dp(4)) };

        var name = Box(phrase.Name, Limits.PhraseName, "Name");
        var text = Box(phrase.Text, Limits.PhraseText, "Phrase");
        text.Multiline = true; // it wraps, but Enter saves: a phrase is one line in the prompt
        var on = new DarkCheckBox
        {
            Text = "On by default when a prompt is added", Checked = phrase.OnByDefault, Dock = DockStyle.Fill, Margin = new Padding(0, Dp(10), 0, 0)
        };
        var error = new Label { AutoSize = true, ForeColor = Theme.Error, Margin = new Padding(0, Dp(4), 0, 0) };
        name.TextChanged += (_, _) => error.Text = "";
        text.TextChanged += (_, _) => error.Text = "";

        var save = new RoundedButton { Text = "Save", Primary = true, Width = Dp(88), Margin = new Padding(Dp(8), 0, 0, 0) };
        save.Click += (_, _) =>
        {
            (phrase.Name, phrase.Text, phrase.OnByDefault) = (name.Text, text.Text, on.Checked);
            var result = phrase.Save();
            error.Text = phrase.Error;
            if (result == SaveResult.Invalid) return;
            if (result == SaveResult.DeletedElsewhere)
                MessageBox.Show(this, "This phrase was deleted on another device, so nothing was saved.", "Task Board");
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

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(Dp(18)) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 7; row++)
            root.RowStyles.Add(row == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        if (!phrase.IsSet)
        {
            root.Controls.Add(Caption("Name", 0), 0, 0);
            root.Controls.Add(name, 0, 1);
        }
        root.Controls.Add(Caption("Phrase, added as one line to the prompt", phrase.IsSet ? 0 : Dp(10)), 0, 2);
        root.Controls.Add(text, 0, 3);
        if (!phrase.IsSet) root.Controls.Add(on, 0, 4);
        root.Controls.Add(error, 0, 5);
        root.Controls.Add(buttons, 0, 6);
        Controls.Add(root);
        AcceptButton = save;
        CancelButton = cancel;
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
    }
}
