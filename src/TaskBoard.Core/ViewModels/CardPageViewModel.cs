using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>One step in the card view. Updated in place, so an open prompt stays open.</summary>
public sealed partial class StepRow(Guid id, bool canTick) : ObservableObject
{
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private bool _done;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPrompt), nameof(ShowPrompt), nameof(HasDetails), nameof(IsPlain))] private string _prompt = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowPrompt))] private bool _isExpanded;
    [ObservableProperty] private bool _isQueued;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasVersion), nameof(HasDetails), nameof(IsPlain))] private string _version = "";

    /// <summary>"Scope", "Code" or empty.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasKind), nameof(HasDetails), nameof(IsPlain))] private string _kindText = "";
    public bool HasVersion => Version.Length > 0;
    public bool HasKind => KindText.Length > 0;

    /// <summary>"Last run 23 Dec, 6:40 pm", or empty.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLastRun))] private string _lastRunText = "";
    public bool HasLastRun => LastRunText.Length > 0;

    public Guid Id => id;

    /// <summary>False for a daily task: its steps are ticked, and their prompts run, on the copies in TODO.</summary>
    public bool CanTick => canTick;
    public bool HasPrompt => Prompt.Length > 0;
    public bool ShowPrompt => IsExpanded && HasPrompt;

    /// <summary>On the phone these go on a second line, under the text.</summary>
    public bool HasDetails => HasVersion || HasKind || HasPrompt;
    public bool IsPlain => !HasDetails;
}

/// <summary>The view of one card or daily task, for both apps. Follows the store; every step change is saved at once.</summary>
public sealed partial class CardPageViewModel : ObservableObject, IDisposable
{
    private readonly BoardStore _store;
    private readonly Action<Action> _onUi;
    private readonly Func<DateOnly> _today;
    private bool _disposed;

    /// <summary>The card as last seen. It stays when the card has gone.</summary>
    [ObservableProperty] private CardRecord _card;
    [ObservableProperty] private CardDisplay _display;
    [ObservableProperty] private string _stepsTitle = "Steps";
    [ObservableProperty] private bool _canAddStep = true;

    /// <summary>The card has a GitHub repository, so a new step gets a version and a kind.</summary>
    [ObservableProperty] private bool _hasGitHub;

    /// <summary>The version for the next new step. Starts with the last one used on this card.</summary>
    [ObservableProperty] private string _newVersion = "";
    [ObservableProperty] private StepKind _newKind = StepPrompt.Kinds[0];

    /// <summary>Why the last new step was not added, or empty.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStepError))] private string _stepError = "";
    public bool HasStepError => StepError.Length > 0;
    partial void OnNewVersionChanged(string value) => StepError = "";

    /// <summary>The card was deleted, here or on another device.</summary>
    [ObservableProperty] private bool _isGone;

    public CardPageViewModel(BoardStore store, CardRecord card, bool daily, Action<Action> onUi, Func<DateOnly> today)
    {
        (_store, _card, IsDaily, _onUi, _today) = (store, card, daily, onUi, today);
        _display = Describe(card);
        store.Changed += OnStoreChanged;
        Refresh();
    }

    public Guid Id => Card.Id;
    public bool IsDaily { get; }
    public string Kind => IsDaily ? "daily task" : "card";
    public ObservableCollection<StepRow> Steps { get; } = [];

    /// <summary>Raised after anything shown may have changed.</summary>
    public event Action? Refreshed;

    private CardDisplay Describe(CardRecord card) => IsDaily ? CardDisplay.FromDaily(card) : CardDisplay.From(card, _today());

    private void OnStoreChanged(bool remote, long version) => _onUi(Refresh);

