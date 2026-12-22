using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TaskBoard.Core.ViewModels;

/// <summary>The categories part of Settings. Removing one leaves the text on cards that use it.</summary>
public sealed partial class CategoriesViewModel : ObservableObject, IDisposable
{
    private readonly BoardStore _store;
    private readonly Action<Action> _onUi;

    [ObservableProperty] private IReadOnlyList<string> _items = [];
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _message = "";

    /// <param name="onUi">Runs an action on the UI thread. Tests pass a direct call.</param>
    public CategoriesViewModel(BoardStore store, Action<Action> onUi)
    {
        (_store, _onUi) = (store, onUi);
        store.Changed += OnStoreChanged;
        Refresh();
    }

    private void OnStoreChanged(bool remote, long version) => _onUi(Refresh);

    private void Refresh()
    {
        var items = KnownCategories.Stored(_store.Snapshot());
        if (!items.SequenceEqual(Items)) Items = items;
    }

    [RelayCommand]
    private void Add()
    {
        string name = Limits.Cut((NewName ?? "").Trim(), Limits.Category);
        if (name.Length == 0) { Message = "Type a category name."; return; }
        if (Items.Contains(name, StringComparer.OrdinalIgnoreCase)) { Message = $"\"{name}\" is already there."; return; }
        _store.AddCategory(name);
        NewName = "";
        Message = $"Added \"{name}\".";
    }

    [RelayCommand]
    private void Remove(string name)
    {
        _store.RemoveCategory(name);
        Message = $"Removed \"{name}\".";
    }

    public void Dispose() => _store.Changed -= OnStoreChanged;
}
