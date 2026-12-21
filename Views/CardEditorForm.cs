using TaskBoard.Models;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Dialog used for both "New card" and "Edit card".</summary>
internal sealed class CardEditorForm : Form
{
    private readonly TextBox _title = new();
    private readonly ComboBox _category = new();
    private readonly TextBox _description = new();
    private readonly TextBox _gitHub = new();
    private readonly DateTimePicker _due = new();
    private readonly ComboBox _priority = new();
    private readonly Label _error = new();
    private readonly RoundedButton _save = new();
    private readonly RoundedButton _cancel = new();

    public CardEditorForm(TaskItem? existing, IEnumerable<string> categories)
    {
        Text = existing is null ? "New card" : "Edit card";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(420), Dp(470));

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

        StyleText(_gitHub);
        _gitHub.MaxLength = 140;
        _gitHub.PlaceholderText = "owner/repo";
        _gitHub.Text = existing?.GitHub ?? "";
        _gitHub.TextChanged += (_, _) => _error.Text = "";

        _due.Format = DateTimePickerFormat.Custom;
        _due.CustomFormat = "dd MMM yyyy";
        _due.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _due.Margin = new Padding(0, 0, Dp(8), 0);
        _due.CalendarMonthBackground = Theme.Card;
        _due.CalendarForeColor = Theme.Text;
        _due.CalendarTitleBackColor = Theme.Accent;
        _due.CalendarTitleForeColor = Color.White;
        _due.Value = Clamp(existing?.DueDate ?? DateTime.Today);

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

        // Layout: Title, Category, Description, GitHub, Due date + Priority, error, buttons
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 11,
            Padding = new Padding(Dp(18)),
            BackColor = Theme.Window
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 11; row++)
        {
            root.RowStyles.Add(row switch
            {
                5 => new RowStyle(SizeType.Absolute, Dp(96)),
                10 => new RowStyle(SizeType.Percent, 100),
                _ => new RowStyle(SizeType.AutoSize)
            });
        }

        root.Controls.Add(MakeLabel("Title", new Padding(0, 0, 0, Dp(4))), 0, 0);
        root.Controls.Add(_title, 0, 1);
        root.Controls.Add(MakeLabel("Category", new Padding(0, 0, 0, Dp(4))), 0, 2);
        root.Controls.Add(_category, 0, 3);
        root.Controls.Add(MakeLabel("Description", new Padding(0, 0, 0, Dp(4))), 0, 4);
        root.Controls.Add(_description, 0, 5);
        root.Controls.Add(MakeLabel("GitHub (optional)", new Padding(0, 0, 0, Dp(4))), 0, 6);
        root.Controls.Add(_gitHub, 0, 7);
        root.Controls.Add(pair, 0, 8);
        root.Controls.Add(_error, 0, 9);
        root.Controls.Add(buttons, 0, 10);
        Controls.Add(root);

        AcceptButton = _save;
        CancelButton = _cancel;
    }

    public string CardTitle => _title.Text.Trim();
    public string CardCategory => _category.Text.Trim();
    public string CardDescription => _description.Text.Trim();
    public string CardGitHub => _gitHub.Text.Trim();
    public DateTime CardDueDate => _due.Value.Date;
    public Priority CardPriority => _priority.SelectedItem is Priority p ? p : Priority.Medium;

    private int Dp(int value) => LogicalToDeviceUnits(value);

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
        if (CardGitHub.Length > 0 && !GitHubRepo.IsValid(CardGitHub))
        {
            _error.Text = "GitHub must look like owner/repo (for example dotnet/winforms).";
            _gitHub.Focus();
            return;
        }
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
