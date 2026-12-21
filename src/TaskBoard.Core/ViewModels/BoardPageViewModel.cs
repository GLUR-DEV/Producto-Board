using CommunityToolkit.Mvvm.ComponentModel;

namespace TaskBoard.Core.ViewModels;

/// <summary>The Board tab. In 1.1.1 it only reports how many cards the phone holds; columns come in 1.1.3.</summary>
public sealed partial class BoardPageViewModel : ObservableObject, IDisposable
{
    private readonly BoardStore _store;
    private readonly Action<Action> _onUi;

    [ObservableProperty] private string _summary = "";

    /// <param name="onUi">Runs an action on the UI thread. Tests pass a direct call.</param>
    public BoardPageViewModel(BoardStore store, Action<Action> onUi)
    {
        (_store, _onUi) = (store, onUi);
        store.Changed += OnChanged;
        Refresh();
    }

    private void OnChanged(bool remote, long version) => _onUi(Refresh);

    private void Refresh()
    {
        int count = _store.Snapshot().Cards.Count(c => c.Deleted is null);
        Summary = count switch
        {
            0 => "No cards yet.",
            1 => "1 card.",
            _ => $"{count} cards."
        };
    }

    public void Dispose() => _store.Changed -= OnChanged;
}
