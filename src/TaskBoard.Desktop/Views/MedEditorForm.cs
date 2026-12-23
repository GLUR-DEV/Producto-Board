using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Adds or edits a medication on one page, like on the phone. The less used parts are folded and show what is set in them.</summary>
internal sealed class MedEditorForm : Form
{
    private readonly MedEditorViewModel _med;
    private readonly VerticalScrollPanel _scroll = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    private readonly Label _error = new() { AutoSize = true, ForeColor = Theme.Error, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TableLayoutPanel _times;
    private readonly List<TimeBox> _timeBoxes = [];
    private readonly List<Action> _show = [];    // bring the screen in line with the view model
    private MedEditorViewModel? _newer;

    /// <param name="reminderNote">Who reminds, because this PC does not.</param>
    public static void Show(IWin32Window owner, MedEditorViewModel med, string reminderNote)
    {
        for (var next = med; next is not null;)
        {
            using var form = new MedEditorForm(next, reminderNote);
            form.ShowDialog(owner);
            next = form._newer; // the person chose to go on with what another device saved
        }
    }

    private MedEditorForm(MedEditorViewModel med, string reminderNote)
    {
        _med = med;
        Text = med.IsNew ? "Add medication" : "Edit medication";
        AutoScaleMode = AutoScaleMode.None;
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(580), Dp(620));
        MinimumSize = new Size(Width, Dp(400));
        _times = Stack();

        var name = Box(med.Name, Limits.MedName, "Name", "As on the package", text => med.Name = text);
        var form = Stack(
            Caption("Name", 0), name,
            Pair(Stack(Caption("Unit", 10), UnitChoice()), Stack(Caption("Strength (optional)", 10), Box(med.Strength, Limits.MedStrength, "Strength", "Such as 10 mg", text => med.Strength = text))),
            Caption("Taken", 10), TakenChoice(),
            When(Scheduled(), () => med.IsScheduled), When(AsNeeded(), () => med.AsNeeded),
            Folded("Colour and shape", () => med.LookSummary, Look()),
            Folded("Instructions", () => med.Instructions, Instructions()),
            Folded("Start and end date", () => med.PeriodSummary, Stack(DateRow("First day", med.HasStart, med.Start, on => med.HasStart = on, d => med.Start = d),
                DateRow("Last day", med.HasEnd, med.End, on => med.HasEnd = on, d => med.End = d))),
            When(Folded("Repeat reminders", () => med.RepeatSummary, Repeats()), () => med.IsScheduled),
            Folded("Stock", () => med.StockSummary, Stock()),
            Note(reminderNote, 14), Note("Enter what your doctor or the package says. The app only reminds you and never checks doses.", 4));
        form.Dock = DockStyle.Top;
        form.Padding = new Padding(Dp(18));
        _scroll.Controls.Add(form);

        var save = new RoundedButton { Text = "Save", Primary = true, Width = Dp(88), Margin = new Padding(Dp(8), 0, 0, 0) };
        save.Click += (_, _) => Save();
        var cancel = new RoundedButton { Text = "Cancel", Width = Dp(88), Margin = Padding.Empty, DialogResult = DialogResult.Cancel };
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = Dp(58), ColumnCount = 3, RowCount = 1, Padding = new Padding(Dp(18), Dp(12), Dp(18), Dp(12)), BackColor = Theme.Chrome
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.Controls.Add(_error, 0, 0);
        bar.Controls.Add(cancel, 1, 0);
        bar.Controls.Add(save, 2, 0);
        Controls.Add(_scroll);
        Controls.Add(bar);
        AcceptButton = save;
        CancelButton = cancel;
        ActiveControl = name;

        med.PropertyChanged += (_, _) => ShowAll();
        ShowAll();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    private void ShowAll()
    {
        foreach (var show in _show) show();
    }

    // ---- Building blocks ----------------------------------------------------

    /// <summary>Controls under each other, as wide as there is room. Hidden ones take no space.</summary>
    private static TableLayoutPanel Stack(params Control[] controls)
    {
        var stack = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var control in controls) AddTo(stack, control);
        return stack;
    }

    private static void AddTo(TableLayoutPanel stack, Control control)
    {
        stack.RowCount = stack.Controls.Count + 1;
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(control, 0, stack.Controls.Count);
    }

