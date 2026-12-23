using System.ComponentModel;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Models;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>
/// View > Medication: today's doses, all medication and the history, next to the board. Changes are saved at once and reach the
/// phone when it syncs. The PC never reminds. Names are only shown in this window, never on the board, in its title or in the tray.
/// </summary>
internal sealed class MedicationForm : Form
{
    private readonly BoardStore _store;
    private readonly Func<PhoneNews> _phone;
    private readonly DesktopSettings _settings;
    private readonly Action<Action> _guarded, _onUi;
    private readonly MedsViewModel _meds;
    private MedHistoryViewModel? _history;   // made when it is first looked at, because it reads a year

    private readonly List<RoundedButton> _tabs = [];
    private readonly VerticalScrollPanel _scroll = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    private readonly Panel _historyPanel = new() { Dock = DockStyle.Fill, BackColor = Theme.Window, Visible = false };
    private readonly ComboBox _filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
    private readonly Label _summary = new() { AutoSize = true, ForeColor = Theme.TextMuted };
    private readonly HistoryList _lines = new() { Dock = DockStyle.Fill };
    private readonly ContextMenuStrip _menu = new() { ShowImageMargin = false, Renderer = new DarkToolStripRenderer() };
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 15_000 };
    private int _tab;                        // 0 today, 1 all medication, 2 history
    private bool _laying, _pending, _filling;

    /// <param name="guarded">Runs something that shows another dialog, so the board waits with its own work.</param>
    public MedicationForm(BoardStore store, Func<PhoneNews> phone, DesktopSettings settings, Action<Action> guarded, Action<Action> onUi)
    {
        (_store, _phone, _settings, _guarded, _onUi) = (store, phone, settings, guarded, onUi);
        _meds = new MedsViewModel(store, phone, onUi);
        Text = "Medication";
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(560), Dp(600));
        MinimumSize = new Size(Dp(440), Dp(360));
        StartPosition = FormStartPosition.Manual;

        var tabs = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = Dp(54), WrapContents = false, Padding = new Padding(Dp(18), Dp(12), Dp(18), 0), BackColor = Theme.Window
        };
        foreach (string name in new[] { "Today", "All medication", "History" })
        {
            int index = _tabs.Count;
            var tab = new RoundedButton
            {
                Text = name, Width = Dp(120), Margin = new Padding(0, 0, Dp(8), 0), AccessibleName = name, AccessibleRole = AccessibleRole.PageTab
            };
            tab.Click += (_, _) => ShowTab(index);
            _tabs.Add(tab);
            tabs.Controls.Add(tab);
        }

        var add = new RoundedButton { Text = "Add medication", Primary = true, Width = Dp(124), Margin = Padding.Empty };
        add.Click += (_, _) => Edit(null);
        var close = new RoundedButton { Text = "Close", Width = Dp(88), Margin = new Padding(Dp(8), 0, 0, 0) };
        close.Click += (_, _) => Close();
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = Dp(54), FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new Padding(Dp(18), Dp(12), Dp(18), Dp(12)), BackColor = Theme.Chrome
        };
        bar.Controls.Add(close);
        bar.Controls.Add(add);

        BuildHistory();
        Controls.Add(_scroll);
        Controls.Add(_historyPanel);
        Controls.Add(tabs);
        Controls.Add(bar);
        CancelButton = close;

        _scroll.ClientSizeChanged += (_, _) => Arrange();
        _meds.PropertyChanged += OnChanged;
        _clock.Tick += (_, _) => RefreshNow(); // doses become due by themselves
        _clock.Start();
        ShowTab(0);
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    /// <summary>Also call it when a phone has synced, because that can make doses certain.</summary>
    public void RefreshNow()
    {
        if (IsDisposed || !Visible) return;
        _meds.Refresh();
        if (_tab == 2) _history?.Refresh();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_pending || !IsHandleCreated || IsDisposed) return;
        _pending = true;
        BeginInvoke(() => { _pending = false; Rebuild(); });
    }

    private void ShowTab(int tab)
    {
        _tab = tab;
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Primary = i == tab;
            _tabs[i].AccessibleDescription = i == tab ? "Selected" : "";
            _tabs[i].Invalidate();
        }
        if (tab == 2 && _history is null)
        {
            _history = new MedHistoryViewModel(_store, _onUi, phone: _phone);
            _history.PropertyChanged += OnChanged;
        }
        else if (Visible) RefreshNow();
        _historyPanel.Visible = tab == 2;
        _scroll.Visible = tab != 2;
        _scroll.AutoScrollPosition = Point.Empty;
        Rebuild();
    }

    // ---- Lists --------------------------------------------------------------

    private void Rebuild()
    {
        if (IsDisposed) return;
        if (_tab == 2) { FillHistory(); return; }
        int scroll = -_scroll.AutoScrollPosition.Y;
        object? focused = _scroll.Controls.Cast<Control>().FirstOrDefault(c => c.ContainsFocus)?.Tag;
        _scroll.SuspendLayout();
        foreach (var old in _scroll.Controls.Cast<Control>().ToList()) old.Dispose();
        if (_tab == 0) AddToday();
        else AddAll();
        _scroll.ResumeLayout();
        Arrange();
        _scroll.AutoScrollPosition = new Point(0, scroll);
        if (focused is not null) _scroll.Controls.Cast<Control>().FirstOrDefault(c => focused.Equals(c.Tag))?.Focus();
    }

    private void Add(Control control, int after)
    {
        control.Margin = new Padding(0, 0, 0, Dp(after));
        _scroll.Controls.Add(control);
    }

    private void AddToday()
    {
        Add(new WrapText(_meds.PhoneNote, Theme.Small, Theme.TextDim), 12);
        Add(new WrapText(_meds.Today, Theme.CardTitle, Theme.Text), _meds.Summary.Length > 0 ? 0 : 8);
        if (_meds.Summary.Length > 0) Add(new WrapText(_meds.Summary, Theme.Body, Theme.TextMuted), 8);
        if (_meds.HasEmptyText) Add(new WrapText(_meds.EmptyText, Theme.Body, Theme.TextMuted), 8);
        foreach (var dose in _meds.Doses)
        {
            var row = new MedRowControl(dose.Color, dose.Shape, dose.AccessibleText) { Tag = (object?)dose.Key ?? dose.EntryId };
            row.AddLine(dose.Time, Theme.Body, Theme.TextMuted);
            row.AddLine(dose.Name, Theme.CardTitle, Theme.Text);
            row.AddLine(dose.Detail, Theme.Body, Theme.TextSoft);
            row.AddLine(dose.Note, Theme.Body, Theme.TextMuted);
            row.SetState(dose.State, dose.IsMissed ? Theme.Error : Theme.TextMuted);
            if (dose.IsOpen)
            {
                row.AddButton("Taken", $"{dose.Name}, {dose.Time}: taken", true, () => Later(() => Answer(dose, DoseState.Taken)));
                row.AddButton("Skip", $"{dose.Name}, {dose.Time}: skip", false, () => Later(() => Answer(dose, DoseState.Skipped)));
            }
            row.Opened += () => Later(() => Open(dose));
            Add(row, 8);
        }
        if (!_meds.HasAsNeeded) return;
        Add(new WrapText("As needed", Theme.CardTitle, Theme.Text), 8);
        foreach (var med in _meds.AsNeeded)
        {
            var row = new MedRowControl(med.Color, med.Shape, $"{med.Name}, {med.Detail}, {med.Note}") { Tag = med.Id };
            row.AddLine(med.Name, Theme.CardTitle, Theme.Text);
            row.AddLine(med.Detail, Theme.Body, Theme.TextSoft);
            row.AddLine(med.Note, Theme.Body, Theme.TextMuted);
            row.AddButton("Take", $"{med.Name}: take", true, () => Later(() => Take(med)));
            row.Opened += () => Later(() => Open(med));
            Add(row, 8);
        }
    }

    private void AddAll()
    {
        if (!_meds.HasMeds) Add(new WrapText(_meds.EmptyText, Theme.Body, Theme.TextMuted), 8);
        foreach (var med in _meds.Meds)
        {
            if (med.HasHeading) Add(new WrapText(med.Heading, Theme.CardTitle, Theme.TextMuted), 8);
            string name = string.Join(", ", new[] { med.Name, med.Detail, med.Note, med.Stock }.Where(t => t.Length > 0));
            var row = new MedRowControl(med.Color, med.Shape, name) { Tag = med.Id };
            row.AddLine(med.Name, Theme.CardTitle, med.IsPast ? Theme.TextDim : Theme.Text);
            row.AddLine(med.Detail, Theme.Body, med.IsPast ? Theme.TextDim : Theme.TextSoft);
            row.AddLine(med.Note, Theme.Body, Theme.TextMuted);
            row.AddLine(med.Stock, Theme.Body, med.IsLow ? Theme.Error : Theme.TextMuted);
            row.AddMenuButton($"Actions for {med.Name}");
            row.MenuRequested += at => ShowMenu(med, at);
            row.Opened += () => Later(() => Edit(med.Id));
            Add(row, 8);
        }
    }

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
                int client = _scroll.ClientSize.Width, width = Math.Max(Dp(200), client - 2 * pad), y = Dp(4);
                var origin = _scroll.AutoScrollPosition;
                foreach (Control control in _scroll.Controls)
                {
                    if (control is MedRowControl row) row.Arrange(width);
                    else if (control is WrapText text) text.Size = new Size(width, text.HeightFor(width));
                    control.Location = new Point(pad + origin.X, y + origin.Y);
                    y += control.Height + control.Margin.Bottom;
                }
                _scroll.AutoScrollMinSize = new Size(0, y + Dp(8));
                if (_scroll.ClientSize.Width == client) break;
            }
        }
        finally { _laying = false; }
    }

    // ---- Today --------------------------------------------------------------

    /// <summary>After the click has finished, because the lists can be rebuilt meanwhile, which removes the row that was clicked.</summary>
    private void Later(Action action) => BeginInvoke(() => _guarded(action));

    private bool Confirm(string title, string question) =>
        MessageBox.Show(this, question, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void Answer(DoseRow dose, DoseState state)
    {
        if (state == DoseState.Taken && MedsViewModel.AskFirst(dose) is { } question && !Confirm(dose.Name, question)) return;
        if (!_meds.Answer(dose, state))
            MessageBox.Show(this, "This dose already has an answer. Click it in the list to change it.", dose.Name);
    }

    private void Open(DoseRow dose)
    {
        if (!dose.IsUpcoming)
        {
            DoseEditorForm.Show(this, _meds.CreateDoseEditor(dose));
            return;
        }
        switch (Ask.Choose(this, $"{dose.Name}, {dose.Time}", "This dose is not due yet.", "Taken now", "Skip this dose"))
        {
            case 0: Answer(dose, DoseState.Taken); break;
            case 1: Answer(dose, DoseState.Skipped); break;
        }
    }

    private void Take(AsNeededRow med)
    {
        if (_meds.AskFirst(med.Id) is { } question && !Confirm(med.Name, question)) return;
        _meds.TakeAsNeeded(med.Id);
    }

    private void Open(AsNeededRow med)
    {
        switch (Ask.Choose(this, med.Name, "", "Take now", "Record an earlier one"))
        {
            case 0: Take(med); break;
            case 1: DoseEditorForm.Show(this, _meds.CreateDoseEditor(med.Id)); break;
        }
    }

    // ---- All medication -----------------------------------------------------

    private void Edit(Guid? id)
    {
        if (_meds.CreateEditor(id) is { } editor) _guarded(() => MedEditorForm.Show(this, editor, _phone().ReminderNote));
    }

    private void ShowMenu(MedRow med, Point at)
    {
        _menu.Items.Clear();
        void Item(string text, Action action) => _menu.Items.Add(text, null, (_, _) => Later(action));
        Item("&Edit...", () => Edit(med.Id));
        if (med.CountsStock && !med.IsPast) Item("&Refilled...", () => Refill(med));
        if (med.IsPast) Item("&Take it again", () => _meds.Resume(med.Id));
        else
        {
            if (med.IsPaused) Item("Re&sume", () => _meds.Resume(med.Id));
            else Item("&Pause", () => _meds.Pause(med.Id));
            Item("&Stop taking it...", () => Stop(med));
        }
        Item("&Delete...", () => Delete(med));
        _menu.Show(at);
    }

    private void Refill(MedRow med)
    {
        using var dialog = new RefillForm(med.Name, amount => _meds.Refill(med.Id, amount));
        dialog.ShowDialog(this);
    }

    private void Stop(MedRow med)
    {
        if (Confirm($"Stop taking {med.Name}?", $"Stop taking {med.Name}?\n\nIt moves to \"Past medication\" with its history, and reminders on your phone stop after it syncs."))
            _meds.End(med.Id);
    }

    private void Delete(MedRow med)
    {
        int choice = Ask.Choose(this, $"Delete {med.Name}?", "This can't be undone. It is also deleted on your phone, after it syncs.",
            "Delete, but keep its history", "Delete with its history");
        if (choice >= 0) _meds.Remove(med.Id, history: choice == 1);
    }

    // ---- History ------------------------------------------------------------

    private void BuildHistory()
    {
        _filter.BackColor = Theme.Field;
        _filter.ForeColor = Theme.Text;
        _filter.Dock = DockStyle.Fill;
        _filter.Margin = Padding.Empty;
        _filter.AccessibleName = "Which medication";
        _filter.SelectedIndexChanged += (_, _) =>
        {
            if (!_filling && _history is not null) _history.FilterIndex = _filter.SelectedIndex;
        };
        _summary.Margin = new Padding(0, Dp(8), 0, Dp(8));
        _lines.Margin = Padding.Empty;
        _lines.Opened += line => Later(() => DoseEditorForm.Show(this, _history?.CreateEditor(line)));
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(Dp(18), Dp(4), Dp(18), Dp(8)), BackColor = Theme.Window
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(_filter, 0, 0);
        layout.Controls.Add(_summary, 0, 1);
        layout.Controls.Add(_lines, 0, 2);
        _historyPanel.Controls.Add(layout);
    }

    private void FillHistory()
    {
        if (_history is null) return;
        _filling = true;
        try
        {
            if (!_history.Filters.SequenceEqual(_filter.Items.Cast<string>()))
            {
                _filter.Items.Clear();
                _filter.Items.AddRange([.. _history.Filters]);
            }
            _filter.SelectedIndex = _history.FilterIndex;
        }
        finally { _filling = false; }
        _summary.Text = _history.Summary;
        _lines.SetRows(_history.Rows);
    }

    // ---- The window ---------------------------------------------------------

    /// <summary>Where it was the last time, or in the middle of the board when that place is no longer on a screen.</summary>
    public void Place(Form board)
    {
        if (_settings.MedicationWindow is { } saved)
        {
            var bounds = new Rectangle(saved.X, saved.Y, Math.Max(MinimumSize.Width, saved.Width), Math.Max(MinimumSize.Height, saved.Height));
            var title = new Rectangle(bounds.X, bounds.Y, bounds.Width, Dp(30));
            if (Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, title) is { } seen && seen.Width >= Dp(100) && seen.Height >= Dp(15)))
            {
                Bounds = bounds;
                return;
            }
        }
        var area = Screen.FromControl(board).WorkingArea;
        var over = board.WindowState == FormWindowState.Minimized ? board.RestoreBounds : board.Bounds;
        Location = new Point(Math.Clamp(over.X + (over.Width - Width) / 2, area.Left, Math.Max(area.Left, area.Right - Width)),
            Math.Clamp(over.Y + (over.Height - Height) / 2, area.Top, Math.Max(area.Top, area.Bottom - Height)));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _settings.MedicationWindow = new(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        _settings.TrySave();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_scroll, "DarkMode_Explorer");
        Theme.ApplyControlTheme(_lines, "DarkMode_Explorer");
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) RefreshNow();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
            _menu.Dispose();
            _meds.PropertyChanged -= OnChanged;
            _meds.Dispose();
            if (_history is not null) _history.PropertyChanged -= OnChanged;
            _history?.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>A year can be over a thousand lines, so this list draws its lines itself instead of having a control for each.</summary>
    private sealed class HistoryList : ListBox
    {
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        /// <summary>What a screen reader says for a line.</summary>
        private sealed record Line(HistoryRow Row)
        {
            public override string ToString() => Row.HasHeading ? $"{Row.Heading}. {Row.AccessibleText}" : Row.AccessibleText;
        }

        private IReadOnlyList<HistoryRow> _rows = [];

        public event Action<HistoryRow>? Opened;

        public HistoryList()
        {
            DrawMode = DrawMode.OwnerDrawVariable;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.Window;
            ForeColor = Theme.Text;
            DoubleBuffered = true;
            AccessibleName = "History";
        }

        private int Dp(int value) => LogicalToDeviceUnits(value);
        private int LineHeight => Dp(30);

        public void SetRows(IReadOnlyList<HistoryRow> rows)
        {
            if (ReferenceEquals(rows, _rows)) return;
            _rows = rows;
            int top = TopIndex, selected = SelectedIndex;
            BeginUpdate();
            Items.Clear();
            Items.AddRange([.. rows.Select(r => new Line(r))]);
            if (top > 0 && top < Items.Count) TopIndex = top;
            if (selected < Items.Count) SelectedIndex = selected;
            EndUpdate();
        }

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            if (e.Index >= 0 && Items[e.Index] is Line line) e.ItemHeight = LineHeight + (line.Row.HasHeading ? Dp(30) : 0);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || Items[e.Index] is not Line { Row: var row }) return;
            var g = e.Graphics;
            using (var back = new SolidBrush(Theme.Window)) g.FillRectangle(back, e.Bounds);
            var line = e.Bounds with { Y = e.Bounds.Bottom - LineHeight, Height = LineHeight };
            if (row.HasHeading)
                TextRenderer.DrawText(g, row.Heading, Theme.CardTitle, new Rectangle(e.Bounds.X, line.Y - Dp(24), e.Bounds.Width, Dp(22)), Theme.TextMuted, Flags);
            if ((e.State & DrawItemState.Selected) != 0 && Focused)
                using (var chosen = new SolidBrush(Theme.CardHover)) g.FillRectangle(chosen, line);

            MedIcon.Draw(g, new Rectangle(line.X + Dp(4), line.Y + Dp(6), Dp(18), Dp(18)), row.Color, row.Shape);
            int time = line.X + Dp(32), name = time + Dp(76), state = Dp(118), right = line.Right - Dp(6);
            TextRenderer.DrawText(g, row.Time, Theme.Body, new Rectangle(time, line.Y, Dp(74), line.Height), Theme.TextMuted, Flags);
            TextRenderer.DrawText(g, $"{row.Name}, {row.Detail}", Theme.Body, new Rectangle(name, line.Y, Math.Max(0, right - state - Dp(8) - name), line.Height),
                Theme.Text, Flags);
            TextRenderer.DrawText(g, row.State, Theme.Body, new Rectangle(right - state, line.Y, state, line.Height),
                row.IsMissed ? Theme.Error : Theme.TextSoft, Flags | TextFormatFlags.Right);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int index = IndexFromPoint(e.Location);
            if (e.Button != MouseButtons.Left || index < 0 || index >= _rows.Count) return;
            if (e.Y >= GetItemRectangle(index).Bottom - LineHeight) Opened?.Invoke(_rows[index]); // not on the day above it
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is not (Keys.Enter or Keys.Space) || SelectedIndex < 0) return;
            e.Handled = true;
            Opened?.Invoke(_rows[SelectedIndex]);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }
    }
}
