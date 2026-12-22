using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The board screen: TODO, DOING and DONE as tabs along the top, with swipeable pages.</summary>
public sealed class BoardTabs : Microsoft.Maui.Controls.TabbedPage
{
    private readonly BoardPageViewModel _viewModel;
    private readonly SettingsPage _settings;

    public BoardTabs(BoardPageViewModel viewModel, SettingsPage settings)
    {
        (_viewModel, _settings) = (viewModel, settings);
        Title = "Task Board";
        BindingContext = viewModel;
        Children.Add(new ColumnPage(viewModel, nameof(BoardPageViewModel.Todo), nameof(BoardPageViewModel.TodoTitle), ChipTappedAsync));
        Children.Add(new ColumnPage(viewModel, nameof(BoardPageViewModel.Doing), nameof(BoardPageViewModel.DoingTitle), ChipTappedAsync));
        Children.Add(new ColumnPage(viewModel, nameof(BoardPageViewModel.Done), nameof(BoardPageViewModel.DoneTitle), ChipTappedAsync));

        BarBackgroundColor = Palette.Chrome;
        BarTextColor = Palette.Text;
        SelectedTabColor = Palette.Accent;
        UnselectedTabColor = Palette.TextMuted;
        PlatformTabs.Configure(this);

        ToolbarItems.Add(new ToolbarItem { Text = "Sync now", Command = viewModel.SyncNowCommand });
        ToolbarItems.Add(new ToolbarItem { Text = "Settings", Command = new Command(async () => await OpenSettingsAsync()) });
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
