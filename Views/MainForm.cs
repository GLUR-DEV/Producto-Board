using System.Security;
using System.Text.Json;
using TaskBoard.Models;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

internal sealed class MainForm : Form
{
    private const string JsonFilter = "Task board (*.json)|*.json|All files (*.*)|*.*";

    private readonly List<TaskItem> _cards = SampleData.Create();
    private readonly ColumnPanel _todo;
    private readonly ColumnPanel _doing;
    private readonly ColumnPanel _done;
    private readonly ColumnPanel _daily;
    private readonly Panel _dailyPanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Label _dailyHint = new();
    private readonly System.Windows.Forms.Timer _dailyTimer = new() { Interval = 15_000 };
    private readonly SplitterHost _outer = new() { Dock = DockStyle.Fill };
    private readonly SplitterHost _inner = new() { Dock = DockStyle.Fill };
    private readonly MenuStrip _menu = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _message = new("Ready");
    private readonly ToolStripStatusLabel _counts = new();
    private readonly ContextMenuStrip _cardMenu = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private NotifyIcon? _trayIcon;

    private ToolStripMenuItem _editItem = null!;
    private ToolStripMenuItem _deleteItem = null!;
    private ToolStripMenuItem _saveItem = null!;
    private ToolStripMenuItem _openItem = null!;

    private TaskItem? _selected;
    private string? _filePath;
    private bool _dirty;
    private bool _exiting;    // true while File > Exit / tray Exit is closing the window

    // Daily tasks
    private bool _dailyMode;                       // true while the single daily column replaces the board
    private DateTime _lastDailyRun;                // the latest scheduled moment that was already handled
    private DateTime _lastSeenToday = DateTime.Today;
    private bool _dailyPending;                    // a run is due but a dialog or drag is in the way
    private int _modalDepth;                       // > 0 while a dialog is open

    public MainForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        Text = "Task Board";
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(Dp(1000), Dp(640));
        MinimumSize = new Size(Dp(760), Dp(480));

        ToolStripManager.Renderer = new DarkToolStripRenderer();

        _todo = new ColumnPanel(CardStatus.Todo, "TODO", showAddButton: true);
        _doing = new ColumnPanel(CardStatus.Doing, "DOING", showAddButton: false);
        _done = new ColumnPanel(CardStatus.Done, "DONE", showAddButton: false);
        _daily = new ColumnPanel(CardStatus.Todo, "DAILY", showAddButton: true, addText: "+ Add daily task")
        {
            IsDailyList = true
        };
        foreach (var column in new[] { _todo, _doing, _done, _daily })
        {
            column.Dock = DockStyle.Fill;
            column.CardMenu = _cardMenu;
            WireColumn(column);
        }

        _outer.SplitterWidth = Dp(10);
        _inner.SplitterWidth = Dp(10);
        _outer.Panel1.Controls.Add(_todo);
        _outer.Panel2.Controls.Add(_inner);
        _inner.Panel1.Controls.Add(_doing);
        _inner.Panel2.Controls.Add(_done);

