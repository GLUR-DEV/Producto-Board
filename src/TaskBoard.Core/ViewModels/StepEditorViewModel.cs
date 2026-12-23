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

/// <summary>Edits the text and prompt of one step.</summary>
public sealed partial class StepEditorViewModel : ObservableObject
{
    private readonly BoardStore _store;
    private readonly string _oldText, _oldPrompt, _shownPrompt;
    private readonly Func<string?, string?, bool> _save;

    [ObservableProperty] private string _text;
    [ObservableProperty] private string _prompt;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _error = "";
    [ObservableProperty] private bool _canSavePhrase;

    /// <param name="addPrompt">Fills an empty prompt with the step's text and the phrases that are on by default.</param>
    /// <param name="save">Gets null for a part that was not edited. Returns false when the step has gone.</param>
    public StepEditorViewModel(BoardStore store, string text, string prompt, bool addPrompt, Func<string?, string?, bool> save)
    {
        (_store, _oldText, _oldPrompt, _text, _prompt, _save) = (store, text, prompt, text, prompt, save);
        ReloadPhrases();
        if (addPrompt && prompt.Length == 0)
        {
            string filled = text;
            foreach (var phrase in Core.Phrases.Live(store.Snapshot()).Where(p => p.OnByDefault))
                filled = Core.Phrases.Add(filled, phrase.Text, Texts);
            Prompt = filled;
        }
        _shownPrompt = Prompt;
    }

    /// <summary>The saved phrases. One is on while the prompt holds it as an unchanged line.</summary>
    public ObservableCollection<PhraseTick> Phrases { get; } = [];

    private List<string> Texts => Phrases.Select(p => p.Text).ToList();
    public bool HasError => Error.Length > 0;
    public bool HasChanges => Normal(Text) != Normal(_oldText) || Normal(Prompt) != Normal(_shownPrompt);

    partial void OnTextChanged(string value) => Error = "";

    partial void OnPromptChanged(string value)
    {
        Error = "";
        RefreshTicks();
    }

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
        // Counted with Windows line breaks, as the PC's text box does
        if (on && next.ReplaceLineEndings("\r\n").Length > Limits.Prompt)
        {
            Error = $"The prompt would be longer than {Limits.Prompt:N0} characters.";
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
        return _save(Normal(Text) == Normal(_oldText) ? null : Text, Normal(Prompt) == Normal(_oldPrompt) ? null : Prompt)
            ? SaveResult.Saved : SaveResult.DeletedElsewhere;
    }

    private static string Normal(string? text) => (text ?? "").ReplaceLineEndings("\n").Trim();
}
