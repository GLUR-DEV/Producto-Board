using CommunityToolkit.Maui.Markup;
using Microsoft.Maui.Controls.Shapes;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>Today's doses, what can be taken as needed, and the way to all medication and the history.</summary>
public sealed class MedsPage : ContentPage
{
    private readonly MedsViewModel _meds;
    private readonly BoardStore _store;
    private readonly OneAtATime _once = new();

    public MedsPage(MedsViewModel meds, PhoneBoard board)
    {
        (_meds, _store) = (meds, board.Store);
        Title = "Medication";
        BindingContext = meds;
        BackgroundColor = Palette.Window;

        var warningText = new Label { TextColor = Colors.White }.Bind(Label.TextProperty, nameof(MedsViewModel.Warning));
        var warning = new Border
        {
            BackgroundColor = Color.FromArgb("#A8403A"), StrokeThickness = 0, Padding = 12,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new VerticalStackLayout
            {
                Spacing = 4, Children = { warningText, new Label { Text = "Tap to fix it", TextColor = Colors.White, FontAttributes = FontAttributes.Bold } }
            }
        }.Bind(IsVisibleProperty, nameof(MedsViewModel.HasWarning));
        MedParts.OnTap(warning, () => { _meds.FixProblem(); return Task.CompletedTask; });

        var turnOn = CardEditorPage.SmallButton("Turn on", Palette.Column);
        turnOn.Clicked += async (_, _) => await _once.RunAsync(() => _meds.SetRemindersAsync(true));
        var off = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } }
            .Bind(IsVisibleProperty, nameof(MedsViewModel.ShowsOffNote));
        off.Add(new Label { Text = "This phone does not remind you.", TextColor = Palette.TextMuted, VerticalOptions = LayoutOptions.Center }, 0);
        off.Add(turnOn, 1);

        var heading = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        heading.Add(MedParts.Heading("").Bind(Label.TextProperty, nameof(MedsViewModel.Today)), 0);
        var summary = MedParts.Muted(nameof(MedsViewModel.Summary));
        summary.VerticalOptions = LayoutOptions.Center;
        heading.Add(summary, 1);

        var all = new Button { Text = "All medication", BackgroundColor = Palette.Column, TextColor = Palette.Text };
        all.Clicked += async (_, _) => await _once.RunAsync(() => Navigation.PushAsync(new AllMedsPage(_meds)));
        var history = new Button { Text = "History", BackgroundColor = Palette.Column, TextColor = Palette.Text };
        history.Clicked += async (_, _) => await _once.RunAsync(() => Navigation.PushAsync(new MedHistoryPage(_store)));
        var links = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        links.Add(all, 0);
        links.Add(history, 1);

        var add = ColumnPage.AddButton("Add medication");
        add.Clicked += async (_, _) => await _once.RunAsync(() => AllMedsPage.EditAsync(this, _meds, null));

        Content = new Grid
        {
            Children =
            {
                new ScrollView
                {
                    Content = new VerticalStackLayout
                    {
                        Padding = new Thickness(16, 16, 16, 96), Spacing = 14, // the end stays clear of the add button
                        Children =
                        {
                            warning, off, heading, MedParts.Muted(nameof(MedsViewModel.EmptyText), nameof(MedsViewModel.HasEmptyText)),
                            MedParts.Rows(nameof(MedsViewModel.Doses), DoseView),
                            MedParts.Heading("As needed").Bind(IsVisibleProperty, nameof(MedsViewModel.HasAsNeeded)),
                            MedParts.Rows(nameof(MedsViewModel.AsNeeded), AsNeededView),
                            links
                        }
                    }
                },
                add
            }
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _meds.Seen();
    }

    // ---- Doses --------------------------------------------------------------

    private View DoseView()
    {
        var state = new Label { FontSize = 14, HorizontalOptions = LayoutOptions.End }
            .Bind(Label.TextProperty, nameof(DoseRow.State))
            .Bind(Label.TextColorProperty, nameof(DoseRow.IsMissed), convert: (bool missed) => missed ? Palette.Error : Palette.TextMuted);
        var top = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        top.Add(new Label { TextColor = Palette.TextMuted, FontSize = 14 }.Bind(Label.TextProperty, nameof(DoseRow.Time)), 0);
        top.Add(state, 1);

        var taken = CardEditorPage.SmallButton("Taken", Palette.Accent);
        var skip = CardEditorPage.SmallButton("Skip", Palette.Column);
        var buttons = new HorizontalStackLayout { Spacing = 10, Margin = new Thickness(0, 6, 0, 0), Children = { taken, skip } }
            .Bind(IsVisibleProperty, nameof(DoseRow.IsOpen));

        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        row.Add(MedParts.Icon(), 0);
        row.Add(new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                top,
                new Label { TextColor = Palette.Text, FontSize = 16, FontAttributes = FontAttributes.Bold }.Bind(Label.TextProperty, nameof(DoseRow.Name)),
                new Label { TextColor = Palette.Text, FontSize = 14 }.Bind(Label.TextProperty, nameof(DoseRow.Detail)),
                MedParts.Muted(nameof(DoseRow.Note), nameof(DoseRow.HasNote)), buttons
            }
        }, 1);
        var card = MedParts.Card(row).Bind(SemanticProperties.DescriptionProperty, nameof(DoseRow.AccessibleText));

        taken.Clicked += async (_, _) => { if (card.BindingContext is DoseRow dose) await _once.RunAsync(() => AnswerAsync(dose, DoseState.Taken)); };
        skip.Clicked += async (_, _) => { if (card.BindingContext is DoseRow dose) await _once.RunAsync(() => AnswerAsync(dose, DoseState.Skipped)); };
        MedParts.OnTap(card, async () => { if (card.BindingContext is DoseRow dose) await _once.RunAsync(() => OpenAsync(dose)); });
        return card;
    }

    private async Task AnswerAsync(DoseRow dose, DoseState state)
    {
        if (state == DoseState.Taken && MedsViewModel.AskFirst(dose) is { } question
            && !await DisplayAlertAsync(dose.Name, question, "Record as taken", "Cancel")) return;
        if (!_meds.Answer(dose, state))
            await DisplayAlertAsync(dose.Name, "This dose already has an answer. Tap it in the list to change it.", "OK");
    }

    private async Task OpenAsync(DoseRow dose)
    {
        if (!dose.IsUpcoming)
        {
            await DoseEditorPage.ShowAsync(this, _meds.CreateDoseEditor(dose));
            return;
        }
        const string takenNow = "Taken now", skip = "Skip this dose";
        switch (await DisplayActionSheetAsync($"{dose.Name}, {dose.Time}", "Cancel", null, takenNow, skip))
        {
            case takenNow: await AnswerAsync(dose, DoseState.Taken); break;
            case skip: await AnswerAsync(dose, DoseState.Skipped); break;
        }
    }

    // ---- As needed ----------------------------------------------------------

    private View AsNeededView()
    {
        var take = CardEditorPage.SmallButton("Take", Palette.Accent);
        take.VerticalOptions = LayoutOptions.Center;
        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(MedParts.Icon(), 0);
        row.Add(new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                new Label { TextColor = Palette.Text, FontSize = 16, FontAttributes = FontAttributes.Bold }.Bind(Label.TextProperty, nameof(AsNeededRow.Name)),
                new Label { TextColor = Palette.Text, FontSize = 14 }.Bind(Label.TextProperty, nameof(AsNeededRow.Detail)),
                MedParts.Muted(nameof(AsNeededRow.Note))
            }
        }, 1);
        row.Add(take, 2);
        var card = MedParts.Card(row);
        take.Clicked += async (_, _) => { if (card.BindingContext is AsNeededRow med) await _once.RunAsync(() => TakeAsync(med)); };
        MedParts.OnTap(card, async () =>
        {
            if (card.BindingContext is AsNeededRow med) await _once.RunAsync(async () =>
            {
                const string now = "Take now", earlier = "Record an earlier one";
                switch (await DisplayActionSheetAsync(med.Name, "Cancel", null, now, earlier))
                {
                    case now: await TakeAsync(med); break;
                    case earlier: await DoseEditorPage.ShowAsync(this, _meds.CreateDoseEditor(med.Id)); break;
                }
            });
        });
        return card;
    }

    private async Task TakeAsync(AsNeededRow med)
    {
        if (_meds.AskFirst(med.Id) is { } question && !await DisplayAlertAsync(med.Name, question, "Record it", "Cancel")) return;
        _meds.TakeAsNeeded(med.Id);
    }
}
