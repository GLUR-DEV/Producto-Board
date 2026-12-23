using CommunityToolkit.Maui.Markup;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>All medication, with what is no longer taken at the end: add, edit, refill, pause, end and delete.</summary>
public sealed class AllMedsPage : ContentPage
{
    private const string Edit = "Edit", Refill = "Refilled", Pause = "Pause", Resume = "Resume", End = "Stop taking it", Again = "Take it again", Delete = "Delete";

    private readonly MedsViewModel _meds;
    private readonly OneAtATime _once = new();

    public AllMedsPage(MedsViewModel meds)
    {
        _meds = meds;
        Title = "All medication";
        BindingContext = meds;
        BackgroundColor = Palette.Window;
        var add = ColumnPage.AddButton("Add medication");
        add.Clicked += async (_, _) => await _once.RunAsync(() => EditAsync(this, _meds, null));
        Content = new Grid
        {
            Children =
            {
                new ScrollView
                {
                    Content = new VerticalStackLayout
                    {
                        Padding = new Thickness(16, 16, 16, 96),
                        Children =
                        {
                            new Label { Text = "No medication yet.", TextColor = Palette.TextMuted }
                                .Bind(IsVisibleProperty, nameof(MedsViewModel.HasMeds), convert: (bool any) => !any),
                            MedParts.Rows(nameof(MedsViewModel.Meds), MedView)
                        }
                    }
                },
                add
            }
        };
    }

    private View MedView()
    {
        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        row.Add(MedParts.Icon(), 0);
        row.Add(new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                new Label { TextColor = Palette.Text, FontSize = 16, FontAttributes = FontAttributes.Bold }.Bind(Label.TextProperty, nameof(MedRow.Name)),
                new Label { TextColor = Palette.Text, FontSize = 14 }.Bind(Label.TextProperty, nameof(MedRow.Detail)),
                MedParts.Muted(nameof(MedRow.Note), nameof(MedRow.HasNote)),
                new Label { FontSize = 14 }.Bind(Label.TextProperty, nameof(MedRow.Stock)).Bind(IsVisibleProperty, nameof(MedRow.HasStock))
                    .Bind(Label.TextColorProperty, nameof(MedRow.IsLow), convert: (bool low) => low ? Palette.Error : Palette.TextMuted)
            }
        }, 1);
        var card = MedParts.Card(row).Bind(OpacityProperty, nameof(MedRow.IsPast), convert: (bool past) => past ? 0.6 : 1.0);
        MedParts.OnTap(card, async () => { if (card.BindingContext is MedRow med) await _once.RunAsync(() => ActionsAsync(med)); });
        var heading = MedParts.Heading("").Bind(Label.TextProperty, nameof(MedRow.Heading)).Bind(IsVisibleProperty, nameof(MedRow.HasHeading));
        heading.Margin = new Thickness(0, 14, 0, 4);
        return new VerticalStackLayout { Children = { heading, card } };
    }

    private async Task ActionsAsync(MedRow med)
    {
        var actions = new List<string> { Edit };
        if (med.CountsStock && !med.IsPast) actions.Add(Refill);
        if (med.IsPast) actions.Add(Again);
        else
        {
            actions.Add(med.IsPaused ? Resume : Pause);
            actions.Add(End);
        }
        switch (await DisplayActionSheetAsync(med.Name, "Cancel", Delete, [.. actions]))
        {
            case Edit:
                await EditAsync(this, _meds, med.Id);
                break;
            case Refill:
                string? got = await DisplayPromptAsync(med.Name, "How many did you get? They are added to what is left.", "Add", "Cancel",
                    maxLength: 8, keyboard: Keyboard.Numeric);
                if (got is not null && !_meds.Refill(med.Id, got)) await DisplayAlertAsync(med.Name, "Enter a number, such as 28.", "OK");
                break;
            case Pause:
                _meds.Pause(med.Id);
                break;
            case Resume or Again:
                _meds.Resume(med.Id);
                break;
            case End:
                if (await DisplayAlertAsync($"Stop taking {med.Name}?", "It moves to \"Past medication\" with its history, and reminders stop.", "Stop", "Cancel"))
                    _meds.End(med.Id);
                break;
            case Delete:
                await DeleteAsync(med);
                break;
        }
    }

    private async Task DeleteAsync(MedRow med)
    {
        const string keep = "Delete, but keep its history", both = "Delete with its history";
        switch (await DisplayActionSheetAsync($"Delete {med.Name}? This can't be undone.", "Cancel", null, keep, both))
        {
            case keep: _meds.Remove(med.Id, history: false); break;
            case both: _meds.Remove(med.Id, history: true); break;
        }
    }

    /// <summary>Opens the editor for a new medication (null) or an existing one.</summary>
    internal static async Task EditAsync(Page page, MedsViewModel meds, Guid? id)
    {
        if (meds.CreateEditor(id) is not { } editor) return;
        if (await MedEditorPage.ShowAsync(page.Navigation, editor) && editor.IsNew) await meds.AddedAsync();
    }
}