    private TableLayoutPanel Pair(Control left, Control right)
    {
        var pair = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        left.Margin = new Padding(0, 0, Dp(6), 0);
        right.Margin = new Padding(Dp(6), 0, 0, 0);
        left.Anchor = right.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        pair.Controls.Add(left, 0, 0);
        pair.Controls.Add(right, 1, 0);
        return pair;
    }

    private Label Caption(string text, int before) =>
        new() { Text = text, AutoSize = true, ForeColor = Theme.TextMuted, Margin = new Padding(0, Dp(before), 0, Dp(4)) };

    private Label Note(string text, int before) => new()
    {
        Text = text, AutoSize = true, MaximumSize = new Size(Dp(510), 0), ForeColor = Theme.TextDim, Margin = new Padding(0, Dp(before), 0, 0)
    };

    private static TextBox Box(string text, int max, string name, string placeholder, Action<string> changed)
    {
        var box = new TextBox
        {
            Text = text, MaxLength = max, AccessibleName = name, PlaceholderText = placeholder, Margin = Padding.Empty, BackColor = Theme.Field,
            ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    private static ComboBox Combo(IEnumerable<string> items, int selected, string name, Action<int> changed)
    {
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Field, ForeColor = Theme.Text, AccessibleName = name,
            Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        combo.Items.AddRange([.. items]);
        combo.SelectedIndex = selected;
        combo.SelectedIndexChanged += (_, _) => { if (combo.SelectedIndex >= 0) changed(combo.SelectedIndex); };
        return combo;
    }

    private DarkCheckBox Tick(string text, bool on, Action<bool> changed)
    {
        var tick = new DarkCheckBox
        {
            Text = text, Checked = on, AccessibleName = text, AccessibleRole = AccessibleRole.CheckButton, BackColor = Theme.Window,
            Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right
        };
        tick.CheckedChanged += (_, _) => changed(tick.Checked);
        return tick;
    }

    private Control When(Control control, Func<bool> when)
    {
        _show.Add(() => control.Visible = when());
        return control;
    }

    private Control Folded(string title, Func<string> summary, Control content)
    {
        content.Margin = new Padding(0, Dp(8), 0, Dp(4));
        var header = new FoldHeader(title, content) { Margin = new Padding(0, Dp(10), 0, 0), Anchor = AnchorStyles.Left | AnchorStyles.Right };
        _show.Add(() => header.Summary = summary());
        return Stack(header, content);
    }

    // ---- Parts --------------------------------------------------------------

    private TableLayoutPanel UnitChoice()
    {
        var own = Box(_med.OwnUnit, Limits.MedUnit, "Own unit", "Such as patch", text => _med.OwnUnit = text);
        own.Margin = new Padding(0, Dp(6), 0, 0);
        return Stack(Combo(_med.UnitChoices, _med.UnitChoices.ToList().IndexOf(_med.UnitChoice), "Unit", i => _med.UnitChoice = _med.UnitChoices[i]),
            When(own, () => _med.IsOwnUnit));
    }

    private FlowLayoutPanel TakenChoice()
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        void Add(string text, bool asNeeded)
        {
            var button = new RoundedButton
            {
                Text = text, Width = Dp(120), Margin = new Padding(0, 0, Dp(8), 0), AccessibleName = text, AccessibleRole = AccessibleRole.RadioButton
            };
            button.Click += (_, _) => _med.AsNeeded = asNeeded;
            _show.Add(() =>
            {
                button.Primary = _med.AsNeeded == asNeeded;
                button.AccessibleDescription = button.Primary ? "Chosen" : "";
                button.Invalidate();
            });
            row.Controls.Add(button);
        }
        Add("Set times", false);
        Add("As needed", true);
        return row;
    }

    private TableLayoutPanel Scheduled()
    {
        var days = new TableLayoutPanel { ColumnCount = 7, RowCount = 1, Height = Dp(26), Margin = Padding.Empty, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        foreach (var day in _med.Days)
        {
            days.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 7));
            var tick = Tick(day.ShortName, day.IsOn, on => day.IsOn = on);
            tick.AccessibleName = day.Day.ToString();
            days.Controls.Add(tick);
        }
        var add = new RoundedButton { Text = "Add time", Width = Dp(90), Margin = new Padding(0, Dp(4), 0, 0) };
        add.Click += (_, _) =>
        {
            _med.AddTimeCommand.Execute(null);
            BuildTimes();
            if (_timeBoxes.Count > 0) _timeBoxes[^1].Focus();
        };
        _show.Add(() => add.Visible = _med.CanAddTime);
        BuildTimes();
        return Stack(Caption("Days", 10), days, Caption("Times and amounts", 10), _times, add);
    }

