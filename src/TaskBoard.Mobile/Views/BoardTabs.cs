using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The board screen: TODO, DOING and DONE as tabs along the top, with swipeable pages.</summary>
public sealed class BoardTabs : Microsoft.Maui.Controls.TabbedPage
{
    private readonly BoardPageViewModel _viewModel;
    private readonly SettingsPage _settings;
    private bool _opening;

    public BoardTabs(BoardPageViewModel viewModel, SettingsPage settings)
    {
        (_viewModel, _settings) = (viewModel, settings);
        Title = "Task Board";
        BindingContext = viewModel;
        foreach (var status in Enum.GetValues<CardStatus>())
            Children.Add(new ColumnPage(viewModel, status, ChipTappedAsync, OpenAsync));

        BarBackgroundColor = Palette.Chrome;
        BarTextColor = Palette.Text;
        SelectedTabColor = Palette.Accent;
        UnselectedTabColor = Palette.TextMuted;
        PlatformTabs.Configure(this);

        ToolbarItems.Add(new ToolbarItem { Text = "Sync now", Command = viewModel.SyncNowCommand });
        ToolbarItems.Add(new ToolbarItem { Text = "Settings", Command = new Command(async () => await OpenSettingsAsync()) });
    }

    /// <summary>The board is on top: no other page or dialog page covers it.</summary>
    public bool IsShowing => Navigation.ModalStack.Count == 0 && Navigation.NavigationStack.LastOrDefault() == this;

    public CardView? FindCard(Func<CardView, bool> hit) => (CurrentPage as ColumnPage)?.FindCard(hit);

    public void ShowNeighbour(bool next)
    {
        int index = Children.IndexOf(CurrentPage) + (next ? 1 : -1);
        if (index >= 0 && index < Children.Count) CurrentPage = Children[index];
    }

    /// <summary>Opens the view of a card, or the editor for a new one when there is no id.</summary>
    private async Task OpenAsync(Guid? id)
    {
        if (_opening) return;
        _opening = true; // a double tap must not open two
        try
        {
            if (id is { } card) await CardViewPage.ShowAsync(Navigation, _viewModel, card);
            else if (await CardEditorPage.ShowAsync(Navigation, _viewModel.CreateEditor()!) == EditorResult.Saved)
                CurrentPage = Children[0]; // new cards go to TODO
        }
        finally { _opening = false; }
    }

    private async Task OpenSettingsAsync()
    {
        if (!Navigation.NavigationStack.Contains(_settings)) await Navigation.PushAsync(_settings);
    }

    private async Task ChipTappedAsync()
    {
        var chip = _viewModel.Chip;
        switch (chip.Action)
        {
            case ChipAction.Help:
                await Navigation.PushAsync(new HelpPage());
                break;
            case ChipAction.Settings:
                await OpenSettingsAsync();
                break;
            case ChipAction.Message:
                await DisplayAlertAsync(chip.Text, chip.Message ?? "", "OK");
                break;
        }
    }
}
