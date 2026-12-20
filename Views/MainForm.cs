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
    private readonly SplitterHost _outer = new() { Dock = DockStyle.Fill };
    private readonly SplitterHost _inner = new() { Dock = DockStyle.Fill };
    private readonly MenuStrip _menu = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _message = new("Ready");
    private readonly ToolStripStatusLabel _counts = new();
    private readonly ContextMenuStrip _cardMenu = new();

    private ToolStripMenuItem _editItem = null!;
    private ToolStripMenuItem _deleteItem = null!;

    private TaskItem? _selected;
    private string? _filePath;
    private bool _dirty;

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
        foreach (var column in new[] { _todo, _doing, _done })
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

        BuildMenu();
        BuildStatusBar();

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

    private void BuildMenu()
    {
        var file = new ToolStripMenuItem("&File");
        var exit = MakeItem("E&xit", Keys.None, (_, _) => Close());
        exit.ShortcutKeyDisplayString = "Alt+F4";
        file.DropDownItems.AddRange(new ToolStripItem[]
        {
            MakeItem("&New card", Keys.Control | Keys.N, (_, _) => AddCard()),
            MakeItem("&Save", Keys.Control | Keys.S, (_, _) => Save()),
            MakeItem("&Open...", Keys.Control | Keys.O, (_, _) => OpenBoard()),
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
            BeginInvoke((Action)(() => MoveCard(item, status, index)));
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
        UpdateChrome();
    }

    private void UpdateChrome()
    {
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

    private static string ColumnName(CardStatus status) => status switch
    {
        CardStatus.Todo => "TODO",
        CardStatus.Doing => "DOING",
        _ => "DONE"
    };

    // ---- Card actions -------------------------------------------------------

    private void AddCard()
    {
        using var dialog = new CardEditorForm(null);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var item = new TaskItem
        {
            Title = dialog.CardTitle,
            Description = dialog.CardDescription,
            DueDate = dialog.CardDueDate,
            Priority = dialog.CardPriority,
            Status = CardStatus.Todo
        };
        _cards.Add(item);
        _selected = item;
        MarkDirty($"Added \"{item.Title}\" to TODO");
        RefreshBoard();
    }

    private void EditSelected()
    {
        if (_selected is null) return;

        using var dialog = new CardEditorForm(_selected);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _selected.Title = dialog.CardTitle;
        _selected.Description = dialog.CardDescription;
        _selected.DueDate = dialog.CardDueDate;
        _selected.Priority = dialog.CardPriority;
        MarkDirty($"Updated \"{_selected.Title}\"");
        RefreshBoard();
    }

    private void DeleteSelected()
    {
        if (_selected is null) return;

        var answer = MessageBox.Show(this,
            $"Delete \"{_selected.Title}\"?", "Delete card",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;

        _cards.Remove(_selected);
        MarkDirty($"Deleted \"{_selected.Title}\"");
        _selected = null;
        RefreshBoard();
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
        if (!e.Cancel && !ConfirmDiscardChanges())
            e.Cancel = true;
        base.OnFormClosing(e);
    }

    private void ShowAbout()
    {
        MessageBox.Show(this,
            "Task Board\n\nA three column task board (TODO, DOING, DONE) built with Windows Forms on .NET 10.",
            "About Task Board", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