    private void BuildTimes()
    {
        _times.SuspendLayout();
        foreach (var old in _times.Controls.Cast<Control>().ToList()) old.Dispose();
        _times.RowStyles.Clear();
        _timeBoxes.Clear();
        foreach (var time in _med.Times)
        {
            var at = new TimeBox(time.At, "Time") { Width = Dp(108), Margin = new Padding(0, Dp(2), Dp(8), 0) };
            at.ValueChanged += () => time.At = at.Value;
            var amount = Box(time.Amount, 8, "Amount", "Amount", text => time.Amount = text);
            (amount.Width, amount.Margin, amount.Anchor) = (Dp(64), new Padding(0, Dp(2), Dp(12), 0), AnchorStyles.Left);
            var until = new TimeBox(time.Until, "Can be taken until") { Width = Dp(108), Margin = new Padding(0, Dp(2), 0, 0), Enabled = time.HasUntil };
            until.ValueChanged += () => time.Until = until.Value;
            var hasUntil = Tick("Take it until", time.HasUntil, on =>
            {
                time.HasUntil = until.Enabled = on;
                if (on) until.Focus();
            });
            (hasUntil.Width, hasUntil.Anchor) = (Dp(108), AnchorStyles.Left);
            var remove = new RoundedButton
            {
                Text = "Remove", Width = Dp(68), Height = Dp(26), Margin = Padding.Empty, Anchor = AnchorStyles.Right, AccessibleName = "Remove this time"
            };
            remove.Click += (_, _) => BeginInvoke(() =>
            {
                _med.RemoveTimeCommand.Execute(time);
                BuildTimes();
            });
            at.TextChanged += (_, _) => _error.Text = "";
            until.TextChanged += (_, _) => _error.Text = "";

            var row = new TableLayoutPanel
            {
                ColumnCount = 5, RowCount = 1, Height = Dp(28), Margin = new Padding(0, 0, 0, Dp(4)), Anchor = AnchorStyles.Left | AnchorStyles.Right
            };
            for (int i = 0; i < 4; i++) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.Controls.AddRange([at, amount, hasUntil, until, remove]);
            _timeBoxes.AddRange([at, until]);
            AddTo(_times, row);
        }
        AddTo(_times, Note("Without an end time, a dose can be taken for 2 hours.", 0));
        _times.ResumeLayout();
    }

    private TableLayoutPanel AsNeeded() => Stack(
        Caption("Amount per dose", 10), Box(_med.Amount, 8, "Amount per dose", "Amount", text => _med.Amount = text),
        Caption("At least this many hours apart (optional)", 10), Box(_med.HoursApart, 5, "Hours apart", "No limit", text => _med.HoursApart = text),
        Caption("At most this many times in 24 hours (optional)", 10), Box(_med.MaxPerDay, 2, "Most in 24 hours", "No limit", text => _med.MaxPerDay = text));

