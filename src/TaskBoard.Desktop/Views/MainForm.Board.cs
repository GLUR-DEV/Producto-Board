using System.Security;
using TaskBoard.Models;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Everything that reads or changes the board.</summary>
internal sealed partial class MainForm
{
    private readonly BoardSession _session;
    private Core.BoardStore Store => _session.Store;

    private TaskItem? _selected;
    private bool _dailyMode;
    private DateTime _lastDailyRun;
    private DateTime _lastSeenToday = DateTime.Today;
    private string _scheduleKey = "";
    private bool _dailyPending;
    private bool _refreshPending;     // another device changed the board while a dialog or drag was open
    private int _modalDepth;

    private bool IsBusy => _modalDepth > 0 || DragContext.Item is not null;

    // ---- Refresh ------------------------------------------------------------

    private void OnBoardChanged(bool remote, long version)
    {
        if (!remote) RefreshCurrent();
        else BeginInvoke(() =>
        {
            if (IsBusy) _refreshPending = true;
            else RefreshCurrent();
        });
    }

    private void RefreshCurrent()
    {
        _refreshPending = false;
        var board = Store.Snapshot();
        UpdateSchedule(board);
        if (_dailyMode)
        {
            var tasks = CardMapper.Daily(board);
            _selected = tasks.Find(t => t.Id == _selected?.Id);
            _daily.SetCards(tasks, _selected);
        }
        else
        {
            var todo = CardMapper.Column(board, CardStatus.Todo);
            var doing = CardMapper.Column(board, CardStatus.Doing);
            var done = CardMapper.Column(board, CardStatus.Done);
            _selected = todo.Concat(doing).Concat(done).FirstOrDefault(c => c.Id == _selected?.Id);
            _todo.SetCards(todo, _selected);
            _doing.SetCards(doing, _selected);
            _done.SetCards(done, _selected);
        }
        UpdateChrome();
    }

    private void Reveal(Guid id)
    {
        foreach (var column in new[] { _todo, _doing, _done, _daily }) column.Reveal(id);
    }

    private void SelectCard(TaskItem? item)
    {
        _selected = item;
        foreach (var column in new[] { _todo, _doing, _done, _daily }) column.SetSelected(item);
        UpdateChrome();
    }

    private void UpdateChrome()
    {
        var board = Store.Snapshot();
        _editItem.Enabled = _deleteItem.Enabled = _selected is not null;
        Text = _dailyMode ? "Task Board - Daily tasks" : "Task Board";
        if (_dailyMode)
        {
            int tasks = board.DailyTasks.Count(t => t.Deleted is null);
            _counts.Text = $"{tasks} daily {(tasks == 1 ? "task" : "tasks")}";
            return;
        }
        var live = board.Cards.Where(c => c.Deleted is null).ToList();
        int Count(Core.CardStatus s) => live.Count(c => c.Status == s);
        _counts.Text = $"{live.Count} {(live.Count == 1 ? "card" : "cards")}  |  {Count(Core.CardStatus.Todo)} TODO"
            + $"  |  {Count(Core.CardStatus.Doing)} DOING  |  {Count(Core.CardStatus.Done)} DONE";
    }

    /// <summary>A new schedule, from here or a phone, never makes up a moment that already passed.</summary>
    private void UpdateSchedule(Core.BoardDocument board)
    {
        var (days, time) = Schedule(board);
        string key = $"{string.Join(",", days)} {time}";
        if (key == _scheduleKey) return;
        _scheduleKey = key;
        _lastDailyRun = DailySchedule.LastOccurrence(DateTime.Now, days, time) ?? DateTime.MinValue;
    }

    private static (List<DayOfWeek> Days, TimeSpan Time) Schedule(Core.BoardDocument board) =>
        (board.DailyDays.Value ?? DailySchedule.AllDays(),
         TimeSpan.TryParseExact(board.DailyTime.Value, @"hh\:mm", null, out var time) ? time : DailySchedule.DefaultTime);

    private DialogResult ShowModal(Form dialog)
    {
        _modalDepth++;
        try { return dialog.ShowDialog(this); }
        finally { _modalDepth--; }
    }

    private void Guarded(Action action)
    {
        _modalDepth++;
        try { action(); }
        finally { _modalDepth--; }
    }

    // ---- Card actions -------------------------------------------------------

    private static void CopyFrom(CardEditorForm dialog, TaskItem item)
    {
        item.Title = dialog.CardTitle;
        item.Category = dialog.CardCategory;
        item.Description = dialog.CardDescription;
        item.Resources = dialog.CardResources.Select(r => r.Clone()).ToList();
        item.GitHub = dialog.CardGitHub;
        item.DueDate = dialog.CardDueDate;
        item.IsSameDay = dialog.CardIsSameDay;
        item.Priority = dialog.CardPriority;
    }

