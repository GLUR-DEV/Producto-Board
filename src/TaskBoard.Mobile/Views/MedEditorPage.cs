using CommunityToolkit.Maui.Markup;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>Adds or edits a medication on one page. The less used parts are folded and show what is set in them.</summary>
public sealed class MedEditorPage : ContentPage
{
    private readonly MedEditorViewModel _med;
    private readonly TaskCompletionSource<bool> _closed = new();
    private MedEditorViewModel? _newer; // the person chose to go on with what another device saved
    private bool _asking;

    /// <summary>True when it was saved.</summary>
    public static async Task<bool> ShowAsync(INavigation navigation, MedEditorViewModel med)
    {
        while (true)
        {
            var page = new MedEditorPage(med);
            await navigation.PushModalAsync(page);
            bool saved = await page._closed.Task;
            await navigation.PopModalAsync();
            if (page._newer is not { } newer) return saved;
            med = newer;
        }
    }

    private MedEditorPage(MedEditorViewModel med)
    {
        _med = med;
        BindingContext = med;
        BackgroundColor = Palette.Window;

        var form = new VerticalStackLayout
        {
            Padding = 16, Spacing = 6,
            Children =
            {
                CardEditorPage.Caption("Name"),
                Field(nameof(MedEditorViewModel.Name), "As on the package", Limits.MedName),
                UnitRow(),
                CardEditorPage.Caption("Taken"),
                Choice("Set times", "As needed"),
                Scheduled().Bind(IsVisibleProperty, nameof(MedEditorViewModel.IsScheduled)),
                AsNeeded().Bind(IsVisibleProperty, nameof(MedEditorViewModel.AsNeeded)),
                Folded("Colour and shape", nameof(MedEditorViewModel.LookSummary), Look()),
                Folded("Instructions", nameof(MedEditorViewModel.Instructions), new Editor
                    {
                        HeightRequest = 100, MaxLength = Limits.MedInstructions, Placeholder = "Such as: with food", PlaceholderColor = Palette.TextMuted,
                        TextColor = Palette.Text, BackgroundColor = Palette.Field
                    }.Bind(Editor.TextProperty, nameof(MedEditorViewModel.Instructions), BindingMode.TwoWay).SemanticDescription("Instructions")),
                Folded("Start and end date", nameof(MedEditorViewModel.PeriodSummary), Period()),
                Folded("Repeat reminders", nameof(MedEditorViewModel.RepeatSummary), Repeats())
                    .Bind(IsVisibleProperty, nameof(MedEditorViewModel.IsScheduled)),
                Folded("Stock", nameof(MedEditorViewModel.StockSummary), Stock()),
                new Label
                {
                    Text = "Enter what your doctor or the package says. The app only reminds you and never checks doses.",
                    TextColor = Palette.TextMuted, FontSize = 13, Margin = new Thickness(0, 16, 0, 0)
                }
            }
        };

        var error = new Label { TextColor = Palette.Error, Margin = new Thickness(16, 8, 16, 0) }
            .Bind(Label.TextProperty, nameof(MedEditorViewModel.Error)).Bind(IsVisibleProperty, nameof(MedEditorViewModel.HasError));
        var page = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) } };
        page.Add(MedParts.EditorHeader(med.IsNew ? "Add medication" : "Edit medication", CancelAsync, SaveAsync), 0, 0);
        page.Add(error, 0, 1);
        page.Add(new ScrollView { Content = form }, 0, 2);
        Content = page;
        SafeAreaEdges = SafeAreaEdges.All;
    }

    // ---- Parts --------------------------------------------------------------

    private static Entry Field(string path, string placeholder, int maxLength, Keyboard? keyboard = null) => new Entry
        {
            Placeholder = placeholder, MaxLength = maxLength, Keyboard = keyboard ?? Keyboard.Text,
            TextColor = Palette.Text, PlaceholderColor = Palette.TextMuted, BackgroundColor = Palette.Field
        }.Bind(Entry.TextProperty, path, BindingMode.TwoWay);

    private static View UnitRow()
    {
        var row = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        row.Add(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                CardEditorPage.Caption("Unit"),
                new Picker { TextColor = Palette.Text, BackgroundColor = Palette.Field }
                    .Bind(Picker.ItemsSourceProperty, nameof(MedEditorViewModel.UnitChoices), BindingMode.OneTime)
                    .Bind(Picker.SelectedItemProperty, nameof(MedEditorViewModel.UnitChoice), BindingMode.TwoWay).SemanticDescription("Unit"),
                Field(nameof(MedEditorViewModel.OwnUnit), "Such as patch", Limits.MedUnit).Bind(IsVisibleProperty, nameof(MedEditorViewModel.IsOwnUnit))
            }
        }, 0);
        row.Add(new VerticalStackLayout
        {
            Spacing = 6,
            Children = { CardEditorPage.Caption("Strength (optional)"), Field(nameof(MedEditorViewModel.Strength), "Such as 10 mg", Limits.MedStrength) }
        }, 1);
        return row;
    }

    private View Choice(string scheduled, string asNeeded)
    {
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        void Add(string text, bool value)
        {
            var button = new Button { Text = text, TextColor = Palette.Text, Padding = 0, HeightRequest = 44 }
                .Bind(BackgroundColorProperty, nameof(MedEditorViewModel.AsNeeded), convert: (bool now) => now == value ? Palette.Accent : Palette.Column);
            button.Clicked += (_, _) => _med.AsNeeded = value;
            row.Add(button, value ? 1 : 0);
        }
        Add(scheduled, false);
        Add(asNeeded, true);
        return row;
    }

    private View Scheduled()
    {
        var days = new Grid { ColumnSpacing = 4 };
        foreach (var day in _med.Days)
        {
            days.ColumnDefinitions.Add(new(GridLength.Star));
            days.Add(new Button
                {
                    Text = day.ShortName, FontSize = 12, Padding = 0, HeightRequest = 44, TextColor = Palette.Text,
                    Command = _med.ToggleDayCommand, CommandParameter = day, BindingContext = day
                }
                .Bind(BackgroundColorProperty, nameof(ScheduleDay.IsOn), convert: (bool on) => on ? Palette.Accent : Palette.Column)
                .Bind(SemanticProperties.DescriptionProperty, nameof(ScheduleDay.AccessibleText)), days.ColumnDefinitions.Count - 1);
        }
        var times = new VerticalStackLayout { Spacing = 10 };
        BindableLayout.SetItemsSource(times, _med.Times);
        BindableLayout.SetItemTemplate(times, new DataTemplate(TimeView));
        return new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                CardEditorPage.Caption("Days"), days, CardEditorPage.Caption("Times"), times,
                new Button { Text = "Add time", BackgroundColor = Palette.Column, TextColor = Palette.Text, Margin = new Thickness(0, 4, 0, 0) }
                    .Bind(Button.CommandProperty, nameof(MedEditorViewModel.AddTimeCommand)).Bind(IsVisibleProperty, nameof(MedEditorViewModel.CanAddTime))
            }
        };
    }

    private View TimeView()
    {
        var remove = CardEditorPage.SmallButton("Remove", Palette.Column);
        var first = new Grid
        {
            ColumnSpacing = 8, RowSpacing = 4, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Auto) },
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) }
        };
        first.Add(new Label { Text = "Time", TextColor = Palette.TextMuted, FontSize = 13 }, 0, 0);
        first.Add(new Label { Text = "Amount", TextColor = Palette.TextMuted, FontSize = 13 }, 1, 0);
        first.Add(Time(nameof(MedTimeRow.At), "Time"), 0, 1);
        first.Add(Field(nameof(MedTimeRow.Amount), "Such as 1", 8, Keyboard.Numeric), 1, 1);
        first.Add(remove, 2, 1);

        var second = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        second.Add(new Label { TextColor = Palette.TextMuted, VerticalOptions = LayoutOptions.Center }
            .Bind(Label.TextProperty, nameof(MedTimeRow.HasUntil), convert: (bool on) => on ? "Can be taken until" : "No end time (2 hours)"), 0);
        second.Add(Time(nameof(MedTimeRow.Until), "Can be taken until").Bind(IsVisibleProperty, nameof(MedTimeRow.HasUntil)), 1);
        second.Add(new Switch { OnColor = Palette.Accent }.Bind(Switch.IsToggledProperty, nameof(MedTimeRow.HasUntil), BindingMode.TwoWay)
            .SemanticDescription("Set an end time"), 2);

        var card = MedParts.Card(new VerticalStackLayout { Spacing = 6, Children = { first, second } });
        remove.Clicked += (_, _) => { if (card.BindingContext is MedTimeRow row) _med.RemoveTimeCommand.Execute(row); };
        return card;
    }

    private static TimePicker Time(string path, string description) =>
        new TimePicker { Format = "h:mm tt", TextColor = Palette.Text, BackgroundColor = Palette.Field }
            .Bind(TimePicker.TimeProperty, path, BindingMode.TwoWay).SemanticDescription(description);

    private static View AsNeeded() => new VerticalStackLayout
    {
        Spacing = 6,
        Children =
        {
            CardEditorPage.Caption("Amount per dose"), Field(nameof(MedEditorViewModel.Amount), "Amount", 8, Keyboard.Numeric),
            CardEditorPage.Caption("At least this many hours apart (optional)"), Field(nameof(MedEditorViewModel.HoursApart), "No limit", 5, Keyboard.Numeric),
            CardEditorPage.Caption("At most this many times in 24 hours (optional)"), Field(nameof(MedEditorViewModel.MaxPerDay), "No limit", 2, Keyboard.Numeric)
        }
    };

    private View Look()
    {
        var colors = new Grid { ColumnSpacing = 6 };
        for (int i = 0; i < MedLook.Colors.Count; i++)
        {
            int color = i;
            colors.ColumnDefinitions.Add(new(GridLength.Star));
            var button = new Button { BackgroundColor = MedParts.Color(i), HeightRequest = 40, CornerRadius = 20, Padding = 0, BorderColor = Colors.White }
                .Bind(Button.BorderWidthProperty, nameof(MedEditorViewModel.Color), convert: (int now) => now == color ? 3d : 0d)
                .SemanticDescription(MedLook.Colors[i].Name);
            button.Clicked += (_, _) => _med.Color = color;
            colors.Add(button, i);
        }
        var shapes = new Grid { ColumnSpacing = 6 };
        foreach (var shape in Enum.GetValues<MedShape>())
        {
            shapes.ColumnDefinitions.Add(new(GridLength.Star));
            var picture = new Microsoft.Maui.Controls.Shapes.Path
            {
                Data = MedParts.Shape(shape), WidthRequest = 26, HeightRequest = 26, Aspect = Stretch.Uniform, StrokeThickness = 0,
                HorizontalOptions = LayoutOptions.Center
            }.Bind(Microsoft.Maui.Controls.Shapes.Shape.FillProperty, nameof(MedEditorViewModel.Color), convert: (int c) => (Brush)new SolidColorBrush(MedParts.Color(c)));
            var box = new Border { StrokeThickness = 2, BackgroundColor = Palette.Column, Padding = new Thickness(0, 9), Content = picture }
                .Bind(Border.StrokeProperty, nameof(MedEditorViewModel.Shape), convert: (MedShape now) => (Brush)new SolidColorBrush(now == shape ? Colors.White : Palette.Column))
                .SemanticDescription(shape.ToString());
            MedParts.OnTap(box, () => { _med.Shape = shape; return Task.CompletedTask; });
            shapes.Add(box, shapes.ColumnDefinitions.Count - 1);
        }
        return new VerticalStackLayout { Spacing = 10, Children = { colors, shapes } };
    }

    private static View Period()
    {
        static View Row(string text, string on, string date)
        {
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(new GridLength(90)), new(GridLength.Star), new(GridLength.Auto) }, HeightRequest = 48 };
            row.Add(new Label { Text = text, TextColor = Palette.Text, VerticalOptions = LayoutOptions.Center }, 0);
            row.Add(new DatePicker { Format = "ddd d MMM yyyy", TextColor = Palette.Text, BackgroundColor = Palette.Field }
                .Bind(DatePicker.DateProperty, date, BindingMode.TwoWay).Bind(IsVisibleProperty, on).SemanticDescription(text), 1);
            row.Add(new Switch { OnColor = Palette.Accent }.Bind(Switch.IsToggledProperty, on, BindingMode.TwoWay).SemanticDescription($"Set the {text.ToLowerInvariant()}"), 2);
            return row;
        }
        return new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Row("First day", nameof(MedEditorViewModel.HasStart), nameof(MedEditorViewModel.Start)),
                Row("Last day", nameof(MedEditorViewModel.HasEnd), nameof(MedEditorViewModel.End))
            }
        };
    }

    private static View Repeats()
    {
        static Picker Pick(IReadOnlyList<int> choices, string path, string description, Func<int, string> show)
        {
            var values = choices.ToList();
            var picker = new Picker { ItemsSource = values.ConvertAll(v => show(v)), TextColor = Palette.Text, BackgroundColor = Palette.Field };
            return picker.Bind(Picker.SelectedIndexProperty, path, BindingMode.TwoWay,
                convert: (int value) => values.IndexOf(value), convertBack: (int index) => index < 0 ? values[0] : values[index])
                .SemanticDescription(description);
        }
        return new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new Label
                {
                    Text = "While there is no answer. A last call comes 15 minutes before the end time, when there is at least half an hour to take it.",
                    TextColor = Palette.TextMuted, FontSize = 13
                },
                CardEditorPage.Caption("Repeat"),
                Pick(MedEditorViewModel.RepeatCountChoices, nameof(MedEditorViewModel.RepeatCount), "How often to repeat",
                    v => v switch { 0 => "Never", 1 => "Once", _ => $"{v} times" }),
                CardEditorPage.Caption("Every"),
                Pick(MedEditorViewModel.RepeatMinuteChoices, nameof(MedEditorViewModel.RepeatMinutes), "Minutes between repeats", v => $"{v} minutes")
            }
        };
    }

    private static View Stock()
    {
        var count = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        count.Add(new Label { Text = "Count what is left", TextColor = Palette.Text, VerticalOptions = LayoutOptions.Center }, 0);
        count.Add(new Switch { OnColor = Palette.Accent }.Bind(Switch.IsToggledProperty, nameof(MedEditorViewModel.CountsStock), BindingMode.TwoWay)
            .SemanticDescription("Count what is left"), 1);
        return new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                count,
                new VerticalStackLayout
                {
                    Spacing = 6,
                    Children =
                    {
                        CardEditorPage.Caption("").Bind(Label.TextProperty, nameof(MedEditorViewModel.StockCaption)),
                        Field(nameof(MedEditorViewModel.Stock), "Such as 28", 8, Keyboard.Numeric),
                        CardEditorPage.Caption("Warn when it lasts this many days or less"),
                        Field(nameof(MedEditorViewModel.WarnDays), "7", 2, Keyboard.Numeric)
                    }
                }.Bind(IsVisibleProperty, nameof(MedEditorViewModel.CountsStock))
            }
        };
    }

    /// <summary>A part that opens when its title is tapped.</summary>
    private static View Folded(string title, string summaryPath, View content)
    {
        content.IsVisible = false;
        var arrow = new Label { Text = "\u25B8", TextColor = Palette.TextMuted, FontSize = 18, VerticalOptions = LayoutOptions.Center };
        var head = new Grid
        {
            BackgroundColor = Palette.Column, Padding = new Thickness(12, 10), ColumnSpacing = 10,
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) }
        };
        head.Add(arrow, 0);
        head.Add(new Label { Text = title, TextColor = Palette.Text, VerticalOptions = LayoutOptions.Center }, 1);
        head.Add(new Label
            {
                TextColor = Palette.TextMuted, FontSize = 13, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation,
                HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center
            }.Bind(Label.TextProperty, summaryPath), 2);
        MedParts.OnTap(head, () =>
        {
            content.IsVisible = !content.IsVisible;
            arrow.Text = content.IsVisible ? "\u25BE" : "\u25B8";
            return Task.CompletedTask;
        });
        return new VerticalStackLayout { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { head, content } };
    }

    // ---- Closing ------------------------------------------------------------

    private async Task SaveAsync()
    {
        if (_asking) return;
        var result = _med.Save();
        if (result == SaveResult.ChangedElsewhere)
        {
            const string load = "Load the newer version", replace = "Save mine anyway";
            _asking = true;
            string? choice;
            try { choice = await DisplayActionSheetAsync("This medication was changed on another device while you were editing it.", "Keep editing", null, load, replace); }
            finally { _asking = false; }
            if (choice == load)
            {
                _newer = _med.Newer();
                if (_newer is null) result = SaveResult.DeletedElsewhere;
                else { _closed.TrySetResult(false); return; }
            }
            else if (choice == replace) result = _med.Save(replace: true);
            else return;
        }
        if (result == SaveResult.Invalid) return;
        if (result == SaveResult.DeletedElsewhere)
            await DisplayAlertAsync("Task Board", "This medication was deleted on another device, so nothing was saved.", "OK");
        _closed.TrySetResult(result == SaveResult.Saved);
    }

    private async Task CancelAsync()
    {
        if (_asking) return;
        _asking = true;
        try
        {
            if (!_med.HasChanges
                || await DisplayAlertAsync("Discard changes?", "Your changes to this medication are not saved.", "Discard", "Keep editing"))
                _closed.TrySetResult(false);
        }
        finally { _asking = false; }
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CancelAsync();
        return true; // the page is closed by ShowAsync
    }
}
