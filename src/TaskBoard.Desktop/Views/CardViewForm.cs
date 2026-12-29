using TaskBoard.Core.ViewModels;
using TaskBoard.Models;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>
/// Shows a card or daily task and its steps. The card's own fields are read-only here; steps are changed in place
/// and saved at once. Follows changes from other devices while it is open.
/// </summary>
internal sealed class CardViewForm : Form
{
    private readonly CardPageViewModel _card;
    private readonly Action<Action> _guarded;
    private readonly Func<Form, Guid, bool, Task> _run;
    private readonly Action<Form, Guid> _autorun;
    private readonly RepoWatch _repos;
    private readonly VerticalScrollPanel _scroll = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    private readonly TextBox _newStep = new();
    private readonly TextBox _version = StepFields.Version();
    private readonly ComboBox _kind = StepFields.Kind();
    private readonly Label _stepError = new() { AutoSize = true, ForeColor = Theme.Error, Visible = false };
    private readonly TableLayoutPanel _bar;
    private readonly RoundedButton _add = new();
    private readonly ContextMenuStrip _menu = new() { ShowImageMargin = false, Renderer = new DarkToolStripRenderer() };
    private readonly List<StepRowControl> _rows = [];
    private IReadOnlyList<string> _gitLines = [];
    private bool _rebuildPending;
    private bool _dialogOpen;
    private bool _laying;

    // A step that is being dragged
    private readonly System.Windows.Forms.Timer _dragScroll = new() { Interval = 30 };
    private StepRowControl? _dragged;
    private Panel? _dropLine;
    private Guid? _dropBefore;       // null is the end of the list
    private bool _rebuildAfterDrag;

    /// <param name="card">Disposed by the caller.</param>
    /// <param name="guarded">Runs something that shows another dialog, so the board waits with its own work.</param>
    /// <param name="run">Runs the prompt of the step with this id in Claude Code. True asks for a new tab.</param>
    /// <param name="autorun">Runs it in the background.</param>
    /// <param name="repos">The Git info of the card's repository. The board keeps it up to date.</param>
    public CardViewForm(CardPageViewModel card, Action<Action> guarded, Func<Form, Guid, bool, Task> run,
        Action<Form, Guid> autorun, RepoWatch repos)
    {
        (_card, _guarded, _run, _autorun, _repos) = (card, guarded, run, autorun, repos);
        AutoScaleMode = AutoScaleMode.None;
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(560), Dp(560));
        MinimumSize = new Size(Dp(480), Dp(360));

        _newStep.Dock = DockStyle.Fill;
        _newStep.MaxLength = Core.Limits.StepText;
        _newStep.BackColor = Theme.Field;
        _newStep.ForeColor = Theme.Text;
        _newStep.BorderStyle = BorderStyle.FixedSingle;
        _newStep.AccessibleName = "New step";
        _newStep.Margin = new Padding(0, Dp(4), Dp(8), 0);
        _add.Text = "Add step";
        _add.Primary = true;
        _add.Width = Dp(84);
        _add.Margin = Padding.Empty;
        _add.Click += (_, _) => AddStep();
        var close = new RoundedButton
        {
            Text = "Close", Width = Dp(70), Margin = new Padding(Dp(8), 0, 0, 0), DialogResult = DialogResult.Cancel
        };

