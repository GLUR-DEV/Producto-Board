using Microsoft.Win32;
using TaskBoard.Models;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Window layout, menus, tray icon and lifetime. The board logic is in MainForm.Board.cs.</summary>
internal sealed partial class MainForm : Form
{
    private readonly ColumnPanel _todo, _doing, _done, _daily;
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
    private readonly DesktopSettings _settings;
    private readonly bool _firstRun;
    private readonly ServerController _server;
    private readonly ToolStripStatusLabel _sync = new("Sync off");
    private IDisposable? _showSignal;
    private NotifyIcon? _trayIcon;
    private ToolStripMenuItem _editItem = null!;
    private ToolStripMenuItem _deleteItem = null!, _upItem = null!, _downItem = null!;
    private bool _exiting;

    public MainForm()
    {
        string board = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TaskBoard", "board.json");
        bool noBoard = !File.Exists(board) && !File.Exists(board + ".bak");
        try
        {
            _session = BoardSession.Open();   // runs the 0.3.1 migration, so load settings after it
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Task Board could not open your board, so nothing was changed.\n\n{ex.Message}",
                "Task Board", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Environment.Exit(1);
            throw;
        }
        _firstRun = noBoard || _session.IsNew;
        _settings = DesktopSettings.Load();
        _server = new ServerController(Store, _settings);
        _runner = new PromptRunner(Store, Guarded);
        _autorun = new Core.Autorun(Store, new ClaudeRunner(),
            () => new(_settings.Autorun, _settings.AutorunPhone, _settings.AutorunModel ?? ""));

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

        _outer.SplitterWidth = _inner.SplitterWidth = Dp(10);
        _outer.Panel1.Controls.Add(_todo);
        _outer.Panel2.Controls.Add(_inner);
        _inner.Panel1.Controls.Add(_doing);
        _inner.Panel2.Controls.Add(_done);

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Dp(10)), BackColor = Theme.Window };
        body.Controls.Add(_outer);
        BuildDailyPanel();
        body.Controls.Add(_dailyPanel);

        BuildMenu();
        BuildStatusBar();
        BuildTrayIcon();

        // Fill first, then the edge-docked strips
        Controls.Add(body);
        Controls.Add(_status);
        Controls.Add(_menu);
        MainMenuStrip = _menu;

        Store.Changed += OnBoardChanged;
        _repos.Changed += OnReposChanged;
        SystemEvents.SessionEnding += OnSessionEnding;
        _session.Autosave.Saved += OnSaved;
        RefreshCurrent();
        _dailyTimer.Tick += OnDailyTick;
        _dailyTimer.Start();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    private static ToolStripMenuItem MakeItem(string text, Keys shortcut, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text);
        if (shortcut != Keys.None) item.ShortcutKeys = shortcut;
        item.Click += onClick;
        return item;
    }

    private void BuildDailyPanel()
    {
        var back = new RoundedButton
        {
            Text = "< Back to board", Width = Dp(130), Height = Dp(30),
            Dock = DockStyle.Left, BackColor = Theme.Window
        };
        back.Click += (_, _) => ExitDailyMode();

        _dailyHint.Dock = DockStyle.Fill;
        _dailyHint.TextAlign = ContentAlignment.MiddleLeft;
        _dailyHint.ForeColor = Theme.TextMuted;
        _dailyHint.Padding = new Padding(Dp(12), 0, 0, 0);
        _dailyHint.AutoEllipsis = true;

        var bar = new Panel
        {
            Dock = DockStyle.Top, Height = Dp(38),
            Padding = new Padding(0, 0, 0, Dp(8)), BackColor = Theme.Window
        };
        bar.Controls.Add(_dailyHint);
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
            new ToolStripSeparator(),
            MakeItem("&Import...", Keys.None, (_, _) => Guarded(() => BoardFileDialogs.Import(this, _session))),
            MakeItem("Ex&port...", Keys.None, (_, _) => Guarded(() => BoardFileDialogs.Export(this, _session))),
            new ToolStripSeparator(),
            MakeItem("S&ync...", Keys.None, (_, _) => ShowSync()),
            MakeItem("Se&ttings...", Keys.None, (_, _) => ShowSettings()),
            new ToolStripSeparator(),
            exit
        });

        _editItem = MakeItem("&Edit card", Keys.F2, (_, _) => EditSelected());
        _deleteItem = MakeItem("&Delete card", Keys.Delete, (_, _) => DeleteSelected());
        var edit = new ToolStripMenuItem("&Edit");
        _upItem = MakeItem("Move &up", Keys.Alt | Keys.Up, (_, _) => MoveSelected(up: true));
        _downItem = MakeItem("Move d&own", Keys.Alt | Keys.Down, (_, _) => MoveSelected(up: false));
        edit.DropDownItems.AddRange(new ToolStripItem[] { _editItem, _upItem, _downItem, _deleteItem });

        var statusBarItem = new ToolStripMenuItem("&Status bar") { Checked = true, CheckOnClick = true };
        statusBarItem.CheckedChanged += (_, _) => _status.Visible = statusBarItem.Checked;
        var view = new ToolStripMenuItem("&View");
        view.DropDownItems.AddRange(new ToolStripItem[]
        {
            MakeItem("&Medication...", Keys.Control | Keys.M, (_, _) => ShowMedication()),
            new ToolStripSeparator(),
            statusBarItem
        });

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(MakeItem("&About", Keys.None, (_, _) => MessageBox.Show(this,
            $"Task Board {typeof(MainForm).Assembly.GetName().Version?.ToString(3)}", "About Task Board")));

        _menu.Items.AddRange(new ToolStripItem[] { file, edit, view, help });
        foreach (var top in _menu.Items.OfType<ToolStripMenuItem>())
        {
            if (top.DropDown is ToolStripDropDownMenu dropDown)
            {
                dropDown.ShowImageMargin = false;
                dropDown.ShowCheckMargin = top == view;
            }
        }

        _cardMenu.Items.Add(MakeItem("&Edit card", Keys.None, (_, _) => EditSelected()));
        var up = MakeItem("Move &up", Keys.None, (_, _) => MoveSelected(up: true));
        var down = MakeItem("Move d&own", Keys.None, (_, _) => MoveSelected(up: false));
        (up.ShortcutKeyDisplayString, down.ShortcutKeyDisplayString) = ("Alt+Up", "Alt+Down");
        _cardMenu.Items.Add(up);
        _cardMenu.Items.Add(down);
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
        _status.Items.AddRange(new ToolStripItem[] { _message, _sync, _counts });
    }

    private void WireColumn(ColumnPanel column)
    {
        column.CardSelected += SelectCard;
        // After the click has finished, because the board can be rebuilt while the view is open
        column.CardViewRequested += item => BeginInvoke(() => ViewCard(item.Id));
        column.EmptyAreaClicked += () => SelectCard(null);
        // Wait until the drag has finished.
        column.CardDropped += (item, status, before) => BeginInvoke(() => DropCard(item, status, before));
        if (column.Status == CardStatus.Todo) column.AddRequested += AddCard;
    }

    private void OnSaved(bool ok)
    {
        if (InvokeRequired) { BeginInvoke(() => OnSaved(ok)); return; }
        // Adding daily tasks saves the board a moment later, and that must not hide the message about them
        if (ok && _dailyNews.Length > 0 && _message.Text == _dailyNews) return;
        _message.Text = ok ? "Saved" : "Not saved, retrying";
        _message.ForeColor = ok ? Theme.Text : Theme.Error;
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
        StartupRegistration.RepairPath();
        _showSignal = SingleInstance.OnShowRequested(() => BeginInvoke(RestoreFromTray));
        _server.Changed += OnServerChanged;
        _autorun.ActiveChanged += OnRunsChanged;
        _autorun.Ended += OnRunEnded;
        _autorun.Open();
        if (_settings.ServerEnabled) _server.Start();
        Guarded(() =>
        {
            if (_session.Warning is { } warning) MessageBox.Show(this, warning, "Task Board");
            if (_firstRun) BoardFileDialogs.FirstRun(this, _session);
        });
        UpdateQueue();
        RunDaily();
    }

    private void AdjustSplitters()
    {
        int min = Dp(180);
        _outer.Panel1MinSize = min;
        _outer.Panel2MinSize = min * 2 + _inner.SplitterWidth;
        _inner.Panel1MinSize = _inner.Panel2MinSize = min;
        int sw = _outer.SplitterWidth;
        _outer.SplitterDistance = Math.Max(min, (_outer.Width - 2 * sw) / 3);
        _inner.SplitterDistance = Math.Max(min, (_outer.Panel2.Width - sw) / 2);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!e.Cancel && !_exiting && _settings.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (_trayIcon is not null) _trayIcon.Visible = true;
            _medication?.Hide();
            Hide();
        }
        else if (!e.Cancel && !StopRunsBeforeClosing(e.CloseReason)) e.Cancel = true;
        else if (!e.Cancel && !_session.Flush() && e.CloseReason != CloseReason.WindowsShutDown)
        {
            e.Cancel = MessageBox.Show(this, "Your latest changes could not be saved. Close anyway?",
                "Task Board", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _showSignal?.Dispose();
        _queueForm?.Close();
        _medication?.Close();
        _server.Changed -= OnServerChanged;
        _autorun.ActiveChanged -= OnRunsChanged;
        _autorun.Ended -= OnRunEnded;
        _autorun.CloseAsync().Wait(TimeSpan.FromSeconds(8)); // Windows ends what is left when this program ends
        _server.Stop();
        _session.Flush(); // a phone may have synced while closing
        _dailyTimer.Dispose();
        SystemEvents.SessionEnding -= OnSessionEnding;
        Store.Changed -= OnBoardChanged;
        _repos.Changed -= OnReposChanged;
        _session.Autosave.Saved -= OnSaved;
        _session.Dispose();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        base.OnFormClosed(e);
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e) => _session.Flush();

    private void ShowSync()
    {
        using var dialog = new SyncForm(_server, _settings);
        ShowModal(dialog);
    }

    private void OnServerChanged()
    {
        if (InvokeRequired) { BeginInvoke(OnServerChanged); return; }
        _sync.Text = !_server.Running ? (_settings.ServerEnabled ? _server.Status : "Sync off")
            : _server.LastSync is { } at ? $"Phone synced {at:HH:mm}" : "Listening";
        _medication?.RefreshNow();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
        _exiting = false;
    }

    private void BuildTrayIcon()
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        menu.Items.Add(MakeItem("&Open Task Board", Keys.None, (_, _) => RestoreFromTray()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(MakeItem("E&xit", Keys.None, (_, _) => { RestoreFromTray(); ExitApp(); }));
        _trayIcon = new NotifyIcon { Text = "Task Board", Icon = LoadTrayIcon(), ContextMenuStrip = menu };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreFromTray();
        };
        _trayIcon.BalloonTipClicked += (_, _) => OpenEndedRun();
        _trayIcon.BalloonTipClosed += (_, _) => HideTrayIcon();
    }

    /// <summary>A notification needs the icon, so it can be there while the window is open. It goes once the person is back.</summary>
    private void HideTrayIcon()
    {
        if (_trayIcon is not null && Visible && ActiveForm is not null) _trayIcon.Visible = false;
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

    private void RestoreFromTray()
    {
        _medication?.Show(); // it was hidden together with the board
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        if (_trayIcon is not null) _trayIcon.Visible = false;
    }
}