    private void Refresh()
    {
        if (_disposed) return;
        var board = _store.Snapshot();
        if ((IsDaily ? board.DailyTasks : board.Cards).Find(c => c.Id == Id && c.Deleted is null) is not { } card)
        {
            IsGone = true;
            Refreshed?.Invoke();
            return;
        }
        Card = card;
        Display = Describe(card);
        bool had = HasGitHub;
        HasGitHub = GitHubRepo.IsValid(card.GitHub.Trim());
        if (HasGitHub && !had && string.IsNullOrWhiteSpace(NewVersion)) NewVersion = StepPrompt.LastVersion(card);

        var steps = Core.Steps.Live(card);
        var ids = steps.Select(s => s.Id).ToHashSet();
        for (int i = Steps.Count - 1; i >= 0; i--)
            if (!ids.Contains(Steps[i].Id)) Steps.RemoveAt(i);
        for (int i = 0; i < steps.Count; i++)
        {
            int at = i;
            while (at < Steps.Count && Steps[at].Id != steps[i].Id) at++;
            if (at == Steps.Count) Steps.Insert(i, new StepRow(steps[i].Id, !IsDaily));
            else if (at != i) Steps.Move(at, i);
            (Steps[i].Text, Steps[i].Done, Steps[i].Prompt) = (steps[i].Text, steps[i].Done, steps[i].Prompt);
            (Steps[i].IsQueued, Steps[i].LastRunText) = (steps[i].Queued, LastRun(steps[i].LastRun));
            (Steps[i].Version, Steps[i].KindText) = (steps[i].Version, steps[i].Kind == StepKind.None ? "" : steps[i].Kind.ToString());
        }
        StepsTitle = steps.Count == 0 ? "Steps"
            : IsDaily ? $"Steps ({steps.Count})" : $"Steps ({steps.Count(s => s.Done)}/{steps.Count})";
        CanAddStep = steps.Count < Limits.Steps;
        Refreshed?.Invoke();
    }

    private static string LastRun(DateTimeOffset? at) => at is { } time ? $"Last run {TimeText.DayAndTime(time)}" : "";

    /// <summary>With a GitHub repository the step also gets the version and kind, and for Scope and Code a prompt.</summary>
    public bool AddStep(string text)
    {
        StepError = "";
        text = text.Trim();
        if (!HasGitHub || text.Length == 0) return _store.AddStep(Id, text, daily: IsDaily) is not null;
        string version = (NewVersion ?? "").Trim();
        if (version.Length > 0 && !StepPrompt.IsVersion(version))
        {
            StepError = StepPrompt.VersionError;
            return false;
        }
        string prompt = NewKind == StepKind.None ? "" : StepPrompt.Create(_store.Snapshot(), version, text, NewKind);
        return _store.AddStep(Id, text, prompt, IsDaily, version, NewKind) is not null;
    }

    /// <summary>True when this ticked the last open step of a card that is not in DONE: offer to move it there.</summary>
    public bool SetDone(Guid stepId, bool done)
    {
        if (IsDaily) return false;
        _store.SetStepDone(Id, stepId, done);
        var card = _store.Snapshot().Cards.Find(c => c.Id == Id && c.Deleted is null);
        return done && card is not null && card.Status != CardStatus.Done
            && Core.Steps.Live(card) is { Count: > 0 } steps && steps.All(s => s.Done);
    }

    public void MoveToDone() => _store.SetStatus(Id, CardStatus.Done, _today());
    public void MoveStep(Guid stepId, bool up) => _store.MoveStep(Id, stepId, up, IsDaily);

    /// <summary>Drops a dragged step just before another one, or at the end (null).</summary>
    public void PlaceStep(Guid stepId, Guid? before) => _store.PlaceStep(Id, stepId, before, IsDaily);

    /// <summary>Asks the PC to run the prompt, or takes that back.</summary>
    public void SetQueued(Guid stepId, bool queued)
    {
        if (!IsDaily) _store.SetStepQueued(Id, stepId, queued);
    }

    public void DeleteStep(Guid stepId) => _store.DeleteStep(Id, stepId, IsDaily);

    /// <summary>An editor for one step, or null when it has gone.</summary>
    /// <param name="addPrompt">The person chose Add prompt, so an empty prompt starts filled in.</param>
    public StepEditorViewModel? CreateStepEditor(Guid stepId, bool addPrompt = false) =>
        Core.Steps.Live(Card).Find(s => s.Id == stepId) is { } step
            ? new StepEditorViewModel(_store, step, HasGitHub, addPrompt,
                edit => _store.EditStep(Id, stepId, edit.Text, edit.Prompt, IsDaily, edit.Version, edit.Kind))
            : null;

    public void Dispose()
    {
        _disposed = true;
        _store.Changed -= OnStoreChanged;
    }
}