        _version.Width = Dp(58);
        _kind.Width = Dp(70);
        _version.Margin = new Padding(0, Dp(4), Dp(8), 0);
        _kind.Margin = new Padding(0, Dp(3), Dp(8), 0);
        _version.TextChanged += (_, _) => card.NewVersion = _version.Text;
        _kind.SelectedItem = card.NewKind;
        _kind.SelectedIndexChanged += (_, _) => { if (_kind.SelectedItem is Core.StepKind kind) card.NewKind = kind; };
        _bar = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = Dp(54), ColumnCount = 5, RowCount = 2,
            Padding = new Padding(Dp(18), Dp(12), Dp(18), Dp(12)), BackColor = Theme.Chrome
        };
        for (int i = 0; i < 5; i++) _bar.ColumnStyles.Add(i == 1 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        _bar.RowStyles.Add(new RowStyle(SizeType.Absolute, Dp(30)));
        _bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _bar.Controls.Add(_version, 0, 0);
        _bar.Controls.Add(_newStep, 1, 0);
        _bar.Controls.Add(_kind, 2, 0);
        _bar.Controls.Add(_add, 3, 0);
        _bar.Controls.Add(close, 4, 0);
        _bar.Controls.Add(_stepError, 0, 1);
        _bar.SetColumnSpan(_stepError, 5);
        card.PropertyChanged += OnCardPropertyChanged;

        Controls.Add(_scroll);
        Controls.Add(_bar);
        AcceptButton = _add;
        CancelButton = close;
        ActiveControl = _newStep;

        _scroll.ClientSizeChanged += (_, _) => Arrange();
        _dragScroll.Tick += (_, _) => ScrollWhileDragging();
        _card.Refreshed += OnRefreshed;
        _repos.Changed += OnReposChanged;
        Rebuild();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    // ---- Following the card -------------------------------------------------

    /// <summary>Waits until the current event is over, because rebuilding removes the control that raised it.</summary>
    private void OnRefreshed()
    {
        if (_rebuildPending || !IsHandleCreated) return;
        _rebuildPending = true;
        BeginInvoke(() =>
        {
            _rebuildPending = false;
            if (_dragged is not null) { _rebuildAfterDrag = true; return; } // it would remove the step under the mouse
            if (!CloseIfGone()) Rebuild();
        });
    }

    /// <summary>The Git lines as they are now. Empty for a card without a repository.</summary>
    private IReadOnlyList<string> GitLines()
    {
        string folder = _card.Card.Folder, repo = _card.Card.GitHub;
        if (_repos.Info(folder, repo) is { } info) return info.Lines;
        // A project folder does not have to be a repository, so only a GitHub repository is missed
        if (!Core.GitHubRepo.IsValid(repo.Trim())) return [];
        return [_repos.IsFirstRead(folder, repo) ? "Reading Git info..."
            : "No Git info. Check that Git is installed, that you are online, and that Git can open this repository."];
    }

    private void OnReposChanged()
    {
        if (!GitLines().SequenceEqual(_gitLines)) OnRefreshed();
    }

    /// <summary>With another dialog on top this waits until that one closes.</summary>
    private bool CloseIfGone()
    {
        if (!_card.IsGone) return false;
        if (!_dialogOpen) Close();
        return true;
    }

    /// <summary>Shows another dialog over this one.</summary>
    private void Dialog(Action show)
    {
        _dialogOpen = true;
        try { _guarded(show); }
        finally { _dialogOpen = false; }
        CloseIfGone();
    }

    // ---- Content ------------------------------------------------------------

    private void Rebuild()
    {
        int scroll = -_scroll.AutoScrollPosition.Y;
        var focused = _rows.Find(r => r.ContainsFocus)?.Step.Id;
        int? cursor = _rows.Find(r => r.ContainsFocus)?.AnswerCursor;
        var card = _card.Card;
        var display = _card.Display;
        Text = card.Title;

        _scroll.SuspendLayout();
        foreach (var old in _scroll.Controls.Cast<Control>().ToList()) old.Dispose();
        _rows.Clear();

        if (display.HasCategory) Add(new WrapText(display.CategoryText, Theme.Small, Theme.TextDim), 2);
        Add(new WrapText(card.Title, TitleFont, Theme.Text), 8);
        var priority = Enum.Parse<Priority>(card.Priority.ToString());
        Add(new PillLine(priority, display.DateText, display.IsOverdue), 12);
        if (!string.IsNullOrWhiteSpace(card.Description))
            Add(new WrapText(card.Description.ReplaceLineEndings("\n").Trim(), Theme.Body, Theme.TextSoft), 12);

        foreach (var resource in card.Resources)
        {
            var link = new ResourceLink { Label = resource.Label, Url = resource.Url };
            string url = resource.Url;
            Add(Link(ResourceOpener.DisplayText(link), ResourceOpener.IsValidTarget(url),
                () => LinkActions.OpenResource(this, url)), 4);
        }
        string folder = card.Folder;
        if (folder.Length > 0)
            Add(Link($"Project folder: {folder}", ResourceOpener.IsPath(folder), () => LinkActions.OpenResource(this, folder)), 4);
        string repo = card.GitHub.Trim();
        if (repo.Length > 0)
            Add(Link(repo, Core.GitHubRepo.IsValid(repo), () => LinkActions.OpenRepo(this, repo)), 4);
        _gitLines = GitLines();
        for (int i = 0; i < _gitLines.Count; i++)
            Add(new WrapText(_gitLines[i], Theme.Body, Theme.TextMuted), 4, before: i == 0 ? 6 : 0);

        Add(new Panel { BackColor = Theme.Line, Height = 1 }, 10, before: 10);
        Add(new WrapText(_card.StepsTitle, Theme.CardTitle, Theme.TextMuted), 8);
        if (_card.Steps.Count == 0)
            Add(new WrapText("No steps yet. Add the first one below.", Theme.Body, Theme.TextDim), 8);
        foreach (var step in _card.Steps)
        {
            var row = new StepRowControl(step);
            row.Ticked += done => Tick(step, done);
            row.PromptToggled += () => { step.IsExpanded = !step.IsExpanded; OnRefreshed(); };
            row.EditRequested += () => Edit(step, promptFirst: true);
            row.RunRequested += async newTab => await _run(this, step.Id, newTab);
            row.AutorunRequested += () => _autorun(this, step.Id);
            row.StopRequested += () => _card.StopRun(step.Id);
            row.AnswerSent += () => Send(step);
            row.MenuRequested += under => ShowMenu(step, under);
            row.Grip.Started += () => StartDrag(row);
            row.Grip.Moved += ShowDropLine;
            row.Grip.Ended += EndDrag;
            _rows.Add(row);
            Add(row, 8);
        }

        _version.Visible = _kind.Visible = _card.HasGitHub;
        if (_version.Text != _card.NewVersion) _version.Text = _card.NewVersion;
        _add.Enabled = _newStep.Enabled = _version.Enabled = _kind.Enabled = _card.CanAddStep;
        _newStep.PlaceholderText = _card.CanAddStep ? "Add a step" : $"A {_card.Kind} can have {Core.Limits.Steps} steps";
        _scroll.ResumeLayout();
        Arrange();
        _scroll.AutoScrollPosition = new Point(0, scroll);
        if (focused is not { } id || _rows.Find(r => r.Step.Id == id) is not { } same) return;
        if (cursor is { } at) same.FocusAnswer(at);
        else same.FocusTick();
    }

    private static readonly Font TitleFont = new("Segoe UI Semibold", 12f);

    /// <summary>The gaps around a control are kept in its margin, for Arrange.</summary>
    private void Add(Control control, int after, int before = 0)
    {
        control.Margin = new Padding(0, Dp(before), 0, Dp(after));
        _scroll.Controls.Add(control);
    }

    private static WrapText Link(string text, bool valid, Action open) =>
        new(text, Theme.Body, valid ? Theme.Accent : Theme.TextDim, valid ? open : null);

    /// <summary>Stacks the content. The heights can bring up the scrollbar, which changes the width, so it repeats.</summary>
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
                    if (control == _dropLine) continue;
                    y += control.Margin.Top;
                    if (control is StepRowControl row) row.Arrange(width);
                    else if (control is WrapText text)
                    {
                        int own = text.TabStop ? Math.Min(width, text.NaturalWidth) : width;
                        text.Size = new Size(own, text.HeightFor(own));
                    }
                    else control.Width = width;
                    control.Location = new Point(pad + origin.X, y + origin.Y);
                    y += control.Height + control.Margin.Bottom;
                }
                _scroll.AutoScrollMinSize = new Size(0, y + pad - Dp(8));
                if (_scroll.ClientSize.Width == client) break;
            }
        }
        finally { _laying = false; }
    }

    // ---- Dragging a step ----------------------------------------------------

    private void StartDrag(StepRowControl row)
    {
        _dragged = row;
        row.SetDimmed(true);
        _dropLine = new Panel { BackColor = Theme.Accent, Height = Dp(2), Enabled = false };
        _scroll.Controls.Add(_dropLine);
        _dropLine.BringToFront();
        ShowDropLine();
        _dragScroll.Start();
    }

    private void ShowDropLine()
    {
        if (_dropLine is null || _dragged is null) return;
        int mouse = _scroll.PointToClient(_dragged.Grip.Mouse).Y;
        var next = _rows.Find(r => mouse < r.Top + r.Height / 2);
        _dropBefore = next?.Step.Id;
        int y = next is null ? _rows[^1].Bottom + Dp(3) : next.Top - Dp(5); // in the middle of the gap
        _dropLine.SetBounds(_rows[0].Left, y, _rows[0].Width, Dp(2));
    }

    private void ScrollWhileDragging()
    {
        if (_dragged is null) return;
        int mouse = _scroll.PointToClient(_dragged.Grip.Mouse).Y, edge = Dp(28), speed = Dp(9);
        int by = mouse < edge ? -speed : mouse > _scroll.ClientSize.Height - edge ? speed : 0;
        if (by == 0) return;
        _scroll.AutoScrollPosition = new Point(0, Math.Max(0, -_scroll.AutoScrollPosition.Y + by));
        ShowDropLine();
    }

    private void EndDrag(bool drop)
    {
        if (_dragged is not { } row) return;
        _dragged = null;
        _dragScroll.Stop();
        _dropLine?.Dispose();
        _dropLine = null;
        row.SetDimmed(false);
        if (drop) _card.PlaceStep(row.Step.Id, _dropBefore);
        if (!_rebuildAfterDrag) return;
        _rebuildAfterDrag = false;
        OnRefreshed();
    }

    /// <summary>Esc ends a drag instead of closing the view. Alt with an arrow moves the step that has the focus.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_dragged is not null)
        {
            if (keyData == Keys.Escape) _dragged.Grip.Cancel();
            return true;
        }
        if (keyData is (Keys.Alt | Keys.Up) or (Keys.Alt | Keys.Down) && _rows.Find(r => r.ContainsFocus) is { } row)
        {
            _card.MoveStep(row.Step.Id, up: keyData == (Keys.Alt | Keys.Up));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- Steps --------------------------------------------------------------

    private void OnCardPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CardPageViewModel.StepError)) return;
        _stepError.Text = _card.StepError;
        _stepError.Visible = _card.HasStepError;
        _bar.Height = Dp(_card.HasStepError ? 74 : 54);
    }

    private void AddStep()
    {
        if (!_card.AddStep(_newStep.Text))
        {
            if (_card.HasStepError) _version.Focus();
            return;
        }
        _newStep.Clear();
        _newStep.Focus();
        // After the rebuild that the new step has just queued
        BeginInvoke(() => { if (_rows.Count > 0) _scroll.ScrollControlIntoView(_rows[^1]); });
    }

    private void Tick(StepRow step, bool done)
    {
        if (!_card.SetDone(step.Id, done)) return;
        BeginInvoke(() => Dialog(() =>
        {
            if (MessageBox.Show(this, "All steps are done. Move this card to DONE?", "Task Board",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                _card.MoveToDone();
        }));
    }

    private void Edit(StepRow step, bool promptFirst = false, bool addPrompt = false)
    {
        if (_card.CreateStepEditor(step.Id, addPrompt) is not { } editor) return;
        Dialog(() =>
        {
            using var dialog = new StepEditorForm(editor, promptFirst);
            dialog.ShowDialog(this);
            if (dialog.WasDeleted)
                MessageBox.Show(this, "This step was deleted on another device, so nothing was saved.", "Task Board");
        });
    }

    private void Send(StepRow step)
    {
        if (_card.SendAnswer(step.Id) is { } problem) Dialog(() => MessageBox.Show(this, problem, "Task Board"));
    }

    /// <summary>Opens the prompt of a step and brings it into view.</summary>
    public void ShowStep(Guid id)
    {
        if (_card.Steps.FirstOrDefault(s => s.Id == id) is not { } step) return;
        step.IsExpanded = true;
        Rebuild();
        if (_rows.Find(r => r.Step.Id == id) is { } row) _scroll.ScrollControlIntoView(row);
    }

    private void Delete(StepRow step) => Dialog(() =>
    {
        if (MessageBox.Show(this, $"Delete \"{step.Text}\"?", "Delete step", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            _card.DeleteStep(step.Id);
    });

    private void ShowMenu(StepRow step, Control under)
    {
        int at = _card.Steps.IndexOf(step);
        _menu.Items.Clear();
        _menu.Items.Add("&Edit...", null, (_, _) => Edit(step));
        if (!step.HasPrompt) _menu.Items.Add("Add &prompt...", null, (_, _) => Edit(step, promptFirst: true, addPrompt: true));
        if (step.IsQueued) _menu.Items.Add("&Remove from queue", null, (_, _) => _card.SetQueued(step.Id, false));
        void Move(string text, string keys, bool up, bool enabled) => _menu.Items.Add(
            new ToolStripMenuItem(text, null, (_, _) => _card.MoveStep(step.Id, up)) { Enabled = enabled, ShortcutKeyDisplayString = keys });
        Move("Move &up", "Alt+Up", up: true, at > 0);
        Move("Move &down", "Alt+Down", up: false, at < _card.Steps.Count - 1);
        _menu.Items.Add("&Delete", null, (_, _) => Delete(step));
        _menu.Show(under, new Point(0, under.Height));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_scroll, "DarkMode_Explorer");
        Theme.ApplyControlTheme(_kind, "DarkMode_CFD");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _card.Refreshed -= OnRefreshed;
            _card.PropertyChanged -= OnCardPropertyChanged;
            _repos.Changed -= OnReposChanged;
            _menu.Dispose();
            _dragScroll.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>The priority label and the date, as on the card.</summary>
    private sealed class PillLine : Control
    {
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        private readonly Priority _priority;
        private readonly string _date;
        private readonly bool _overdue;

        public PillLine(Priority priority, string date, bool overdue)
        {
            (_priority, _date, _overdue) = (priority, date, overdue);
            SetStyle(Gfx.PaintStyles, true);
            BackColor = Theme.Window;
            Height = LogicalToDeviceUnits(20);
            AccessibleName = $"{priority} priority. {date}";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int text = TextRenderer.MeasureText(_priority.ToString(), Theme.Small, Size.Empty, Flags).Width;
            var pill = new Rectangle(0, 0, text + LogicalToDeviceUnits(16), Height - 1);
            using (var path = Gfx.RoundRect(pill, pill.Height / 2))
            using (var brush = new SolidBrush(Theme.PriorityFill(_priority)))
                g.FillPath(brush, path);
            TextRenderer.DrawText(g, _priority.ToString(), Theme.Small, pill, Theme.PriorityText(_priority),
                Flags | TextFormatFlags.HorizontalCenter);
            int left = pill.Right + LogicalToDeviceUnits(8);
            TextRenderer.DrawText(g, _date, Theme.Small, new Rectangle(left, 0, Math.Max(0, Width - left), Height),
                _overdue ? Theme.Error : Theme.TextDim, Flags | TextFormatFlags.Left);
        }
    }
}
