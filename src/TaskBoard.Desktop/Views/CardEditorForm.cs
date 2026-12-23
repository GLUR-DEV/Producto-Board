using GitHubRepo = TaskBoard.Core.GitHubRepo;
using TaskBoard.Models;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Dialog used for "New card", "Edit card" and the same dialogs for daily tasks.</summary>
internal sealed class CardEditorForm : Form
{
    /// <summary>One resource link line: label box, address box and the + / × button.</summary>
    private sealed record LinkRow(TableLayoutPanel Panel, TextBox Label, TextBox Url, RoundedButton Button);

    private readonly TaskItem? _existing;
    private readonly TextBox _title = new();
    private readonly ComboBox _category = new();
    private readonly TextBox _description = new();
    private readonly TableLayoutPanel _links = new();
    private readonly List<LinkRow> _rows = new();
    private readonly ContextMenuStrip _browseMenu = new();
    private TextBox? _browseTarget;
    private readonly TextBox _gitHub = new();
    private readonly TextBox _folder = new();
    private string _suggestedFolder = "";
    private readonly DateTimePicker _due = new();
    private readonly DarkCheckBox _sameDay = new();
    private readonly ComboBox _priority = new();
    private readonly Label _error = new();
    private readonly RoundedButton _save = new();
    private readonly RoundedButton _cancel = new();
    private List<ResourceLink> _resources = new();

    /// <param name="existing">The card to edit, or null for a new one.</param>
    /// <param name="categories">Categories offered in the drop-down.</param>
    /// <param name="dailyTask">True when editing the daily task list: the due choice is fixed to "Due today".</param>
    /// <param name="folderFor">The project folder to suggest for a new card in a category.</param>
    public CardEditorForm(TaskItem? existing, IEnumerable<string> categories, Func<string, string> folderFor, bool dailyTask = false)
    {
        _existing = existing;
        string kind = dailyTask ? "daily task" : "card";
        Text = (existing is null ? "New " : "Edit ") + kind;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        // Inputs
        StyleText(_title);
        _title.MaxLength = 80;
        _title.Text = existing?.Title ?? "";
        _title.TextChanged += (_, _) => _error.Text = "";

        // Category: pick one of the remembered categories or type a new one.
        _category.DropDownStyle = ComboBoxStyle.DropDown;
        _category.FlatStyle = FlatStyle.Flat;
        _category.BackColor = Theme.Field;
        _category.ForeColor = Theme.Text;
        _category.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _category.Margin = new Padding(0, 0, 0, Dp(10));
        _category.MaxLength = 30;
        _category.Items.AddRange(categories
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase)
            .Cast<object>()
            .ToArray());
        _category.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        _category.AutoCompleteSource = AutoCompleteSource.ListItems;
        _category.Text = existing?.Category ?? "";
        _category.TextChanged += (_, _) => _error.Text = "";

        StyleText(_description);
        _description.Multiline = true;
        _description.AcceptsReturn = true;
        _description.ScrollBars = ScrollBars.Vertical;
        _description.Dock = DockStyle.Fill;
        _description.Text = existing?.Description ?? "";

        // Browse menu shared by every resource line: choose a file or a folder.
        _browseMenu.Renderer = new DarkToolStripRenderer();
        _browseMenu.ShowImageMargin = false;
        _browseMenu.Items.Add("Choose file...", null, (_, _) => BrowseFile());
        _browseMenu.Items.Add("Choose folder...", null, (_, _) => BrowseFolder());

        // Resources: one line to start with, a + at its end adds more (up to five).
        _links.ColumnCount = 1;
        _links.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _links.AutoSize = true;
        _links.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _links.Dock = DockStyle.Fill;
        _links.Margin = new Padding(0, 0, 0, Dp(4));
        var saved = existing?.Resources ?? new List<ResourceLink>();
        foreach (var link in saved.Take(ResourceLink.MaxPerCard))
            AddLinkRow(link.Label, link.Url);
        if (_rows.Count == 0) AddLinkRow("", "");
        RelayoutLinks();

        StyleText(_gitHub);
        _gitHub.MaxLength = 140;
        _gitHub.PlaceholderText = "owner/repo";
        _gitHub.Text = existing?.GitHub ?? "";
        _gitHub.TextChanged += (_, _) => _error.Text = "";

