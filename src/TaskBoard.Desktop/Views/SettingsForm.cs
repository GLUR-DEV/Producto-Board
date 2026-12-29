using DailyFrequency = TaskBoard.Core.DailyFrequency;
using DailySchedule = TaskBoard.Core.DailySchedule;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>
/// File > Settings: Run on startup, Minimize to tray when closed, and when the daily tasks are added
/// to TODO (frequency, ticked weekdays and time of day), plus the "Change daily tasks" button. When there is medication,
/// it also says how many, without showing any of it.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly DarkCheckBox _startup = new() { Text = "Run on startup" };
    private readonly DarkCheckBox _tray = new() { Text = "Minimize to tray when closed" };
    private readonly ComboBox _frequency = new();
    private readonly Dictionary<DayOfWeek, DarkCheckBox> _days = new();
    private readonly DateTimePicker _time = new();
    private readonly Label _error = new();
    private readonly RoundedButton _changeDaily = new();
    private readonly RoundedButton _phrases = new();
    private readonly RoundedButton _save = new();
    private readonly RoundedButton _cancel = new();
    private bool _updating;   // true while the code (not the user) changes the drop-down or the day boxes

    public SettingsForm(bool runOnStartup, bool minimizeToTray, IReadOnlyCollection<DayOfWeek> dailyDays, TimeSpan dailyTime,
        Action<Form> showPhrases, Action<Form> showAutorun, int medications, Func<Form, bool> deleteMedication)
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
        ClientSize = new Size(Dp(460), Dp(medications > 0 ? 570 : 500));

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
            MaximumSize = new Size(Dp(420), 0),
            ForeColor = Theme.TextMuted,
            Margin = new Padding(0, 0, 0, Dp(14))
        };

        // ---- Daily tasks section ----
        var dailyHeading = new Label
        {
            Text = "Daily tasks",
            AutoSize = true,
            Font = Theme.Header,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 0, 0, Dp(2))
        };
        var dailyHint = new Label
        {
            Text = "Cards in the daily column are added to TODO on this schedule. Older copies are removed first.",
            AutoSize = true,
            MaximumSize = new Size(Dp(420), 0),
            ForeColor = Theme.TextMuted,
            Margin = new Padding(0, 0, 0, Dp(8))
        };

        var frequencyLabel = new Label
        {
            Text = "Repeat",
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            Margin = new Padding(0, Dp(5), Dp(10), 0)
        };
        _frequency.DropDownStyle = ComboBoxStyle.DropDownList;
        _frequency.FlatStyle = FlatStyle.Flat;
        _frequency.BackColor = Theme.Field;
        _frequency.ForeColor = Theme.Text;
        _frequency.Width = Dp(130);
        _frequency.Margin = new Padding(0, 0, Dp(24), 0);
        _frequency.Items.AddRange(new object[]
        {
            DailyFrequency.Daily, DailyFrequency.Weekdays, DailyFrequency.Weekly, DailyFrequency.Custom
        });
        _frequency.SelectedIndexChanged += (_, _) => OnFrequencyChanged();

        var timeLabel = new Label
        {
            Text = "Add at",
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            Margin = new Padding(0, Dp(5), Dp(10), 0)
        };
        _time.Format = DateTimePickerFormat.Custom;
        _time.CustomFormat = "hh:mm tt";
        _time.ShowUpDown = true;
        _time.Width = Dp(100);
        _time.Margin = Padding.Empty;
        _time.Value = DateTime.Today.Add(new TimeSpan(dailyTime.Hours, dailyTime.Minutes, 0));

        var frequencyRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, Dp(8))
        };
        frequencyRow.Controls.Add(frequencyLabel);
        frequencyRow.Controls.Add(_frequency);
        frequencyRow.Controls.Add(timeLabel);
        frequencyRow.Controls.Add(_time);

        var dayRow = new TableLayoutPanel
        {
            ColumnCount = 7,
            RowCount = 1,
            Height = Dp(26),
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, Dp(10))
        };
        dayRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < DailySchedule.Week.Length; i++)
        {
            var day = DailySchedule.Week[i];
            var box = new DarkCheckBox
            {
                Text = DailySchedule.ShortName(day),
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };
            box.CheckedChanged += (_, _) => OnDayChanged(day);
            _days[day] = box;
            dayRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 7));
            dayRow.Controls.Add(box, i, 0);
        }

        _changeDaily.Text = "Change daily tasks";
        _changeDaily.Width = Dp(160);
        _changeDaily.Height = Dp(30);
        _changeDaily.Margin = new Padding(0, 0, 0, Dp(6));
        _changeDaily.Click += (_, _) => Confirm(openDailyTasks: true);

        var phrasesHeading = new Label
        {
            Text = "Prompts", AutoSize = true, Font = Theme.Header, ForeColor = Theme.Text, Margin = new Padding(0, Dp(10), 0, Dp(6))
        };
        _phrases.Text = "Saved phrases...";
        _phrases.Width = Dp(160);
        _phrases.Height = Dp(30);
        _phrases.Margin = new Padding(0, 0, Dp(8), 0);
        _phrases.Click += (_, _) => showPhrases(this);
        var autorun = new RoundedButton { Text = "Autorun...", Width = Dp(120), Height = Dp(30), Margin = Padding.Empty };
        autorun.Click += (_, _) => showAutorun(this);
        var prompts = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, Dp(6))
        };
        prompts.Controls.AddRange([_phrases, autorun]);

        var medicationHeading = new Label
        {
            Text = "Medication", AutoSize = true, Font = Theme.Header, ForeColor = Theme.Text, Margin = new Padding(0, Dp(10), 0, Dp(2)),
            Visible = medications > 0
        };
        var medicationHint = new Label
        {
            Text = $"Medication kept on this PC and synced with your phone: {medications}. See and change it under View > Medication.",
            AutoSize = true, MaximumSize = new Size(Dp(420), 0), ForeColor = Theme.TextMuted, Margin = new Padding(0, 0, 0, Dp(6)),
            Visible = medications > 0
        };
        var deleteAll = new RoundedButton
        {
            Text = "Delete it everywhere...", Width = Dp(180), Height = Dp(30), Margin = new Padding(0, 0, 0, Dp(6)), Visible = medications > 0
        };
        deleteAll.Click += (_, _) =>
        {
            if (!deleteMedication(this)) return;
            medicationHint.Text = "Deleted. Your phone deletes it when it syncs.";
            deleteAll.Visible = false;
        };

        _error.AutoSize = true;
        _error.ForeColor = Theme.Error;
        _error.Margin = Padding.Empty;

        // ---- Buttons ----
        _save.Text = "Save";
        _save.Primary = true;
        _save.Width = Dp(88);
        _save.Margin = new Padding(Dp(8), 0, 0, 0);
        _save.Click += (_, _) => Confirm(openDailyTasks: false);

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

        const int rows = 15;
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = rows,
            Padding = new Padding(Dp(18)),
            BackColor = Theme.Window
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < rows; row++)
            root.RowStyles.Add(row == rows - 1 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        root.Controls.Add(_startup, 0, 0);
        root.Controls.Add(_tray, 0, 1);
        root.Controls.Add(hint, 0, 2);
        root.Controls.Add(dailyHeading, 0, 3);
        root.Controls.Add(dailyHint, 0, 4);
        root.Controls.Add(frequencyRow, 0, 5);
        root.Controls.Add(dayRow, 0, 6);
        root.Controls.Add(_changeDaily, 0, 7);
        root.Controls.Add(phrasesHeading, 0, 8);
        root.Controls.Add(prompts, 0, 9);
        root.Controls.Add(medicationHeading, 0, 10);
        root.Controls.Add(medicationHint, 0, 11);
        root.Controls.Add(deleteAll, 0, 12);
        root.Controls.Add(_error, 0, 13);
        root.Controls.Add(buttons, 0, 14);
        Controls.Add(root);

        AcceptButton = _save;
        CancelButton = _cancel;

        // Fill in the schedule last, so the handlers above don't fire against half-built controls.
        SetDays(dailyDays);
        SetFrequency(DailySchedule.Classify(dailyDays));
    }

    public bool RunOnStartup => _startup.Checked;
    public bool MinimizeToTray => _tray.Checked;

    /// <summary>The weekdays that are ticked, Monday first.</summary>
    public List<DayOfWeek> DailyDays => DailySchedule.Week.Where(d => _days[d].Checked).ToList();

    /// <summary>The time of day chosen for adding the daily tasks.</summary>
    public TimeSpan DailyTime => new(_time.Value.Hour, _time.Value.Minute, 0);

    /// <summary>True if the person used the "Change daily tasks" button to close the dialog.</summary>
    public bool OpenDailyTasks { get; private set; }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    // ---- Frequency drop-down and day boxes ----------------------------------

    private void SetDays(IEnumerable<DayOfWeek> days)
    {
        var set = days.ToHashSet();
        _updating = true;
        try
        {
            foreach (var day in DailySchedule.Week)
                _days[day].Checked = set.Contains(day);
        }
        finally
        {
            _updating = false;
        }
    }

    private void SetFrequency(DailyFrequency frequency)
    {
        _updating = true;
        try
        {
            _frequency.SelectedItem = frequency;
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>Choosing a preset fills in the day boxes. Custom leaves them as they are.</summary>
    private void OnFrequencyChanged()
    {
        if (_updating || _frequency.SelectedItem is not DailyFrequency frequency) return;
        _error.Text = "";

        switch (frequency)
        {
            case DailyFrequency.Daily:
                SetDays(DailySchedule.AllDays());
                break;
            case DailyFrequency.Weekdays:
                SetDays(DailySchedule.WeekdaysOnly());
                break;
            case DailyFrequency.Weekly:
                // Weekly is exactly one day: keep the ticked day if there is only one, otherwise Monday.
                var ticked = DailyDays;
                SetDays(ticked.Count == 1 ? ticked : new List<DayOfWeek> { DayOfWeek.Monday });
                break;
        }
    }

    /// <summary>
    /// Ticking days by hand switches the drop-down to Custom. The exception is Weekly, which always has
    /// exactly one day ticked: ticking another day moves the tick there and the drop-down stays on Weekly.
    /// </summary>
    private void OnDayChanged(DayOfWeek changed)
    {
        if (_updating) return;
        _error.Text = "";

        if (_frequency.SelectedItem is DailyFrequency.Weekly)
        {
            SetDays(new[] { changed });
            return;
        }

        SetFrequency(DailyFrequency.Custom);
    }

    // ---- Closing ------------------------------------------------------------

    private void Confirm(bool openDailyTasks)
    {
        if (DailyDays.Count == 0)
        {
            _error.Text = "Tick at least one day for the daily tasks.";
            return;
        }
        OpenDailyTasks = openDailyTasks;
        DialogResult = DialogResult.OK;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_frequency, "DarkMode_CFD");
    }
}