    private TableLayoutPanel Look()
    {
        FlowLayoutPanel Row<T>(IEnumerable<(T Value, string Name)> choices, Func<T> now, Action<T> choose, Action<Graphics, Rectangle, T> draw)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            foreach (var (value, name) in choices)
            {
                var button = new LookButton(name, (g, box) => draw(g, box, value)) { Size = new Size(Dp(36), Dp(36)), Margin = new Padding(0, 0, Dp(6), Dp(4)) };
                button.Click += (_, _) => { button.Focus(); choose(value); };
                _show.Add(() => button.Chosen = EqualityComparer<T>.Default.Equals(now(), value));
                row.Controls.Add(button);
            }
            return row;
        }
        return Stack(
            Row(MedLook.Colors.Select((c, i) => (i, c.Name)), () => _med.Color, i => _med.Color = i, (g, box, i) =>
            {
                using var brush = new SolidBrush(MedIcon.Color(i));
                g.FillEllipse(brush, box);
            }),
            Row(Enum.GetValues<MedShape>().Select(s => (s, s.ToString())), () => _med.Shape, s => _med.Shape = s, (g, box, s) => MedIcon.Draw(g, box, _med.Color, s)));
    }

    private TextBox Instructions()
    {
        var box = Box(_med.Instructions.ReplaceLineEndings("\r\n"), Limits.MedInstructions, "Instructions", "Such as: with food",
            text => _med.Instructions = text.ReplaceLineEndings("\n"));
        (box.Multiline, box.AcceptsReturn, box.ScrollBars, box.Height) = (true, true, ScrollBars.Vertical, Dp(76));
        box.HandleCreated += (_, _) => Theme.ApplyControlTheme(box, "DarkMode_Explorer");
        return box;
    }

    private FlowLayoutPanel DateRow(string text, bool on, DateTime? value, Action<bool> turned, Action<DateTime> changed)
    {
        var date = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom, CustomFormat = "ddd d MMM yyyy", Width = Dp(170), Value = value ?? DateTime.Today, Enabled = on, AccessibleName = text,
            Margin = Padding.Empty
        };
        date.ValueChanged += (_, _) => changed(date.Value.Date);
        var tick = Tick(text, on, now => { date.Enabled = now; turned(now); });
        (tick.Width, tick.Anchor) = (Dp(110), AnchorStyles.Left);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, Dp(6)) };
        row.Controls.Add(tick);
        row.Controls.Add(date);
        return row;
    }

    private TableLayoutPanel Repeats()
    {
        var counts = MedEditorViewModel.RepeatCountChoices.ToList();
        var minutes = MedEditorViewModel.RepeatMinuteChoices.ToList();
        return Stack(
            Note("While there is no answer. A last call comes 15 minutes before the end time, when there is at least half an hour to take it.", 0),
            Pair(Stack(Caption("Repeat", 8), Combo(counts.Select(c => c switch { 0 => "Never", 1 => "Once", _ => $"{c} times" }), counts.IndexOf(_med.RepeatCount),
                    "How often to repeat", i => _med.RepeatCount = counts[i])),
                Stack(Caption("Every", 8), Combo(minutes.Select(m => $"{m} minutes"), minutes.IndexOf(_med.RepeatMinutes),
                    "Minutes between repeats", i => _med.RepeatMinutes = minutes[i]))));
    }

    private TableLayoutPanel Stock()
    {
        var caption = Caption("", 8);
        _show.Add(() => caption.Text = _med.StockCaption);
        return Stack(Tick("Count what is left", _med.CountsStock, on => _med.CountsStock = on),
            When(Stack(caption, Box(_med.Stock, 8, "How many you have now", "Such as 28", text => _med.Stock = text),
                Caption("Warn when it lasts this many days or less", 8), Box(_med.WarnDays, 2, "Days for the warning", "7", text => _med.WarnDays = text)),
                () => _med.CountsStock));
    }

    // ---- Closing ------------------------------------------------------------

    private void Save()
    {
        // The end time only counts when it is turned on
        if (_med.IsScheduled && _timeBoxes.Find(t => t.Enabled && t.IsUnclear) is { } unclear)
        {
            _error.Text = TimeBox.Unclear;
            unclear.Focus();
            return;
        }
        var result = _med.Save();
        if (result == SaveResult.ChangedElsewhere)
        {
            switch (Ask.Choose(this, "Changed on another device", "This medication was changed on another device while you were editing it.",
                        "Load the newer version", "Save mine anyway"))
            {
                case 0:
                    _newer = _med.Newer();
                    if (_newer is null) result = SaveResult.DeletedElsewhere;
                    else { DialogResult = DialogResult.OK; return; }
                    break;
                case 1: result = _med.Save(replace: true); break;
                default: return;
            }
        }
        _error.Text = _med.Error;
        if (result == SaveResult.Invalid) return;
        if (result == SaveResult.DeletedElsewhere)
            MessageBox.Show(this, "This medication was deleted on another device, so nothing was saved.", "Task Board");
        DialogResult = DialogResult.OK;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (DialogResult == DialogResult.OK || e.CloseReason == CloseReason.WindowsShutDown) return;
        // A time that is typed but unclear is not in the view model yet
        if (!_med.HasChanges && !_timeBoxes.Exists(t => t.IsUnclear)) return;
        e.Cancel = MessageBox.Show(this, "Discard your changes to this medication?", "Task Board", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) != DialogResult.Yes;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_scroll, "DarkMode_Explorer");
    }
}
