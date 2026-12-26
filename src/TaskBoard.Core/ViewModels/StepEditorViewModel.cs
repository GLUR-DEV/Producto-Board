using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>A saved phrase as a tick box under the prompt.</summary>
public sealed partial class PhraseTick(PhraseRecord phrase) : ObservableObject
{
    [ObservableProperty] private bool _isOn;

    public Guid Id => phrase.Id;
    public string Name => phrase.Name;
    public string Text => phrase.Text;
}

/// <summary>What was changed in the step editor. Null for a part that was not edited.</summary>
public sealed record StepEdit(string? Text, string? Prompt, string? Version, StepKind? Kind);

/// <summary>Edits the text and prompt of one step, and its version and kind.</summary>
public sealed partial class StepEditorViewModel : ObservableObject
{
    private readonly BoardStore _store;
    private readonly string _oldText, _oldPrompt, _shownPrompt, _oldVersion;
    private readonly StepKind _oldKind;
    private readonly Func<StepEdit, bool> _save;
    private string _promptVersion;   // the version that the prompt was last given
    private string? _created;        // the prompt as it was filled in here, while the person has not touched it

    [ObservableProperty] private string _text;
    [ObservableProperty] private string _prompt;
    [ObservableProperty] private string _version;
    [ObservableProperty] private StepKind _kind;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _error = "";
    [ObservableProperty] private bool _canSavePhrase;

    /// <param name="addPrompt">Fills an empty prompt with the step's text and the phrases that are on by default.</param>
    /// <param name="hasGitHub">The card has a GitHub repository.</param>
    /// <param name="save">Returns false when the step has gone.</param>
    public StepEditorViewModel(BoardStore store, StepRecord step, bool hasGitHub, bool addPrompt, Func<StepEdit, bool> save)
    {
        (_store, _save) = (store, save);
        (_oldText, _oldPrompt, _oldVersion, _oldKind) = (step.Text, step.Prompt, step.Version, step.Kind);
        (_text, _prompt, _version, _kind, _promptVersion) = (step.Text, step.Prompt, step.Version, step.Kind, step.Version);
        HasVersionAndKind = hasGitHub || step.Version.Length > 0 || step.Kind != StepKind.None;
        ReloadPhrases();
        if (addPrompt && step.Prompt.Length == 0) CreatePrompt();
        _shownPrompt = Prompt;
    }

    /// <summary>Also true for a step that got them before the repository was taken off the card, so they can be cleared.</summary>
    public bool HasVersionAndKind { get; }

    /// <summary>The saved phrases. One is on while the prompt holds it as an unchanged line.</summary>
    public ObservableCollection<PhraseTick> Phrases { get; } = [];

    private List<string> Texts => Phrases.Select(p => p.Text).ToList();
    public bool HasError => Error.Length > 0;
    public bool HasChanges => Normal(Text) != Normal(_oldText) || Normal(Prompt) != Normal(_shownPrompt)
        || Normal(Version) != _oldVersion || Kind != _oldKind;

    partial void OnTextChanged(string value) => Error = "";

    partial void OnPromptChanged(string value)
    {
        Error = "";
        RefreshTicks();
    }

    private void CreatePrompt() => Prompt = _created = StepPrompt.Create(_store.Snapshot(), _promptVersion, Normal(Text), Kind);

    /// <summary>Changes made here to a prompt that was filled in here do not count as the person's own.</summary>
    private void ChangePrompt(string next)
    {
        bool untouched = _created is not null && Normal(Prompt) == Normal(_created);
        Prompt = next;
        if (untouched) _created = next;
    }

    /// <summary>The prompt follows once the version is complete, not while it is being typed.</summary>
    partial void OnVersionChanged(string value)
    {
        Error = "";
        string version = Normal(value);
        if (version == _promptVersion || (version.Length > 0 && !StepPrompt.IsVersion(version))) return;
        ChangePrompt(StepPrompt.ChangeVersion(Prompt ?? "", _promptVersion, version, _oldText, Text ?? ""));
        _promptVersion = version;
    }

    /// <summary>Swaps the phrase of the old kind for that of the new one. An edited phrase is left.</summary>
    partial void OnKindChanged(StepKind oldValue, StepKind newValue)
    {
        Error = "";
        string now = Prompt ?? "";
        if (Normal(now).Length == 0)
        {
            if (newValue != StepKind.None) CreatePrompt();
            return;
        }
        if (newValue == StepKind.None && _created is not null && Normal(now) == Normal(_created))
        {
            (Prompt, _created) = ("", null); // back to a step without a prompt
            return;
        }
        var board = _store.Snapshot();
        if (Core.Phrases.Of(oldValue, board) is { OnByDefault: false } old) now = Core.Phrases.Remove(now, old.Text);
        if (Core.Phrases.Of(newValue, board) is { } phrase) now = Core.Phrases.Add(now, phrase.Text, Texts);
        if (TooLong(now)) Error = TooLongError;
        else ChangePrompt(now);
    }

    private static readonly string TooLongError = $"The prompt would be longer than {Limits.Prompt:N0} characters.";

    /// <summary>Counted with Windows line breaks, as the PC's text box does.</summary>
    private static bool TooLong(string prompt) => prompt.ReplaceLineEndings("\r\n").Length > Limits.Prompt;

    private void RefreshTicks()
    {
        foreach (var phrase in Phrases) phrase.IsOn = Core.Phrases.IsIn(Prompt ?? "", phrase.Text);
    }

    /// <summary>Call after a phrase was saved from the editor.</summary>
    public void ReloadPhrases()
    {
        var live = Core.Phrases.Live(_store.Snapshot());
        Phrases.Clear();
        foreach (var phrase in live) Phrases.Add(new PhraseTick(phrase));
        CanSavePhrase = live.Count < Limits.Phrases;
        RefreshTicks();
    }

    public PhraseEditorViewModel CreatePhraseEditor() => new(_store, null);

    /// <summary>Puts the phrase at the end of the prompt, or takes it out again.</summary>
    public void SetPhrase(PhraseTick phrase, bool on)
    {
        string now = Prompt ?? "";
        string next = on ? Core.Phrases.Add(now, phrase.Text, Texts) : Core.Phrases.Remove(now, phrase.Text);
        if (on && TooLong(next))
        {
            Error = TooLongError;
            return;
        }
        Prompt = next;
    }

    public SaveResult Save()
    {
        if (string.IsNullOrWhiteSpace(Text))
        {
            Error = "Please enter the step.";
            return SaveResult.Invalid;
        }
        string version = Normal(Version);
        if (version.Length > 0 && !StepPrompt.IsVersion(version))
        {
            Error = StepPrompt.VersionError;
            return SaveResult.Invalid;
        }
        return _save(new(Normal(Text) == Normal(_oldText) ? null : Text, Normal(Prompt) == Normal(_oldPrompt) ? null : Prompt,
                version == _oldVersion ? null : version, Kind == _oldKind ? null : Kind))
            ? SaveResult.Saved : SaveResult.DeletedElsewhere;
    }

    private static string Normal(string? text) => (text ?? "").ReplaceLineEndings("\n").Trim();
}