        var body = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(Dp(10)),
            BackColor = Theme.Window
        };
        body.Controls.Add(_outer);
        BuildDailyPanel();
        body.Controls.Add(_dailyPanel);

        BuildMenu();
        BuildStatusBar();
        BuildTrayIcon();

        // Daily tasks are added by a timer; a run that was missed while the app was closed is not made up.
        _lastDailyRun = DailySchedule.LastOccurrence(DateTime.Now, _settings.DailyDays, _settings.DailyTimeOfDay)
                        ?? DateTime.MinValue;
        _dailyTimer.Tick += OnDailyTick;
        _dailyTimer.Start();

        // Fill first, then the edge-docked strips.
        Controls.Add(body);
        Controls.Add(_status);
        Controls.Add(_menu);
        MainMenuStrip = _menu;

        RefreshBoard();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    // ---- Construction -------------------------------------------------------

    private static ToolStripMenuItem MakeItem(string text, Keys shortcut, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text);
        if (shortcut != Keys.None) item.ShortcutKeys = shortcut;
        item.Click += onClick;
        return item;
    }

    /// <summary>The single daily column with a "Back to board" button above it (shown by Settings > Change daily tasks).</summary>
    private void BuildDailyPanel()
    {
        var back = new RoundedButton
        {
            Text = "< Back to board",
            Width = Dp(130),
            Height = Dp(30),
            Dock = DockStyle.Left,
            BackColor = Theme.Window
        };
        back.Click += (_, _) => ExitDailyMode();

        _dailyHint.Dock = DockStyle.Fill;
        _dailyHint.TextAlign = ContentAlignment.MiddleLeft;
        _dailyHint.ForeColor = Theme.TextMuted;
        _dailyHint.Padding = new Padding(Dp(12), 0, 0, 0);
        _dailyHint.AutoEllipsis = true;

        var bar = new Panel
        {
            Dock = DockStyle.Top,
            Height = Dp(38),
            Padding = new Padding(0, 0, 0, Dp(8)),
            BackColor = Theme.Window
        };
        bar.Controls.Add(_dailyHint);   // fill first, then the edge-docked button
        bar.Controls.Add(back);

        _dailyPanel.BackColor = Theme.Window;
        _dailyPanel.Controls.Add(_daily);
        _dailyPanel.Controls.Add(bar);
    }

    private void BuildMenu()
    {
        var file = new ToolStripMenuItem("&File");
        var exit = MakeItem("E&xit", Keys.None, (_, _) => ExitApp());
        exit.ShortcutKeyDisplayString = "Alt+F4";
        file.DropDownItems.AddRange(new ToolStripItem[]
        {
            MakeItem("&New card", Keys.Control | Keys.N, (_, _) => AddCard()),
            _saveItem = MakeItem("&Save", Keys.Control | Keys.S, (_, _) => Save()),
            _openItem = MakeItem("&Open...", Keys.Control | Keys.O, (_, _) => OpenBoard()),
            new ToolStripSeparator(),
            MakeItem("Se&ttings...", Keys.None, (_, _) => ShowSettings()),
            new ToolStripSeparator(),
            exit
        });

        _editItem = MakeItem("&Edit card", Keys.F2, (_, _) => EditSelected());
        _deleteItem = MakeItem("&Delete card", Keys.Delete, (_, _) => DeleteSelected());
        var edit = new ToolStripMenuItem("&Edit");
        edit.DropDownItems.AddRange(new ToolStripItem[] { _editItem, _deleteItem });

        var statusBarItem = new ToolStripMenuItem("&Status bar") { Checked = true, CheckOnClick = true };
        statusBarItem.CheckedChanged += (_, _) => _status.Visible = statusBarItem.Checked;
        var view = new ToolStripMenuItem("&View");
        view.DropDownItems.Add(statusBarItem);

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(MakeItem("&About", Keys.None, (_, _) => ShowAbout()));

        _menu.Items.AddRange(new ToolStripItem[] { file, edit, view, help });

        foreach (var top in _menu.Items.OfType<ToolStripMenuItem>())
        {
            if (top.DropDown is ToolStripDropDownMenu dropDown)
            {
                dropDown.ShowImageMargin = false;
                dropDown.ShowCheckMargin = top == view;
            }
        }

        // Right-click menu on a card
        _cardMenu.Items.Add(MakeItem("&Edit card", Keys.None, (_, _) => EditSelected()));
        _cardMenu.Items.Add(MakeItem("&Delete card", Keys.None, (_, _) => DeleteSelected()));
        _cardMenu.ShowImageMargin = false;
    }

    private void BuildStatusBar()
    {
        _status.SizingGrip = false;
        _status.BackColor = Theme.Chrome;
        _message.Spring = true;
        _message.TextAlign = ContentAlignment.MiddleLeft;
        _counts.TextAlign = ContentAlignment.MiddleRight;
        _status.Items.AddRange(new ToolStripItem[] { _message, _counts });
    }

    private void WireColumn(ColumnPanel column)
    {
        column.CardSelected += SelectCard;
        column.CardEditRequested += item =>
        {
            SelectCard(item);
            EditSelected();
        };
        column.EmptyAreaClicked += () => SelectCard(null);
        // Rebuild after the drag operation has fully finished.
        column.CardDropped += (item, status, index) =>
            BeginInvoke((Action)(() =>
            {
                if (column.IsDailyList)
                    MoveDaily(item, index);
                else
                    MoveCard(item, status, index);
            }));
        if (column.Status == CardStatus.Todo)
            column.AddRequested += AddCard;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        AdjustSplitters();
    }

    /// <summary>Start with three equally wide columns.</summary>
    private void AdjustSplitters()
    {
        int min = Dp(180);
        _outer.Panel1MinSize = min;
        _outer.Panel2MinSize = min * 2 + _inner.SplitterWidth;
        _inner.Panel1MinSize = min;
        _inner.Panel2MinSize = min;

        int sw = _outer.SplitterWidth;
        _outer.SplitterDistance = Math.Max(min, (_outer.Width - 2 * sw) / 3);
        _inner.SplitterDistance = Math.Max(min, (_outer.Panel2.Width - sw) / 2);
    }

    // ---- Board state --------------------------------------------------------

    private void RefreshBoard()
    {
        _todo.SetCards(_cards.Where(c => c.Status == CardStatus.Todo), _selected);
        _doing.SetCards(_cards.Where(c => c.Status == CardStatus.Doing), _selected);
        _done.SetCards(_cards.Where(c => c.Status == CardStatus.Done), _selected);
        UpdateChrome();
    }

    private void SelectCard(TaskItem? item)
    {
        _selected = item;
        _todo.SetSelected(item);
        _doing.SetSelected(item);
        _done.SetSelected(item);
        _daily.SetSelected(item);
        UpdateChrome();
    }

    private void UpdateChrome()
    {
        if (_dailyMode)
        {
            int count = _settings.DailyTasks.Count;
            _counts.Text = $"{count} daily {(count == 1 ? "task" : "tasks")}";
            _editItem.Enabled = _selected is not null;
            _deleteItem.Enabled = _selected is not null;
            Text = "Task Board - Daily tasks";
            return;
        }

        int todo = _cards.Count(c => c.Status == CardStatus.Todo);
        int doing = _cards.Count(c => c.Status == CardStatus.Doing);
        int done = _cards.Count(c => c.Status == CardStatus.Done);
        string noun = _cards.Count == 1 ? "card" : "cards";
        _counts.Text = $"{_cards.Count} {noun}  |  {todo} TODO  |  {doing} DOING  |  {done} DONE";

        _editItem.Enabled = _selected is not null;
        _deleteItem.Enabled = _selected is not null;

        Text = "Task Board"
               + (_filePath is null ? "" : " - " + Path.GetFileName(_filePath))
               + (_dirty ? " *" : "");
    }

    private void MarkDirty(string message)
    {
        _dirty = true;
        _message.Text = message;
    }

    /// <summary>
    /// Records a change. Board changes mark the board unsaved; daily task changes belong to the app
    /// settings and are saved straight away.
    /// </summary>
    private void Changed(string message)
    {
        if (!_dailyMode)
        {
            MarkDirty(message);
            return;
        }
        _message.Text = _settings.TrySave() ? message : "Could not save the daily tasks";
    }

    /// <summary>The cards that File > New card, Edit and Delete work on right now.</summary>
    private List<TaskItem> CurrentList => _dailyMode ? _settings.DailyTasks : _cards;

    private void RefreshCurrent()
    {
        if (_dailyMode)
            RefreshDaily();
        else
            RefreshBoard();
    }

    private void RefreshDaily()
    {
        _daily.SetCards(_settings.DailyTasks, _selected);
        UpdateChrome();
    }

    /// <summary>Shows a dialog; the daily timer waits while it is open so it can't change cards underneath it.</summary>
    private DialogResult ShowModal(Form dialog)
    {
        _modalDepth++;
        try
        {
            return dialog.ShowDialog(this);
        }
        finally
        {
            _modalDepth--;
        }
    }

    private bool IsBusy => _modalDepth > 0 || DragContext.Item is not null;

    private static string ColumnName(CardStatus status) => status switch
    {
        CardStatus.Todo => "TODO",
        CardStatus.Doing => "DOING",
        _ => "DONE"
    };

    // ---- Card actions -------------------------------------------------------

    private void AddCard()
    {
        using var dialog = new CardEditorForm(null, KnownCategories(), _dailyMode);
        if (ShowModal(dialog) != DialogResult.OK) return;

        var item = new TaskItem
        {
            Title = dialog.CardTitle,
            Category = dialog.CardCategory,
            Description = dialog.CardDescription,
            Resources = dialog.CardResources.Select(r => r.Clone()).ToList(),
            GitHub = dialog.CardGitHub,
            DueDate = dialog.CardDueDate,
            IsSameDay = dialog.CardIsSameDay,
            Priority = dialog.CardPriority,
            Status = CardStatus.Todo
        };
        CurrentList.Add(item);
        RememberCategory(item.Category);
        _selected = item;
        Changed(_dailyMode
            ? $"Added \"{item.Title}\" to the daily tasks"
            : $"Added \"{item.Title}\" to TODO");
        RefreshCurrent();
    }

    private void EditSelected()
    {
        if (_selected is null) return;

        using var dialog = new CardEditorForm(_selected, KnownCategories(), _dailyMode);
        if (ShowModal(dialog) != DialogResult.OK) return;
        if (_selected is null) return;

        _selected.Title = dialog.CardTitle;
        _selected.Category = dialog.CardCategory;
        _selected.Description = dialog.CardDescription;
        _selected.Resources = dialog.CardResources.Select(r => r.Clone()).ToList();
        _selected.GitHub = dialog.CardGitHub;
        _selected.DueDate = dialog.CardDueDate;
        _selected.IsSameDay = dialog.CardIsSameDay;
        _selected.Priority = dialog.CardPriority;
        RememberCategory(_selected.Category);
        Changed($"Updated \"{_selected.Title}\"");
        RefreshCurrent();
    }

    private void DeleteSelected()
    {
        if (_selected is null) return;

        _modalDepth++;
        DialogResult answer;
        try
        {
            answer = MessageBox.Show(this,
                $"Delete \"{_selected.Title}\"?", _dailyMode ? "Delete daily task" : "Delete card",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        }
        finally
        {
            _modalDepth--;
        }
        if (answer != DialogResult.Yes || _selected is null) return;

        CurrentList.Remove(_selected);
        Changed($"Deleted \"{_selected.Title}\"");
        _selected = null;
        RefreshCurrent();
    }

    private void MoveCard(TaskItem item, CardStatus status, int index)
    {
        if (!_cards.Remove(item)) return;

        var previous = item.Status;
        item.Status = status;
        if (status == CardStatus.Done)
        {
            if (previous != CardStatus.Done) item.CompletedDate = DateTime.Today;
        }
        else
        {
            item.CompletedDate = null;
        }

        // Re-insert at the requested position among this column's cards.
        var column = _cards.Where(c => c.Status == status).ToList();
        if (index >= column.Count)
            _cards.Add(item);
        else
            _cards.Insert(_cards.IndexOf(column[Math.Max(0, index)]), item);

        _selected = item;
        MarkDirty(previous == status
            ? $"Reordered \"{item.Title}\""
            : $"Moved \"{item.Title}\" to {ColumnName(status)}");
        RefreshBoard();
    }

    /// <summary>Reorders a daily task inside the single daily column.</summary>
    private void MoveDaily(TaskItem item, int index)
    {
        var list = _settings.DailyTasks;
        if (!list.Remove(item)) return;
        list.Insert(Math.Clamp(index, 0, list.Count), item);
        _selected = item;
        Changed($"Reordered \"{item.Title}\"");
        RefreshDaily();
    }

    // ---- Daily tasks --------------------------------------------------------

    /// <summary>Settings > Change daily tasks: the single daily column replaces the three board columns.</summary>
    private void EnterDailyMode()
    {
        _dailyMode = true;
        _selected = null;
        _outer.Visible = false;
        _dailyPanel.Visible = true;
        _saveItem.Enabled = false;
        _openItem.Enabled = false;
        _dailyHint.Text = "Cards here are added to TODO "
                          + DailySchedule.Describe(_settings.DailyDays, _settings.DailyTimeOfDay)
                          + ". Change this in File > Settings.";
        RefreshDaily();
    }

    private void ExitDailyMode()
    {
        _dailyMode = false;
        _selected = null;
        _dailyPanel.Visible = false;
        _outer.Visible = true;
        _saveItem.Enabled = true;
        _openItem.Enabled = true;
        RefreshBoard();
    }

    /// <summary>Runs every 15 seconds: adds the daily tasks when a scheduled moment has just passed.</summary>
    private void OnDailyTick(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        var scheduled = DailySchedule.LastOccurrence(now, _settings.DailyDays, _settings.DailyTimeOfDay);
        if (scheduled is { } at && at > _lastDailyRun)
        {
            _lastDailyRun = at;
            // Only act on a moment that has just passed. An older one means the app wasn't running (or the
            // PC was asleep) then, and missed runs are skipped: the next scheduled time is the next run.
            if (now - at <= DailySchedule.Grace)
                _dailyPending = true;
        }

        if (IsBusy) return;

        if (_dailyPending)
        {
            _dailyPending = false;
            AddDailyTasks();
        }
        else if (DateTime.Today != _lastSeenToday)
        {
            _lastSeenToday = DateTime.Today;
            if (!_dailyMode) RefreshBoard();      // "Due today" labels change with the date
        }
    }

    /// <summary>
    /// Puts a fresh copy of every daily task into TODO. Every older copy of those tasks is removed first,
    /// wherever it is on the board (TODO, DOING or DONE).
    /// </summary>
    private void AddDailyTasks()
    {
        var templates = _settings.DailyTasks;
        if (templates.Count == 0) return;

        var ids = templates.Select(t => t.Id).ToHashSet();
        int removed = _cards.RemoveAll(c => c.DailySourceId is { } id && ids.Contains(id));

        var today = DateTime.Today;
        _lastSeenToday = today;
        foreach (var template in templates)
            _cards.Add(template.CreateDailyCopy(today));

        if (!_dailyMode && _selected is not null && !_cards.Contains(_selected))
            _selected = null;

        string noun = templates.Count == 1 ? "task" : "tasks";
        string replaced = removed > 0 ? $" (replaced {removed} older {(removed == 1 ? "copy" : "copies")})" : "";
        MarkDirty($"Added {templates.Count} daily {noun} to TODO{replaced}");
        RefreshBoard();
    }

    // ---- Files --------------------------------------------------------------

    private bool Save()
    {
        if (_filePath is not null) return WriteFile(_filePath);

        using var dialog = new SaveFileDialog
        {
            Title = "Save board",
            Filter = JsonFilter,
            DefaultExt = "json",
            FileName = "board.json"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;

        _filePath = dialog.FileName;
        return WriteFile(_filePath);
    }

    private bool WriteFile(string path)
    {
        try
        {
            BoardFile.Save(path, _cards);
            _dirty = false;
            _message.Text = $"Saved {Path.GetFileName(path)}";
            UpdateChrome();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not save the file.\n\n{ex.Message}", "Task Board",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void OpenBoard()
    {
        if (!ConfirmDiscardChanges()) return;

        using var dialog = new OpenFileDialog { Title = "Open board", Filter = JsonFilter };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var loaded = BoardFile.Load(dialog.FileName);
            _cards.Clear();
            _cards.AddRange(loaded);
            _selected = null;
            _filePath = dialog.FileName;
            _dirty = false;
            _message.Text = $"Opened {Path.GetFileName(dialog.FileName)}";
            RefreshBoard();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            MessageBox.Show(this, $"Could not open the file.\n\n{ex.Message}", "Task Board",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Returns false if the user cancelled.</summary>
    private bool ConfirmDiscardChanges()
    {
        if (!_dirty) return true;

        var answer = MessageBox.Show(this, "Save changes to the board first?", "Task Board",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return answer switch
        {
            DialogResult.Yes => Save(),
            DialogResult.No => true,
            _ => false
        };
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Closing with X (or Alt+F4) hides the app in the tray when that setting is on.
        // File > Exit, the tray menu's Exit, and Windows shutting down always really close it.
        if (!e.Cancel && !_exiting && _settings.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            base.OnFormClosing(e);
            return;
        }

        if (!e.Cancel && !ConfirmDiscardChanges())
            e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _dailyTimer.Stop();
        _dailyTimer.Dispose();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        base.OnFormClosed(e);
    }

    /// <summary>File > Exit: always quits, whatever the tray setting is.</summary>
    private void ExitApp()
    {
        _exiting = true;
        Close();
        _exiting = false;      // still running if the user cancelled the "save changes?" prompt
    }

    // ---- Tray icon ----------------------------------------------------------

    private void BuildTrayIcon()
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        menu.Items.Add(MakeItem("&Open Task Board", Keys.None, (_, _) => RestoreFromTray()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MakeItem("E&xit", Keys.None, (_, _) =>
        {
            RestoreFromTray();
            ExitApp();
        }));

        _trayIcon = new NotifyIcon
        {
            Text = "Task Board",
            Icon = LoadTrayIcon(),
            ContextMenuStrip = menu,
            Visible = false
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreFromTray();
        };
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            if (Environment.ProcessPath is { } path && Icon.ExtractAssociatedIcon(path) is { } icon)
                return icon;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
        }
        return SystemIcons.Application;
    }

    private void HideToTray()
    {
        if (_trayIcon is not null) _trayIcon.Visible = true;
        Hide();
    }

    private void RestoreFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        if (_trayIcon is not null) _trayIcon.Visible = false;
    }

    // ---- Settings and categories --------------------------------------------

    private void ShowSettings()
    {
        using var dialog = new SettingsForm(StartupRegistration.IsEnabled(), _settings.MinimizeToTray,
            _settings.DailyDays, _settings.DailyTimeOfDay);
        if (ShowModal(dialog) != DialogResult.OK) return;

        try
        {
            if (dialog.RunOnStartup != StartupRegistration.IsEnabled())
                StartupRegistration.SetEnabled(dialog.RunOnStartup);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException
                                       or InvalidOperationException)
        {
            MessageBox.Show(this, $"Could not change the startup setting.\n\n{ex.Message}", "Task Board",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        _settings.MinimizeToTray = dialog.MinimizeToTray;
        _settings.DailyDays = dialog.DailyDays;
        _settings.DailyTimeOfDay = dialog.DailyTime;

        // A moment that already passed under the new schedule is not made up retroactively.
        _lastDailyRun = DailySchedule.LastOccurrence(DateTime.Now, _settings.DailyDays, _settings.DailyTimeOfDay)
                        ?? DateTime.MinValue;

        if (_settings.TrySave())
            _message.Text = "Settings saved";
        else
            MessageBox.Show(this, "Could not save the settings file.", "Task Board",
                MessageBoxButtons.OK, MessageBoxIcon.Error);

        if (dialog.OpenDailyTasks)
            EnterDailyMode();
    }

    /// <summary>Remembered categories plus every category used on the current board.</summary>
    private IEnumerable<string> KnownCategories() =>
        _settings.Categories
            .Concat(_cards.Select(c => c.Category))
            .Concat(_settings.DailyTasks.Select(c => c.Category))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase);

    private void RememberCategory(string category)
    {
        if (_settings.RememberCategory(category))
            _settings.TrySave();
    }

    private void ShowAbout()
    {
        MessageBox.Show(this,
            $"Task Board {typeof(MainForm).Assembly.GetName().Version?.ToString(3)}\n\nA three column task board (TODO, DOING, DONE) built with Windows Forms on .NET 10.",
            "About Task Board", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
