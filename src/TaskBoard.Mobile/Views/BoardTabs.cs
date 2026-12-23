using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The board screen: TODO, DOING and DONE as tabs along the top, with swipeable pages.</summary>
public sealed class BoardTabs : Microsoft.Maui.Controls.TabbedPage
{
    private readonly BoardPageViewModel _viewModel;
    private readonly SettingsPage _settings;
    private readonly MedsPage _medsPage;
    private readonly MedsViewModel _meds;
    private bool _opening;

    public BoardTabs(BoardPageViewModel viewModel, SettingsPage settings, MedsPage medsPage, MedsViewModel meds)
    {
        (_viewModel, _settings, _medsPage, _meds) = (viewModel, settings, medsPage, meds);
        Title = "Task Board";
        BindingContext = viewModel;
        foreach (var status in Enum.GetValues<CardStatus>())
            Children.Add(new ColumnPage(viewModel, status, ChipTappedAsync, OpenAsync));

        BarBackgroundColor = Palette.Chrome;
        BarTextColor = Palette.Text;
        SelectedTabColor = Palette.Accent;
        UnselectedTabColor = Palette.TextMuted;
        PlatformTabs.Configure(this);

        var medsButton = new ToolbarItem { Command = new Command(async () => await OpenMedsAsync()), BindingContext = meds };
        medsButton.SetBinding(MenuItem.TextProperty, nameof(MedsViewModel.ButtonText));
        ToolbarItems.Add(medsButton);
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

    private async Task OpenMedsAsync()
    {
        if (!Navigation.NavigationStack.Contains(_medsPage)) await Navigation.PushAsync(_medsPage);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _meds.PropertyChanged += OnMedsChanged;
        Dispatcher.Dispatch(async () => await AskRemindersAsync());
    }

    protected override void OnDisappearing()
    {
        _meds.PropertyChanged -= OnMedsChanged;
        base.OnDisappearing();
    }

    private async void OnMedsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MedsViewModel.NeedsChoice)) await AskRemindersAsync();
    }

    /// <summary>Medication came from the PC, after a new installation or from a second phone.</summary>
    private async Task AskRemindersAsync()
    {
        if (_opening || !_meds.NeedsChoice || !IsShowing) return;
        _opening = true;
        try
        {
            bool here = await DisplayAlertAsync("Remind you on this phone?",
                "Your board holds medication that was added on your PC, on another phone, or before the app was installed again. You can change this in Settings.",
                "Remind me here", "Not on this phone");
            await _meds.SetRemindersAsync(here);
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
