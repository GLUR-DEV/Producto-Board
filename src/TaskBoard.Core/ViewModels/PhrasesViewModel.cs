using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>The saved phrases, for managing them on either app. Follows the store.</summary>
public sealed partial class PhrasesViewModel : ObservableObject, IDisposable
{
    private readonly BoardStore _store;
    private readonly Action<Action> _onUi;

    /// <summary>Copies of the phrases for Scope, Code and Audit.</summary>
    [ObservableProperty] private IReadOnlyList<PhraseRecord> _setItems = [];

    /// <summary>Copies of the person's own phrases, in list order.</summary>
    [ObservableProperty] private IReadOnlyList<PhraseRecord> _items = [];
    [ObservableProperty] private bool _canAdd = true;
    private bool _disposed;

    public PhrasesViewModel(BoardStore store, Action<Action> onUi)
    {
        (_store, _onUi) = (store, onUi);
        store.Changed += OnStoreChanged;
        Refresh();
    }

    private void OnStoreChanged(bool remote, long version) => _onUi(Refresh);

    private void Refresh()
    {
        if (_disposed) return;
        var board = _store.Snapshot();
        var (items, set) = (Phrases.Own(board), Phrases.Set(board));
        CanAdd = items.Count < Limits.Phrases;
        // Most changes to the board are not about phrases, and must not rebuild the list
        static bool Same(IReadOnlyList<PhraseRecord> a, IReadOnlyList<PhraseRecord> b) =>
            a.Select(p => (p.Id, p.Stamp)).SequenceEqual(b.Select(p => (p.Id, p.Stamp)));
        if (!Same(set, SetItems)) SetItems = set;
        if (!Same(items, Items)) Items = items;
    }

    public void Move(Guid id, bool up) => _store.MovePhrase(id, up);
    public void Remove(Guid id) => _store.RemovePhrase(id);

    /// <summary>Gives a set phrase its original wording.</summary>
    public void Restore(Guid id) => _store.RestorePhrase(id);
    public static bool CanRestore(PhraseRecord phrase) =>
        Phrases.KindOf(phrase.Id) is var kind && kind != StepKind.None && phrase.Text != Phrases.Original(kind);

    /// <summary>An editor for a new phrase (null) or an existing one.</summary>
    public PhraseEditorViewModel CreateEditor(PhraseRecord? phrase = null) => new(_store, phrase);

    public void Dispose()
    {
        _disposed = true;
        _store.Changed -= OnStoreChanged;
    }
}

/// <summary>Adds or edits one saved phrase.</summary>
public sealed partial class PhraseEditorViewModel : ObservableObject
{
    private readonly BoardStore _store;
    private readonly PhraseRecord? _before;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _text;
    [ObservableProperty] private bool _onByDefault;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _error = "";

    public PhraseEditorViewModel(BoardStore store, PhraseRecord? before) =>
        (_store, _before, _name, _text, _onByDefault) = (store, before, before?.Name ?? "", before?.Text ?? "", before?.OnByDefault ?? false);

    public bool IsNew => _before is null;

    /// <summary>The phrase for Scope, Code or Audit: only its text can be changed.</summary>
    public bool IsSet => _before is not null && Phrases.KindOf(_before.Id) != StepKind.None;
    public string Heading => IsNew ? "New phrase" : IsSet ? $"Edit {_before!.Name} phrase" : "Edit phrase";
    public bool HasError => Error.Length > 0;
    public bool HasChanges =>
        (Clean(Name), Clean(Text), OnByDefault) != (_before?.Name ?? "", _before?.Text ?? "", _before?.OnByDefault ?? false);

    partial void OnNameChanged(string value) => Error = "";
    partial void OnTextChanged(string value) => Error = "";

    public SaveResult Save()
    {
        string name = Clean(Name), text = Clean(Text);
        if (name.Length == 0) return Fail("Please enter a name.");
        if (text.Length == 0) return Fail("Please enter the phrase.");
        // Two phrases with one text could not be told apart in a prompt
        var board = _store.Snapshot();
        var others = Phrases.InPrompt(board).FindAll(p => p.Id != _before?.Id);
        if (others.Exists(p => p.Text == text)) return Fail("You already have this phrase.");
        if (!IsSet && others.Exists(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return Fail("You already have a phrase with this name.");

        if (_before is null)
            return _store.AddPhrase(name, text, OnByDefault) ? SaveResult.Saved : Fail($"You can save up to {Limits.Phrases} phrases.");
        return _store.EditPhrase(_before.Id, name, text, OnByDefault) ? SaveResult.Saved : SaveResult.DeletedElsewhere;
    }

    private SaveResult Fail(string message)
    {
        Error = message;
        return SaveResult.Invalid;
    }

    private static string Clean(string? text) => (text ?? "").ReplaceLineEndings(" ").Trim();
}
