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

    /// <summary>The kind it is tied to, or None for one of the person's own.</summary>
    public StepKind Kind { get; } = Core.Phrases.KindOf(phrase.Id);
}

/// <summary>What was changed in the step editor. Null for a part that was not edited.</summary>
public sealed record StepEdit(string? Text, string? Prompt, string? Version, StepKind? Kind);

/// <summary>
/// Edits the text and prompt of one step, and its version and kind. The first line of the prompt follows the version and
/// text and the other way round, and the kind follows the phrases in the prompt and the other way round.
/// </summary>
public sealed partial class StepEditorViewModel : ObservableObject
{
    private readonly BoardStore _store;
    private readonly string _oldText, _oldPrompt, _shownPrompt, _oldVersion;
    private readonly StepKind _oldKind;
    private readonly Func<StepEdit, bool> _save;
    private string _promptVersion;   // the last complete version, which is the one in the prompt
    private string _seenPrompt;      // the prompt before the change that is being handled
    private bool _linked;            // the first line of the prompt is the version and text
    private bool _own;               // a change made here to keep the parts in step, not one of the person's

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
        _seenPrompt = Lines(step.Prompt);
        HasVersionAndKind = hasGitHub || step.Version.Length > 0 || step.Kind != StepKind.None;
        ReloadPhrases();
        _linked = Matches();
        if (addPrompt && step.Prompt.Length == 0) CreatePrompt();
        _shownPrompt = Prompt;
    }

    /// <summary>Also true for a step that got them before the repository was taken off the card, so they can be cleared.</summary>
    public bool HasVersionAndKind { get; }

    /// <summary>The person's own phrases. One is on while the prompt holds it as an unchanged line.</summary>
    public ObservableCollection<PhraseTick> Phrases { get; } = [];

    /// <summary>The phrases for Scope, Code and Audit. The one of the chosen kind is on. Empty when the step has no kind to choose.</summary>
    public ObservableCollection<PhraseTick> SetPhrases { get; } = [];

    private List<string> _setTexts = [];
    private List<string> Texts => [.. _setTexts, .. Phrases.Select(p => p.Text)];
    public bool HasError => Error.Length > 0;
    public bool HasChanges => Normal(Text) != Normal(_oldText) || Normal(Prompt) != Normal(_shownPrompt)
        || Normal(Version) != _oldVersion || Kind != _oldKind;

    // ---- The first line and the step's version and text ---------------------

    partial void OnTextChanged(string value)
    {
        if (_own) return;
        Error = "";
        ShowTitle();
    }

    /// <summary>The prompt follows once the version is complete, not while it is being typed.</summary>
    partial void OnVersionChanged(string value)
    {
        if (_own) return;
        Error = "";
        string version = Normal(value);
        if (version == _promptVersion || (version.Length > 0 && !StepPrompt.IsVersion(version))) return;
        _promptVersion = version;
        ShowTitle();
    }

    private string Title => StepPrompt.FirstLine(_promptVersion, Normal(Text));

    /// <summary>An empty prompt does not count, so typing a step's text never starts a prompt.</summary>
    private bool Matches() => Split(_seenPrompt).First.Trim() is { Length: > 0 } first && first == Title;

    /// <summary>Puts the version and text in the first line, unless the person made that something else.</summary>
    private void ShowTitle()
    {
        if (!_linked)
        {
            _linked = Matches();
            return;
        }
        string next = Title + Split(_seenPrompt).Tail;
        if (!TooLong(next))
        {
            SetPrompt(next);
            return;
        }
        Error = TooLongError;
        _linked = false;
    }

    partial void OnPromptChanged(string value)
    {
        var (before, now) = (_seenPrompt, Lines(value));
        _seenPrompt = now;
        if (!_own && now != before)
        {
            Error = "";
            ReadTitle(before, now);
            ReadKind(now);
        }
        RefreshTicks();
    }

    /// <summary>
    /// Takes the version and text from the first line when that is what the person edited. If the line was removed, or the
    /// prompt was replaced, the step keeps its text and the two are apart until they are equal again.
    /// </summary>
    private void ReadTitle(string before, string now)
    {
        var (oldFirst, oldRest) = Split(before);
        var (first, rest) = Split(now);
        if (_linked && first.Trim() != oldFirst.Trim())
        {
            if (rest.TrimEnd() != oldRest.TrimEnd() || first.Trim().Length == 0) _linked = false;
            else if ((HasVersionAndKind ? StepPrompt.ReadFirstLine(first) : ("", first.Trim())) is var (version, text))
            {
                if (text.Length > Limits.StepText) _linked = false;
                else
                {
                    _promptVersion = version;
                    Own(() => (Version, Text) = (version, text));
                }
            }
        }
        if (!_linked) _linked = Matches();
    }

    // ---- The kind and its phrase --------------------------------------------

    /// <summary>Swaps the phrase of the old kind for that of the new one.</summary>
    partial void OnKindChanged(StepKind oldValue, StepKind newValue)
    {
        if (!_own)
        {
            Error = "";
            ShowKind(oldValue, newValue);
        }
        RefreshTicks();
    }

    private void ShowKind(StepKind from, StepKind to)
    {
        string now = Prompt ?? "";
        if (Normal(now).Length == 0)
        {
            if (to != StepKind.None) CreatePrompt();
            return;
        }
        foreach (string text in _setTexts)
            while (Core.Phrases.IsIn(now, text)) now = Core.Phrases.Remove(now, text);
        if (Core.Phrases.Of(to, _store.Snapshot()) is { } phrase) now = Core.Phrases.Add(now, phrase.Text, Texts);
        if (TooLong(now))
        {
            Error = TooLongError;
            Own(() => Kind = from);
        }
        else SetPrompt(now);
    }

    /// <summary>The kind is that of the phrase in the prompt. With more than one, the kind it has stays, or else the first counts.</summary>
    private void ReadKind(string prompt)
    {
        if (!HasVersionAndKind) return;
        var found = prompt.Split('\n').Select(l => SetPhrases.FirstOrDefault(p => p.Text == l.Trim())?.Kind).OfType<StepKind>().ToList();
        if (!found.Contains(Kind)) Own(() => Kind = found.FirstOrDefault());
    }

    // ---- The prompt ---------------------------------------------------------

    private void CreatePrompt()
    {
        SetPrompt(StepPrompt.Create(_store.Snapshot(), _promptVersion, Normal(Text), Kind));
        _linked = Matches();
    }

    private void SetPrompt(string next) => Own(() => Prompt = next);

    private void Own(Action change)
    {
        bool before = _own;
        _own = true;
        try { change(); }
        finally { _own = before; }
    }

    private static readonly string TooLongError = $"The prompt would be longer than {Limits.Prompt:N0} characters.";

    /// <summary>Counted with Windows line breaks, as the PC's text box does.</summary>
    private static bool TooLong(string prompt) => prompt.ReplaceLineEndings("\r\n").Length > Limits.Prompt;

    private void RefreshTicks()
    {
        foreach (var phrase in Phrases) phrase.IsOn = Core.Phrases.IsIn(Prompt ?? "", phrase.Text);
        foreach (var phrase in SetPhrases) phrase.IsOn = phrase.Kind == Kind;
    }

    /// <summary>Call after a phrase was saved from the editor.</summary>
    public void ReloadPhrases()
    {
        var board = _store.Snapshot();
        var (own, set) = (Core.Phrases.Own(board), Core.Phrases.Set(board));
        _setTexts = set.Select(p => p.Text).ToList();
        Phrases.Clear();
        SetPhrases.Clear();
        foreach (var phrase in own) Phrases.Add(new PhraseTick(phrase));
        if (HasVersionAndKind)
            foreach (var phrase in set) SetPhrases.Add(new PhraseTick(phrase));
        CanSavePhrase = own.Count < Limits.Phrases;
        RefreshTicks();
    }

    public PhraseEditorViewModel CreatePhraseEditor() => new(_store, null);

    /// <summary>Puts the phrase in the prompt, or takes it out again. A set phrase does so by choosing its kind.</summary>
    public void SetPhrase(PhraseTick phrase, bool on)
    {
        if (phrase.Kind != StepKind.None)
        {
            if (on) Kind = phrase.Kind;
            else if (Kind == phrase.Kind) Kind = StepKind.None;
            return;
        }
        string now = Prompt ?? "";
        string next = on ? Core.Phrases.Add(now, phrase.Text, Texts) : Core.Phrases.Remove(now, phrase.Text);
        Error = on && TooLong(next) ? TooLongError : "";
        if (!HasError) SetPrompt(next);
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

    private static string Lines(string? text) => (text ?? "").ReplaceLineEndings("\n");

    /// <summary>The rest starts with its line break.</summary>
    private static (string First, string Tail) Split(string prompt)
    {
        int end = prompt.IndexOf('\n');
        return end < 0 ? (prompt, "") : (prompt[..end], prompt[end..]);
    }
}
