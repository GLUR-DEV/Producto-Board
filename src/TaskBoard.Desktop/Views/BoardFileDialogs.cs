using System.Text.Json;

namespace TaskBoard;

/// <summary>Import, Export and the first-run question, for the main window to call.</summary>
internal static class BoardFileDialogs
{
    private const string Filter = "Board files (*.json)|*.json|All files (*.*)|*.*";

    public static void FirstRun(IWin32Window owner, BoardSession session)
    {
        var import = new TaskDialogButton("Import a board file");
        var empty = new TaskDialogButton("Start empty");
        var page = new TaskDialogPage
        {
            Caption = "Task Board",
            Heading = "Your board is now saved automatically",
            Text = "Bring in a board file you saved earlier, or start with an empty board.",
            Buttons = { import, empty }
        };
        if (TaskDialog.ShowDialog(owner, page) == import) Import(owner, session);
    }

    public static void Import(IWin32Window owner, BoardSession session)
    {
        using var open = new OpenFileDialog { Filter = Filter, Title = "Import" };
        if (open.ShowDialog(owner) != DialogResult.OK) return;
        using var options = new ImportOptionsForm();
        if (options.ShowDialog(owner) != DialogResult.OK) return;

        Try(owner, "Import failed", () =>
        {
            int skipped = session.Import(open.FileName, options.Cards, options.DailyTasks, options.Schedule);
            if (skipped > 0)
                MessageBox.Show(owner, $"{skipped} record(s) could not be read and were skipped.", "Import",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        });
    }

    public static void Export(IWin32Window owner, BoardSession session)
    {
        using var save = new SaveFileDialog
        {
            Filter = Filter, Title = "Export", FileName = $"board-{DateTime.Now:yyyy-MM-dd}.json"
        };
        if (save.ShowDialog(owner) == DialogResult.OK)
            Try(owner, "Export failed", () => session.Export(save.FileName));
    }

    private static void Try(IWin32Window owner, string title, Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or InvalidDataException or InvalidOperationException or FormatException)
        {
            MessageBox.Show(owner, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

internal sealed class ImportOptionsForm : Form
{
    private readonly CheckBox _cards = new() { Text = "Cards (added as copies)", Checked = true, AutoSize = true };
    private readonly CheckBox _daily = new() { Text = "Daily tasks (added as copies)", AutoSize = true };
    private readonly CheckBox _schedule = new() { Text = "Daily schedule (replaces yours)", AutoSize = true };

    public bool Cards => _cards.Checked;
    public bool DailyTasks => _daily.Checked;
    public bool Schedule => _schedule.Checked;

    public ImportOptionsForm()
    {
        Text = "Choose what to import";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimumSize = new Size(360 * DeviceDpi / 96, 0);

        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false,
            Padding = new Padding(16)
        };
        var ok = MakeButton("Import", DialogResult.OK);
        var cancel = MakeButton("Cancel", DialogResult.Cancel);
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 12, 0, 0) };
        buttons.Controls.AddRange(new Control[] { ok, cancel });
        panel.Controls.AddRange(new Control[] { _cards, _daily, _schedule, buttons });
        Controls.Add(panel);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    private static Button MakeButton(string text, DialogResult result) => new()
    {
        Text = text, DialogResult = result, AutoSize = true,
        FlatStyle = FlatStyle.Flat, BackColor = Theme.ButtonFill, ForeColor = Theme.Text
    };
}
