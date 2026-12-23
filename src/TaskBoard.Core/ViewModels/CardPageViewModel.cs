using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>One step in the card view. Updated in place, so an open prompt stays open.</summary>
public sealed partial class StepRow(Guid id, bool canTick) : ObservableObject
{
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private bool _done;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPrompt), nameof(ShowPrompt))] private string _prompt = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowPrompt))] private bool _isExpanded;

    public Guid Id => id;

    /// <summary>False for a daily task: its steps are ticked on the copies in TODO.</summary>
    public bool CanTick => canTick;
    public bool HasPrompt => Prompt.Length > 0;
    public bool ShowPrompt => IsExpanded && HasPrompt;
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
        }
        StepsTitle = steps.Count == 0 ? "Steps"
            : IsDaily ? $"Steps ({steps.Count})" : $"Steps ({steps.Count(s => s.Done)}/{steps.Count})";
        CanAddStep = steps.Count < Limits.Steps;
        Refreshed?.Invoke();
    }

    public bool AddStep(string text) => _store.AddStep(Id, text, daily: IsDaily) is not null;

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
    public void DeleteStep(Guid stepId) => _store.DeleteStep(Id, stepId, IsDaily);

    /// <summary>An editor for one step, or null when it has gone.</summary>
    public StepEditorViewModel? CreateStepEditor(Guid stepId) =>
        Steps.FirstOrDefault(s => s.Id == stepId) is { } row
            ? new StepEditorViewModel(row.Text, row.Prompt,
                (text, prompt) => _store.EditStep(Id, stepId, text, prompt, IsDaily))
            : null;

    public void Dispose()
    {
        _disposed = true;
        _store.Changed -= OnStoreChanged;
    }
}

/// <summary>Edits the text and prompt of one step.</summary>
public sealed partial class StepEditorViewModel : ObservableObject
{
    private readonly string _oldText, _oldPrompt;
    private readonly Func<string?, string?, bool> _save;

    [ObservableProperty] private string _text;
    [ObservableProperty] private string _prompt;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _error = "";

    /// <param name="save">Gets null for a part that was not edited. Returns false when the step has gone.</param>
    public StepEditorViewModel(string text, string prompt, Func<string?, string?, bool> save) =>
        (_oldText, _oldPrompt, _text, _prompt, _save) = (text, prompt, text, prompt, save);

    public bool HasError => Error.Length > 0;
    public bool HasChanges => Normal(Text) != Normal(_oldText) || Normal(Prompt) != Normal(_oldPrompt);

    partial void OnTextChanged(string value) => Error = "";

    public SaveResult Save()
    {
        if (string.IsNullOrWhiteSpace(Text))
        {
            Error = "Please enter the step.";
            return SaveResult.Invalid;
        }
        return _save(Normal(Text) == Normal(_oldText) ? null : Text, Normal(Prompt) == Normal(_oldPrompt) ? null : Prompt)
            ? SaveResult.Saved : SaveResult.DeletedElsewhere;
    }

    private static string Normal(string? text) => (text ?? "").ReplaceLineEndings("\n").Trim();
}
