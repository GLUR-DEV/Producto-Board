using System.Security;
using DailySchedule = TaskBoard.Core.DailySchedule;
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
    private DateTime _lastSeenToday = DateTime.Today;
    private bool _refreshPending;     // another device changed the board while a dialog or drag was open
    private int _modalDepth;
    private readonly PromptRunner _runner;
    private readonly Core.Autorun _autorun;
    private (Guid Card, Guid Step)? _endedRun;   // what the last notification was about
    private (Guid Card, CardViewForm Form)? _view;
    private readonly RepoWatch _repos = new();
    private readonly Core.PromptQueue _queue = new();
    private PromptQueueForm? _queueForm;
    private MedicationForm? _medication;
    private string _dailyNews = "";   // the last message about daily tasks, which "Saved" does not replace
    private bool _viewing;            // the card view does not hold up the board, so it is not in _modalDepth

    private bool IsBusy => _modalDepth > 0 || DragContext.Item is not null;

    // ---- Refresh ------------------------------------------------------------

    private void OnBoardChanged(bool remote, long version)
    {
        if (!remote && !InvokeRequired) // an autorun changes the board from another thread
        {
            RefreshCurrent();
            UpdateQueue();
        }
        else BeginInvoke(() =>
        {
            UpdateQueue();
            if (IsBusy) _refreshPending = true;
            else RefreshCurrent();
        });
    }

    private void RefreshCurrent()
    {
        _refreshPending = false;
        var board = Store.Snapshot();
        if (_dailyMode)
        {
            var tasks = WithGit(CardMapper.Daily(board));
            _selected = tasks.Find(t => t.Id == _selected?.Id);
            _daily.SetCards(tasks, _selected);
        }
        else
        {
            var todo = WithGit(CardMapper.Column(board, CardStatus.Todo));
            var doing = WithGit(CardMapper.Column(board, CardStatus.Doing));
            var done = WithGit(CardMapper.Column(board, CardStatus.Done));
            _selected = todo.Concat(doing).Concat(done).FirstOrDefault(c => c.Id == _selected?.Id);
            _todo.SetCards(todo, _selected);
            _doing.SetCards(doing, _selected);
            _done.SetCards(done, _selected);
        }
        UpdateChrome();
        RefreshRepos(TimeSpan.FromMinutes(1));
    }

    private List<TaskItem> WithGit(List<TaskItem> items)
    {
        foreach (var item in items) item.Git = _repos.Info(item.Folder, item.GitHub);
        return items;
    }

    /// <summary>Reads the Git info of the cards on screen again where it is older than this. Not while the board is hidden.</summary>
    private void RefreshRepos(TimeSpan age)
    {
        if (!Visible || WindowState == FormWindowState.Minimized) return;
        var board = Store.Snapshot();
        _repos.Refresh((_dailyMode ? board.DailyTasks : board.Cards).Where(c => c.Deleted is null)
            .Select(c => (c.Folder, c.GitHub)), age);
    }

    private void OnReposChanged()
    {
        if (IsDisposed) return;
        foreach (var column in new[] { _todo, _doing, _done, _daily }) column.UpdateGit(t => _repos.Info(t.Folder, t.GitHub));
    }

    /// <summary>Back from an editor or a terminal, where a commit may just have been made.</summary>
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        HideTrayIcon();
        RefreshRepos(TimeSpan.FromSeconds(5));
    }

    /// <summary>Shows, updates or closes the list of prompts that a phone asked for.</summary>
    private void UpdateQueue()
    {
        var pending = _queue.Pending(Store.Snapshot());
        if (pending.Count == 0)
        {
            var empty = _queueForm;
            _queueForm = null; // so closing it does not count as Later
            empty?.Close();
            return;
        }
        if (_queueForm is null)
        {
            var form = _queueForm = new PromptQueueForm();
            form.Run += async item => await _runner.RunAsync(form, item.CardId, item.StepId, newTab: false);
            form.RunInNewTab += async item => await _runner.RunAsync(form, item.CardId, item.StepId, newTab: true);
            form.Dismiss += item => Store.SetStepQueued(item.CardId, item.StepId, false);
            form.Later += item => { _queue.Later(item.StepId); UpdateQueue(); };
            form.FormClosed += (_, _) =>
            {
                if (_queueForm != form) return;
                foreach (var item in form.Items) _queue.Later(item.StepId);
                _queueForm = null;
            };
        }
        _queueForm.SetItems(pending);
        if (!_queueForm.Visible) _queueForm.Show();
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
        _editItem.Enabled = _deleteItem.Enabled = _upItem.Enabled = _downItem.Enabled = _selected is not null;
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
        item.Folder = dialog.CardFolder;
        item.DueDate = dialog.CardDueDate;
        item.IsSameDay = dialog.CardIsSameDay;
        item.Priority = dialog.CardPriority;
    }

    private void AddCard()
    {
        using var dialog = new CardEditorForm(null, KnownCategories(), FolderFor, _dailyMode);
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

    private void ViewCard(Guid id, Guid? step = null)
    {
        if (_viewing || _modalDepth > 0) return;    // the second click of a double click
        var board = Store.Snapshot();
        var card = (_dailyMode ? board.DailyTasks : board.Cards).Find(c => c.Id == id && c.Deleted is null);
        if (card is null) return;

        _viewing = true;
        try
        {
            using var view = new Core.ViewModels.CardPageViewModel(Store, card, _dailyMode, OnUi,
                () => DateOnly.FromDateTime(DateTime.Today), _autorun);
            using var dialog = new CardViewForm(view, Guarded, (form, at, newTab) => _runner.RunAsync(form, id, at, newTab),
                (form, at) => Autorun(form, id, at), _repos);
            _view = (id, dialog);
            if (step is { } wanted) dialog.Shown += (_, _) => dialog.ShowStep(wanted);
            dialog.ShowDialog(this);
            if (view.IsGone) _message.Text = $"\"{view.Card.Title}\" was removed, so its view was closed";
        }
        finally { (_viewing, _view) = (false, null); }
        if (_refreshPending) RefreshCurrent();
        RunDaily();   // it waited for the view to close
    }

    // ---- Autorun --------------------------------------------------------------

    private void Autorun(Form owner, Guid cardId, Guid stepId)
    {
        // Here someone can still pick the folder, which a phone can't
        if (Store.Snapshot().Cards.Find(c => c.Id == cardId && c.Deleted is null) is not { } card
            || _runner.FolderFor(owner, card) is null) return;
        if (_autorun.Start(cardId, stepId) is { } problem) _runner.Show(owner, problem);
    }

    private void OnRunsChanged() => OnUi(() => ClaudeRunner.KeepAwake(_autorun.Active > 0));

    private void OnRunEnded(Core.RunRecord run, string step) => OnUi(() =>
    {
        if (_trayIcon is null || IsDisposed) return;
        string text = Core.RunRules.NoticeText(run, step);
        _endedRun = (run.CardId, run.StepId);
        _trayIcon.Visible = true;
        _trayIcon.ShowBalloonTip(10_000, Core.RunRules.NoticeTitle(run), text.Length > 250 ? Core.Limits.Cut(text, 247) + "..." : text,
            run.State == Core.RunState.Finished ? ToolTipIcon.Info : ToolTipIcon.Warning);
    });

    /// <summary>The notification about a run was clicked.</summary>
    private void OpenEndedRun()
    {
        RestoreFromTray();
        if (_endedRun is not { } run) return;
        if (_view is { } open)
        {
            if (open.Card == run.Card) open.Form.ShowStep(run.Step);
            return;
        }
        if (_modalDepth > 0) return;
        if (_dailyMode) ExitDailyMode();
        ViewCard(run.Card, run.Step);
    }

    /// <summary>False when the person wants to stay because prompts still run.</summary>
    private bool StopRunsBeforeClosing(CloseReason reason)
    {
        int active = _autorun.Active;
        if (active == 0 || reason == CloseReason.WindowsShutDown) return true;
        var answer = DialogResult.No;
        Guarded(() => answer = MessageBox.Show(this, $"{(active == 1 ? "A prompt is" : $"{active} prompts are")} still running or waiting.\n\n"
            + "Exit Task Board and stop " + (active == 1 ? "it" : "them") + "? Changes made so far stay.",
            "Task Board", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2));
        return answer == DialogResult.Yes;
    }

    private void ShowAutorun(Form owner)
    {
        using var dialog = new AutorunForm(_settings, () =>
        {
            if (!_settings.TrySave())
                MessageBox.Show(owner, "Could not save the settings file, so this lasts until Task Board closes.", "Task Board");
            _autorun.SettingsChanged();
        });
        dialog.ShowDialog(owner);
    }

    private void OnUi(Action action)
    {
        if (InvokeRequired) BeginInvoke(action);
        else action();
    }

    private void EditSelected()
    {
        if (_selected is not { } before) return;
        using var dialog = new CardEditorForm(before, KnownCategories(), FolderFor, _dailyMode);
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

    /// <summary>Puts a dragged card in this column, before another card or at the end (null).</summary>
    private void DropCard(TaskItem item, CardStatus status, Guid? before)
    {
        _selected = item;
        if (!Store.PlaceCard(item.Id, before, _dailyMode, _dailyMode ? null : Enum.Parse<Core.CardStatus>(status.ToString()),
                DateOnly.FromDateTime(DateTime.Today))) return;
        Reveal(item.Id);
        _message.Text = item.Status == status ? $"Moved \"{item.Title}\""
            : $"Moved \"{item.Title}\" to {status.ToString().ToUpperInvariant()}";
    }

    private void MoveSelected(bool up)
    {
        if (_selected is not { } card) return;
        bool moved = Store.MoveCard(card.Id, up, _dailyMode);
        if (moved) Reveal(card.Id);
        string end = up ? "first" : "last";
        _message.Text = moved ? $"Moved \"{card.Title}\" {(up ? "up" : "down")}"
            : card.Status == CardStatus.Done ? $"\"{card.Title}\" is already {end}"
            : $"\"{card.Title}\" is already {end} of its priority";
    }

    // ---- Daily tasks --------------------------------------------------------

    private void EnterDailyMode()
    {
        _dailyMode = true;
        _selected = null;
        _outer.Visible = false;
        _dailyPanel.Visible = true;
        var (days, time) = DailySchedule.Of(Store.Snapshot());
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
        RefreshRepos(TimeSpan.FromMinutes(1));
        RunDaily();
        if (IsBusy) return;
        if (_refreshPending || DateTime.Today != _lastSeenToday)
        {
            _lastSeenToday = DateTime.Today;
            RefreshCurrent();
        }
    }

    /// <summary>
    /// Replaces the daily cards when that is due, also when the moment passed while Task Board was closed. Waits while a
    /// dialog or card view is open or a card is dragged; the store remembers that the run is still due.
    /// </summary>
    private void RunDaily()
    {
        if (IsBusy || _viewing) return;
        var now = DateTime.Now;
        if (Store.RunDaily(now) is not { Added: > 0 } run) return;
        string added = $"Added {run.Added} daily {(run.Added == 1 ? "task" : "tasks")} to TODO";
        bool late = now - run.At > DailySchedule.Grace;
        _message.ForeColor = Theme.Text;
        _message.Text = _dailyNews = !late ? added
            : $"{added} late (scheduled for {run.At.ToString(run.At.Date == now.Date ? "h:mm tt" : "dddd h:mm tt")})";
    }

    // ---- Settings and categories --------------------------------------------

    private void ShowSettings()
    {
        var (days, time) = DailySchedule.Of(Store.Snapshot());
        using var dialog = new SettingsForm(StartupRegistration.IsEnabled(), _settings.MinimizeToTray, days, time, ShowPhrases, ShowAutorun,
            Store.MedicationCount(), DeleteMedication);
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
        Store.SetSchedule(dialog.DailyDays, DailySchedule.ToText(dialog.DailyTime));
        _message.Text = _settings.TrySave() ? "Settings saved" : "Could not save the settings file";

        if (dialog.OpenDailyTasks) EnterDailyMode();
    }

    /// <summary>Opens the medication window next to the board, or brings the open one to the front.</summary>
    private void ShowMedication()
    {
        if (_medication is null)
        {
            _medication = new MedicationForm(Store, PhoneNews, _settings, Guarded, OnUi) { Icon = Icon };
            _medication.FormClosed += (_, _) => _medication = null;
            _medication.Place(this);
            _medication.Show(); // without an owner, so it does not stay on top of the board
        }
        if (_medication.WindowState == FormWindowState.Minimized) _medication.WindowState = FormWindowState.Normal;
        _medication.Activate();
    }

    private Core.ViewModels.PhoneNews PhoneNews()
    {
        var phones = _server.Pairing.Devices;
        return new(phones.Count > 0, phones.Max(p => p.LastSync));
    }

    /// <summary>True when the person confirmed and everything was deleted.</summary>
    private bool DeleteMedication(Form owner)
    {
        if (MessageBox.Show(owner, "Delete all medication and its history, here and on your phone?\n\n"
                + "Your phone deletes it the next time it syncs, and stops reminding you. This can't be undone.", "Task Board",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
        Store.RemoveAllMedication();
        return true;
    }

    private void ShowPhrases(Form owner)
    {
        using var phrases = new Core.ViewModels.PhrasesViewModel(Store, OnUi);
        using var dialog = new PhrasesForm(phrases);
        dialog.ShowDialog(owner);
    }

    private string FolderFor(string category) => Core.ProjectFolder.ForCategory(Store.Snapshot(), category);

    private IEnumerable<string> KnownCategories() => Core.KnownCategories.ForPicker(Store.Snapshot());
}