        // Project folder: where prompts are run. A new card takes over that of its category until another is typed.
        StyleText(_folder);
        _folder.MaxLength = Core.Limits.Folder;
        _folder.PlaceholderText = "C:\\Code\\project";
        _folder.Text = existing?.Folder ?? "";
        _folder.Margin = new Padding(0, 0, Dp(6), 0);
        _folder.TextChanged += (_, _) => _error.Text = "";
        if (existing is null)
            _category.TextChanged += (_, _) =>
            {
                if (_folder.Text.Trim() == _suggestedFolder) _folder.Text = _suggestedFolder = folderFor(_category.Text);
            };
        var browseFolder = new RoundedButton { Text = "Browse", Width = Dp(58), Height = Dp(24), Anchor = AnchorStyles.None, Margin = Padding.Empty };
        browseFolder.Click += (_, _) => { _browseTarget = _folder; BrowseFolder(); };
        var folderRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Height = Dp(26), Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Dp(8)) };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dp(58)));
        folderRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        folderRow.Controls.Add(_folder, 0, 0);
        folderRow.Controls.Add(browseFolder, 1, 0);

        _due.Format = DateTimePickerFormat.Custom;
        _due.CustomFormat = "dd MMM yyyy";
        _due.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _due.Margin = new Padding(0, 0, Dp(8), 0);
        _due.CalendarMonthBackground = Theme.Card;
        _due.CalendarForeColor = Theme.Text;
        _due.CalendarTitleBackColor = Theme.Accent;
        _due.CalendarTitleForeColor = Color.White;
        _due.Value = Clamp(existing?.DueDate ?? DateTime.Today);

        // Same day / daily: due the day the card is created, instead of a chosen date.
        _sameDay.Text = "Same day / daily card (due the day it is created)";
        _sameDay.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _sameDay.Margin = new Padding(0, 0, 0, Dp(6));
        _sameDay.Checked = existing?.IsSameDay ?? false;
        if (dailyTask)
        {
            _sameDay.Text = "Added to TODO every day as \"Due today\"";
            _sameDay.Checked = true;
            _sameDay.Enabled = false;
        }
        _due.Enabled = !_sameDay.Checked;
        if (_sameDay.Checked) _due.Value = Clamp(SameDayDate());
        _sameDay.CheckedChanged += (_, _) =>
        {
            _due.Enabled = !_sameDay.Checked;
            if (_sameDay.Checked) _due.Value = Clamp(SameDayDate());
        };

        _priority.DropDownStyle = ComboBoxStyle.DropDownList;
        _priority.FlatStyle = FlatStyle.Flat;
        _priority.BackColor = Theme.Field;
        _priority.ForeColor = Theme.Text;
        _priority.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _priority.Margin = new Padding(Dp(8), 0, 0, 0);
        _priority.Items.AddRange(new object[] { Priority.High, Priority.Medium, Priority.Low });
        _priority.SelectedItem = existing?.Priority ?? Priority.Medium;

        _error.AutoSize = true;
        _error.ForeColor = Theme.Error;
        _error.Margin = new Padding(0, Dp(4), 0, 0);

        // Buttons
        _save.Text = "Save";
        _save.Primary = true;
        _save.Width = Dp(88);
        _save.Margin = new Padding(Dp(8), 0, 0, 0);
        _save.Click += (_, _) => Confirm();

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
        buttons.Controls.Add(_save);      // right-most
        buttons.Controls.Add(_cancel);

        // Due date + priority side by side
        var pair = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 2,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, Dp(6))
        };
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        pair.Controls.Add(MakeLabel("Due date", new Padding(0, 0, 0, Dp(4))), 0, 0);
        pair.Controls.Add(MakeLabel("Priority", new Padding(Dp(8), 0, 0, Dp(4))), 1, 0);
        pair.Controls.Add(_due, 0, 1);
        pair.Controls.Add(_priority, 1, 1);

        // Layout: Title, Category, Description, Resources, GitHub, Project folder, Due date + Priority, same day, error, buttons
        const int rows = 16;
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
        {
            root.RowStyles.Add(row switch
            {
                5 => new RowStyle(SizeType.Absolute, Dp(96)),
                rows - 1 => new RowStyle(SizeType.Percent, 100),
                _ => new RowStyle(SizeType.AutoSize)
            });
        }

        root.Controls.Add(MakeLabel("Title", new Padding(0, 0, 0, Dp(4))), 0, 0);
        root.Controls.Add(_title, 0, 1);
        root.Controls.Add(MakeLabel("Category", new Padding(0, 0, 0, Dp(4))), 0, 2);
        root.Controls.Add(_category, 0, 3);
        root.Controls.Add(MakeLabel("Description", new Padding(0, 0, 0, Dp(4))), 0, 4);
        root.Controls.Add(_description, 0, 5);
        root.Controls.Add(MakeLabel("Resources (optional, up to 5): web links or file/folder paths", new Padding(0, Dp(10), 0, Dp(4))), 0, 6);
        root.Controls.Add(_links, 0, 7);
        root.Controls.Add(MakeLabel("GitHub (optional)", new Padding(0, 0, 0, Dp(4))), 0, 8);
        root.Controls.Add(_gitHub, 0, 9);
        root.Controls.Add(MakeLabel("Project folder (optional): where this card's prompts are run", new Padding(0, 0, 0, Dp(4))), 0, 10);
        root.Controls.Add(folderRow, 0, 11);
        root.Controls.Add(pair, 0, 12);
        root.Controls.Add(_sameDay, 0, 13);
        root.Controls.Add(_error, 0, 14);
        root.Controls.Add(buttons, 0, 15);
        Controls.Add(root);

        // Room for the fields above plus one line per resource link (the form grows and shrinks with them).
        ClientSize = new Size(Dp(520), Dp(622) + (_rows.Count - 1) * LinkRowHeight);

        AcceptButton = _save;
        CancelButton = _cancel;
    }

    public string CardTitle => _title.Text.Trim();
    public string CardCategory => _category.Text.Trim();
    public string CardDescription => _description.Text.Trim();

    /// <summary>The resource links with a label and an address (valid once the dialog returned OK).</summary>
    public IReadOnlyList<ResourceLink> CardResources => _resources;

    public string CardGitHub => _gitHub.Text.Trim();
    public string CardFolder => ResourceOpener.Clean(_folder.Text);

    /// <summary>True when the card is a "same day / daily" card instead of one with a chosen due date.</summary>
    public bool CardIsSameDay => _sameDay.Checked;

    /// <summary>The chosen date, or for a same day card the day it was created (today for a new card).</summary>
    public DateTime CardDueDate => _sameDay.Checked ? SameDayDate() : _due.Value.Date;

    public Priority CardPriority => _priority.SelectedItem is Priority p ? p : Priority.Medium;

    private int Dp(int value) => LogicalToDeviceUnits(value);

    private int LinkRowHeight => Dp(30);

    /// <summary>A same day card keeps the day it was created; anything else becomes due today.</summary>
    private DateTime SameDayDate() => _existing is { IsSameDay: true } ? _existing.DueDate.Date : DateTime.Today;

    private DateTime Clamp(DateTime value) =>
        value < _due.MinDate ? _due.MinDate : value > _due.MaxDate ? _due.MaxDate : value;

    private Label MakeLabel(string text, Padding margin) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Theme.TextMuted,
        Margin = margin
    };

    private void StyleText(TextBox box)
    {
        box.BackColor = Theme.Field;
        box.ForeColor = Theme.Text;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        box.Margin = new Padding(0, 0, 0, Dp(10));
    }

    // ---- Resource link lines ------------------------------------------------

    private TextBox MakeLinkBox(int maxLength, string text, string placeholder)
    {
        var box = new TextBox
        {
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, Dp(6), 0),
            MaxLength = maxLength,
            PlaceholderText = placeholder,
            Text = text
        };
        box.TextChanged += (_, _) => _error.Text = "";
        return box;
    }

    /// <summary>Creates one line (not yet placed): label, address, Browse. The first line ends in +, the others in ×.</summary>
    private void AddLinkRow(string label, string url)
    {
        var labelBox = MakeLinkBox(ResourceLink.MaxLabelLength, label, "Label");
        var urlBox = MakeLinkBox(ResourceLink.MaxUrlLength, url, "https://example.com or C:\\file");

        var browse = new RoundedButton
        {
            Text = "Browse",
            Width = Dp(58),
            Height = Dp(24),
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, 0, Dp(6), 0)
        };
        browse.Click += (_, _) =>
        {
            _browseTarget = urlBox;
            _browseMenu.Show(browse, new Point(0, browse.Height));
        };

        var button = new RoundedButton
        {
            Text = _rows.Count == 0 ? "+" : "\u00D7",
            Width = Dp(30),
            Height = Dp(24),
            Anchor = AnchorStyles.None,
            Margin = Padding.Empty
        };
        button.Click += OnLinkButton;

        var panel = new TableLayoutPanel
        {
            ColumnCount = 4,
            RowCount = 1,
            Height = LinkRowHeight,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dp(64)));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dp(30)));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(labelBox, 0, 0);
        panel.Controls.Add(urlBox, 1, 0);
        panel.Controls.Add(browse, 2, 0);
        panel.Controls.Add(button, 3, 0);

        button.Tag = panel;
        _rows.Add(new LinkRow(panel, labelBox, urlBox, button));
    }

    /// <summary>Places the lines in order; the + on the first line is hidden once all five are in use.</summary>
    private void RelayoutLinks()
    {
        _links.SuspendLayout();
        _links.Controls.Clear();
        _links.RowStyles.Clear();
        _links.RowCount = _rows.Count;
        for (int i = 0; i < _rows.Count; i++)
        {
            _links.RowStyles.Add(new RowStyle(SizeType.Absolute, LinkRowHeight));
            _links.Controls.Add(_rows[i].Panel, 0, i);
        }
        _rows[0].Button.Visible = _rows.Count < ResourceLink.MaxPerCard;
        _links.ResumeLayout(true);
    }

    private void OnLinkButton(object? sender, EventArgs e)
    {
        if (sender is not RoundedButton { Tag: Control panel }) return;
        var row = _rows.FirstOrDefault(r => ReferenceEquals(r.Panel, panel));
        if (row is null) return;

        if (ReferenceEquals(row, _rows[0]))
        {
            if (_rows.Count >= ResourceLink.MaxPerCard) return;
            AddLinkRow("", "");
            RelayoutLinks();
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + LinkRowHeight);
            _rows[^1].Label.Focus();
        }
        else
        {
            _rows.Remove(row);
            RelayoutLinks();
            row.Panel.Dispose();
            ClientSize = new Size(ClientSize.Width, ClientSize.Height - LinkRowHeight);
        }
    }

    // ---- Browse -------------------------------------------------------------

    /// <summary>A folder to start the picker in: the folder typed in the box, or the one holding the typed file.</summary>
    private string? StartFolder()
    {
        string? path = ResourceOpener.ResolvePath(_browseTarget?.Text);
        if (path is null) return null;
        if (Directory.Exists(path)) return path;
        string? parent = Path.GetDirectoryName(path);
        return parent is not null && Directory.Exists(parent) ? parent : null;
    }

    private void BrowseFile()
    {
        if (_browseTarget is null) return;
        using var dialog = new OpenFileDialog { Title = "Choose a file", DereferenceLinks = false };
        if (StartFolder() is { } start) dialog.InitialDirectory = start;
        if (dialog.ShowDialog(this) == DialogResult.OK) _browseTarget.Text = dialog.FileName;
    }

    private void BrowseFolder()
    {
        if (_browseTarget is null) return;
        using var dialog = new FolderBrowserDialog { Description = "Choose a folder", UseDescriptionForTitle = true };
        if (StartFolder() is { } start) dialog.SelectedPath = start;
        if (dialog.ShowDialog(this) == DialogResult.OK) _browseTarget.Text = dialog.SelectedPath;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _browseMenu.Dispose();
        base.OnFormClosed(e);
    }

    // ---- Saving -------------------------------------------------------------

    private void Confirm()
    {
        if (string.IsNullOrWhiteSpace(_title.Text))
        {
            _error.Text = "Please enter a title.";
            _title.Focus();
            return;
        }
        if (string.IsNullOrWhiteSpace(_category.Text))
        {
            _error.Text = "Please choose or type a category.";
            _category.Focus();
            return;
        }

        var links = new List<ResourceLink>();
        foreach (var row in _rows)
        {
            string label = row.Label.Text.Trim();
            string url = ResourceOpener.Clean(row.Url.Text);          // surrounding quotes are dropped
            if (label.Length == 0 && url.Length == 0) continue;      // an empty line is simply ignored
            if (label.Length == 0)
            {
                _error.Text = "Give each resource link a label.";
                row.Label.Focus();
                return;
            }
            if (url.Length == 0)
            {
                _error.Text = "Give each resource link an address.";
                row.Url.Focus();
                return;
            }
            // Only the text is checked: a path to a file or folder that doesn't exist is saved anyway,
            // and the error appears when the resource is clicked.
            if (!ResourceOpener.IsValidTarget(url))
            {
                _error.Text = "Use an http(s):// link or a full file or folder path (like C:\\Docs\\file.txt).";
                row.Url.Focus();
                return;
            }
            links.Add(new ResourceLink { Label = label, Url = url });
        }

        if (CardGitHub.Length > 0 && !GitHubRepo.IsValid(CardGitHub))
        {
            _error.Text = "GitHub must look like owner/repo (for example dotnet/winforms).";
            _gitHub.Focus();
            return;
        }

        if (CardFolder.Length > 0 && !Core.ProjectFolder.IsValid(CardFolder))
        {
            _error.Text = Core.ProjectFolder.Invalid;
            _folder.Focus();
            return;
        }

        _resources = links;
        DialogResult = DialogResult.OK;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
        Theme.ApplyControlTheme(_category, "DarkMode_CFD");
        Theme.ApplyControlTheme(_priority, "DarkMode_CFD");
        Theme.ApplyControlTheme(_description, "DarkMode_Explorer");
    }
}