    private void AddCard()
    {
        using var dialog = new CardEditorForm(null, KnownCategories(), _dailyMode);
        if (ShowModal(dialog) != DialogResult.OK) return;

        var item = new TaskItem { Status = CardStatus.Todo };
        CopyFrom(dialog, item);
        var record = CardMapper.ToRecord(item);
        item.Id = _dailyMode ? Store.AddDaily(record) : Store.AddCard(record);
        Store.AddCategory(item.Category);
        _selected = item;
        RefreshCurrent();
        Reveal(item.Id);
        _message.Text = $"Added \"{item.Title}\" to {(_dailyMode ? "the daily tasks" : "TODO")}";
    }

    private void EditSelected()
    {
        if (_selected is not { } before) return;
        using var dialog = new CardEditorForm(before, KnownCategories(), _dailyMode);
        if (ShowModal(dialog) != DialogResult.OK) return;

        var edited = CardMapper.ToItem(CardMapper.ToRecord(before));
        CopyFrom(dialog, edited);
        if (!Store.Update(CardMapper.ToRecord(before), CardMapper.ToRecord(edited), _dailyMode))
        {
            Guarded(() => MessageBox.Show(this, "This card was deleted on another device, so nothing was saved.",
                "Task Board"));
            RefreshCurrent();
            return;
        }
        Store.AddCategory(edited.Category);
        RefreshCurrent();
        Reveal(edited.Id);
        _message.Text = $"Updated \"{edited.Title}\"";
    }

    private void DeleteSelected()
    {
        if (_selected is not { } card) return;
        var answer = DialogResult.No;
        Guarded(() => answer = MessageBox.Show(this, $"Delete \"{card.Title}\"?",
            _dailyMode ? "Delete daily task" : "Delete card",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2));
        if (answer != DialogResult.Yes) return;

        Store.Delete(card.Id, _dailyMode);
        _message.Text = $"Deleted \"{card.Title}\"";
    }

    /// <summary>Dragging only changes the column; the order is automatic.</summary>
    private void MoveCard(TaskItem item, CardStatus status)
    {
        if (item.Status == status) return;
        _selected = item;
        Store.SetStatus(item.Id, Enum.Parse<Core.CardStatus>(status.ToString()), DateOnly.FromDateTime(DateTime.Today));
        _message.Text = $"Moved \"{item.Title}\" to {status.ToString().ToUpperInvariant()}";
    }

    // ---- Daily tasks --------------------------------------------------------

    private void EnterDailyMode()
    {
        _dailyMode = true;
        _selected = null;
        _outer.Visible = false;
        _dailyPanel.Visible = true;
        var (days, time) = Schedule(Store.Snapshot());
        _dailyHint.Text = $"Cards here are added to TODO {DailySchedule.Describe(days, time)}. "
            + "Change this in File > Settings.";
        RefreshCurrent();
    }

    private void ExitDailyMode()
    {
        _dailyMode = false;
        _selected = null;
        _dailyPanel.Visible = false;
        _outer.Visible = true;
        RefreshCurrent();
    }

    private void OnDailyTick(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        var (days, time) = Schedule(Store.Snapshot());
        if (DailySchedule.LastOccurrence(now, days, time) is { } at && at > _lastDailyRun)
        {
            _lastDailyRun = at;
            if (now - at <= DailySchedule.Grace) _dailyPending = true;
        }
        if (IsBusy) return;

        if (_dailyPending)
        {
            _dailyPending = false;
            _lastSeenToday = DateTime.Today;
            int count = Store.Snapshot().DailyTasks.Count(t => t.Deleted is null);
            if (count == 0) return;
            Store.ReplaceDailyCopies(DateOnly.FromDateTime(DateTime.Today));
            _message.Text = $"Added {count} daily {(count == 1 ? "task" : "tasks")} to TODO";
        }
        else if (_refreshPending || DateTime.Today != _lastSeenToday)
        {
            _lastSeenToday = DateTime.Today;
            RefreshCurrent();
        }
    }

    // ---- Settings and categories --------------------------------------------

    private void ShowSettings()
    {
        var (days, time) = Schedule(Store.Snapshot());
        using var dialog = new SettingsForm(StartupRegistration.IsEnabled(), _settings.MinimizeToTray, days, time);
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
        Store.SetSchedule(dialog.DailyDays, dialog.DailyTime.ToString(@"hh\:mm"));
        _message.Text = _settings.TrySave() ? "Settings saved" : "Could not save the settings file";

        if (dialog.OpenDailyTasks) EnterDailyMode();
    }

    private IEnumerable<string> KnownCategories()
    {
        var board = Store.Snapshot();
        return board.Categories.Where(c => !c.Removed).Select(c => c.Name)
            .Concat(board.Cards.Concat(board.DailyTasks).Where(c => c.Deleted is null).Select(c => c.Category))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
