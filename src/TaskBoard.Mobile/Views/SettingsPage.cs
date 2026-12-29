using CommunityToolkit.Maui.Markup;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>The Settings screen: pairing, background sync, medication reminders, the daily schedule, saved phrases, categories and the Tailscale help.</summary>
public sealed class SettingsPage : ContentPage
{
    private const string Help = HelpText.Tailscale;

    private readonly PairingViewModel _pairing;
    private readonly DailyTasksPage _dailyTasks;
    private readonly PhrasesPage _phrases;
    private readonly BoardStore _store;
    private readonly Label _autorun = new() { TextColor = Palette.TextMuted };

    public SettingsPage(SettingsPageViewModel viewModel, PairingViewModel pairing, BackgroundSyncViewModel background,
        MedsViewModel meds, ScheduleViewModel schedule, CategoriesViewModel categories, DailyTasksPage dailyTasks, PhrasesPage phrases, PhoneBoard board)
    {
        (_pairing, _dailyTasks, _phrases, _store) = (pairing, dailyTasks, phrases, board.Store);
        Title = "Settings";
        BindingContext = viewModel;
        BackgroundColor = Palette.Window;

        var scan = ActionButton("Scan QR code", Palette.Column);
        scan.Clicked += async (_, _) => await ScanAsync();
        var pair = ActionButton("Pair", Palette.Accent);
        pair.Clicked += async (_, _) => await _pairing.PairAsync();
        var unpair = ActionButton("Unpair", Palette.Column).Bind(IsVisibleProperty, nameof(PairingViewModel.IsPaired));
        unpair.Clicked += async (_, _) => await UnpairAsync();

        var pairingBox = new VerticalStackLayout
        {
            Spacing = 10,
            BindingContext = pairing,
            Children =
            {
                new Label { Text = "Pairing", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold },
                new Label { TextColor = Palette.TextMuted }.Bind(Label.TextProperty, nameof(PairingViewModel.PairedText)),
                Field("PC name, like pc.tail1234.ts.net", nameof(PairingViewModel.Host), Keyboard.Url),
                Field("Code, like 7M3Q9-4XK2B", nameof(PairingViewModel.Code), Keyboard.Text),
                Field("Name of this phone", nameof(PairingViewModel.DeviceName), Keyboard.Text),
                scan, pair, unpair,
                new Label { TextColor = Palette.TextMuted }.Bind(Label.TextProperty, nameof(PairingViewModel.Status))
            }
        };

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24,
                Spacing = 20,
                Children =
                {
                    new Label { TextColor = Palette.Text, FontSize = 18 }
                        .Bind(Label.TextProperty, nameof(SettingsPageViewModel.VersionText)),
                    new Label { TextColor = Palette.Error }
                        .Bind(Label.TextProperty, nameof(SettingsPageViewModel.Warning))
                        .Bind(IsVisibleProperty, nameof(SettingsPageViewModel.HasWarning)),
                    pairingBox,
                    BackgroundBox(background),
                    MedsBox(meds),
                    ScheduleBox(schedule),
                    PhrasesBox(),
                    CategoriesBox(categories),
                    new Label { Text = "Help with Tailscale", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold },
                    new Label { Text = Help, TextColor = Palette.TextMuted }
                }
            }
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _store.Changed += OnStoreChanged;
        ShowAutorun();
    }

    protected override void OnDisappearing()
    {
        _store.Changed -= OnStoreChanged;
        base.OnDisappearing();
    }

    private void OnStoreChanged(bool remote, long version) => MainThread.BeginInvokeOnMainThread(ShowAutorun);

    private void ShowAutorun() => _autorun.Text = _store.AutorunPhone
        ? "Autorun is on: this phone can run prompts on your PC. You can turn it off on the PC, in File > Settings > Autorun."
        : "Autorun is off. You can turn it on for this phone on the PC, in File > Settings > Autorun.";

    private static View SwitchRow(string text, string hint, Switch toggle)
    {
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(new VerticalStackLayout
        {
            Children =
            {
                new Label { Text = text, TextColor = Palette.Text },
                new Label { Text = hint, TextColor = Palette.TextMuted, FontSize = 13 }
            }
        }, 0);
        row.Add(toggle.SemanticDescription(text), 1);
        return row;
    }

    private static View MedsBox(MedsViewModel meds) => new VerticalStackLayout
    {
        Spacing = 10,
        BindingContext = meds,
        Children =
        {
            new Label { Text = "Medication", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold },
            SwitchRow("Medication reminders on this phone", "They come from the phone itself, also without the PC and with background sync off.",
                new Switch { OnColor = Palette.Accent }.Bind(Switch.IsToggledProperty, nameof(MedsViewModel.RemindersOn), BindingMode.TwoWay)),
            new Label { Text = "Tell me at this time when medication runs low", TextColor = Palette.TextMuted, FontSize = 13 },
            new TimePicker { Format = "h:mm tt", TextColor = Palette.Text, BackgroundColor = Palette.Field }
                .Bind(TimePicker.TimeProperty, nameof(MedsViewModel.RefillTime), BindingMode.TwoWay).SemanticDescription("Time of the refill warning")
        }
    };

    private static View BackgroundBox(BackgroundSyncViewModel background)
    {
        return new VerticalStackLayout
        {
            Spacing = 10,
            BindingContext = background,
            Children =
            {
                new Label { Text = "Background sync", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold },
                SwitchRow("Sync in the background", "About every 15 minutes while the app is closed, with notifications for new cards and sync problems.",
                    new Switch { OnColor = Palette.Accent }
                        .Bind(Switch.IsToggledProperty, nameof(BackgroundSyncViewModel.IsOn), BindingMode.TwoWay)),
                SwitchRow("Live sync", "Syncs changes as they happen. Uses more battery and shows a permanent notification.",
                    new Switch { OnColor = Palette.Accent }
                        .Bind(Switch.IsToggledProperty, nameof(BackgroundSyncViewModel.IsLive), BindingMode.TwoWay)
                        .Bind(IsEnabledProperty, nameof(BackgroundSyncViewModel.IsOn))),
                new Label { TextColor = Palette.TextMuted }
                    .Bind(Label.TextProperty, nameof(BackgroundSyncViewModel.Note))
                    .Bind(IsVisibleProperty, nameof(BackgroundSyncViewModel.HasNote))
            }
        };
    }

    private View ScheduleBox(ScheduleViewModel schedule)
    {
        var days = new Grid { ColumnSpacing = 4 };
        foreach (var day in schedule.Days)
        {
            days.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            days.Add(new Button
                {
                    Text = day.ShortName, FontSize = 12, Padding = 0, HeightRequest = 44, TextColor = Palette.Text,
                    Command = schedule.ToggleDayCommand, CommandParameter = day, BindingContext = day
                }
                .Bind(BackgroundColorProperty, nameof(ScheduleDay.IsOn), convert: (bool on) => on ? Palette.Accent : Palette.Column)
                .Bind(SemanticProperties.DescriptionProperty, nameof(ScheduleDay.AccessibleText)), days.ColumnDefinitions.Count - 1);
        }

        var change = new Button { Text = "Change daily tasks", BackgroundColor = Palette.Column, TextColor = Palette.Text };
        change.Clicked += async (_, _) =>
        {
            if (!Navigation.NavigationStack.Contains(_dailyTasks)) await Navigation.PushAsync(_dailyTasks);
        };

        return new VerticalStackLayout
        {
            Spacing = 10,
            BindingContext = schedule,
            Children =
            {
                new Label { Text = "Daily tasks", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold },
                new Label
                {
                    Text = "The PC adds the daily tasks to TODO on this schedule. Older copies are removed first.",
                    TextColor = Palette.TextMuted
                },
                change,
                new Label { Text = "Repeat", TextColor = Palette.TextMuted, FontSize = 13 },
                new Picker
                {
                    ItemsSource = Enum.GetValues<DailyFrequency>().ToList(), TextColor = Palette.Text, BackgroundColor = Palette.Field
                }.Bind(Picker.SelectedItemProperty, nameof(ScheduleViewModel.Frequency), BindingMode.TwoWay)
                    .SemanticDescription("Repeat"),
                days,
                new Label { Text = "Add at", TextColor = Palette.TextMuted, FontSize = 13 },
                new TimePicker { Format = "h:mm tt", TextColor = Palette.Text, BackgroundColor = Palette.Field }
                    .Bind(TimePicker.TimeProperty, nameof(ScheduleViewModel.Time), BindingMode.TwoWay)
                    .SemanticDescription("Add at"),
                new Button { Text = "Save schedule", BackgroundColor = Palette.Accent, TextColor = Palette.Text }
                    .Bind(Button.CommandProperty, nameof(ScheduleViewModel.SaveCommand)),
                new Label { TextColor = Palette.Error }
                    .Bind(Label.TextProperty, nameof(ScheduleViewModel.Error))
                    .Bind(IsVisibleProperty, nameof(ScheduleViewModel.HasError)),
                new Label { TextColor = Palette.TextMuted }.Bind(Label.TextProperty, nameof(ScheduleViewModel.Message))
            }
        };
    }

    private View PhrasesBox()
    {
        var change = new Button { Text = "Change saved phrases", BackgroundColor = Palette.Column, TextColor = Palette.Text };
        change.Clicked += async (_, _) =>
        {
            if (!Navigation.NavigationStack.Contains(_phrases)) await Navigation.PushAsync(_phrases);
        };
        return new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                new Label { Text = "Prompts", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold }, change,
                _autorun
            }
        };
    }

    private View CategoriesBox(CategoriesViewModel categories)
    {
        var list = new VerticalStackLayout { Spacing = 4 }.Bind(BindableLayout.ItemsSourceProperty, nameof(CategoriesViewModel.Items));
        BindableLayout.SetItemTemplate(list, new DataTemplate(() =>
        {
            var remove = new Button { Text = "Remove", BackgroundColor = Palette.Column, TextColor = Palette.Text, Padding = new Thickness(14, 6) };
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
            row.Add(new Label { TextColor = Palette.Text, VerticalOptions = LayoutOptions.Center }.Bind(Label.TextProperty, "."), 0);
            row.Add(remove, 1);
            remove.Clicked += async (_, _) =>
            {
                if (row.BindingContext is string name && await DisplayAlertAsync($"Remove \"{name}\"?",
                        "Cards that use this category keep it.", "Remove", "Cancel"))
                    categories.RemoveCommand.Execute(name);
            };
            return row;
        }));

        var name = Field("New category", nameof(CategoriesViewModel.NewName), Keyboard.Text);
        name.MaxLength = Limits.Category;
        return new VerticalStackLayout
        {
            Spacing = 10,
            BindingContext = categories,
            Children =
            {
                new Label { Text = "Categories", TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold },
                list, name,
                new Button { Text = "Add category", BackgroundColor = Palette.Column, TextColor = Palette.Text }
                    .Bind(Button.CommandProperty, nameof(CategoriesViewModel.AddCommand)),
                new Label { TextColor = Palette.TextMuted }.Bind(Label.TextProperty, nameof(CategoriesViewModel.Message))
            }
        };
    }

    private static Button ActionButton(string text, Color fill)
    {
        var button = new Button { Text = text, BackgroundColor = fill, TextColor = Palette.Text };
        button.SetBinding(IsEnabledProperty, nameof(PairingViewModel.CanEdit));
        return button;
    }

    private static Entry Field(string placeholder, string path, Keyboard keyboard) =>
        new Entry
        {
            Placeholder = placeholder, Keyboard = keyboard, TextColor = Palette.Text,
            PlaceholderColor = Palette.TextMuted, BackgroundColor = Palette.Field
        }.Bind(Entry.TextProperty, path);

    private async Task ScanAsync()
    {
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
        {
            _pairing.Report("The camera is needed to scan. You can type the PC name and code instead.");
            return;
        }
        var page = new ScanPage();
        await Navigation.PushModalAsync(page);
        string? text = await page.Result;
        if (Navigation.ModalStack.Contains(page)) await Navigation.PopModalAsync();
        if (text is not null) _pairing.ApplyLink(text);
    }

    private async Task UnpairAsync()
    {
        if (await DisplayAlertAsync("Unpair this phone?", "The board on this phone is kept. You can pair again at any time.",
                "Unpair", "Cancel"))
            await _pairing.UnpairAsync();
    }
}
