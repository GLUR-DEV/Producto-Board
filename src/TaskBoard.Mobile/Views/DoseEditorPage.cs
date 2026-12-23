using CommunityToolkit.Maui.Markup;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>Corrects one dose: taken, skipped or missed, the time it was taken, or removes it.</summary>
public sealed class DoseEditorPage : ContentPage
{
    private readonly DoseEditorViewModel _dose;
    private readonly TaskCompletionSource _closed = new();

    /// <param name="dose">Null when the dose has gone meanwhile.</param>
    public static async Task ShowAsync(Page over, DoseEditorViewModel? dose)
    {
        if (dose is null) return;
        var page = new DoseEditorPage(dose);
        await over.Navigation.PushModalAsync(page);
        await page._closed.Task;
        await over.Navigation.PopModalAsync();
    }

    private DoseEditorPage(DoseEditorViewModel dose)
    {
        _dose = dose;
        BindingContext = dose;
        BackgroundColor = Palette.Window;

        var states = new Grid { ColumnSpacing = 8, IsVisible = dose.CanChooseState };
        foreach (var state in new[] { DoseState.Taken, DoseState.Skipped, DoseState.Missed })
        {
            states.ColumnDefinitions.Add(new(GridLength.Star));
            var button = new Button { Text = state.ToString(), TextColor = Palette.Text, Padding = 0, HeightRequest = 44 }
                .Bind(BackgroundColorProperty, nameof(DoseEditorViewModel.State), convert: (DoseState chosen) => chosen == state ? Palette.Accent : Palette.Column);
            button.Clicked += (_, _) => dose.State = state;
            states.Add(button, states.ColumnDefinitions.Count - 1);
        }

        var when = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        when.Add(new DatePicker { Format = "ddd d MMM yyyy", TextColor = Palette.Text, BackgroundColor = Palette.Field }
            .Bind(DatePicker.DateProperty, nameof(DoseEditorViewModel.Date), BindingMode.TwoWay).SemanticDescription("Day it was taken"), 0);
        when.Add(new TimePicker { Format = "h:mm tt", TextColor = Palette.Text, BackgroundColor = Palette.Field }
            .Bind(TimePicker.TimeProperty, nameof(DoseEditorViewModel.At), BindingMode.TwoWay).SemanticDescription("Time it was taken"), 1);

        var remove = new Button
        {
            Text = "Remove this entry", TextColor = Palette.Error, BackgroundColor = Palette.Column, Margin = new Thickness(0, 20, 0, 0), IsVisible = dose.CanRemove
        };
        remove.Clicked += async (_, _) =>
        {
            if (!await DisplayAlertAsync("Remove this entry?", "If the dose can still be taken, it waits for an answer again. Your stock is corrected.", "Remove", "Cancel")) return;
            _dose.Remove();
            _closed.TrySetResult();
        };

        var page = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        page.Add(MedParts.EditorHeader("Dose", () => { _closed.TrySetResult(); return Task.CompletedTask; }, SaveAsync), 0, 0);
        page.Add(new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16, Spacing = 8,
                Children =
                {
                    MedParts.Heading(dose.Title), new Label { Text = dose.Subtitle, TextColor = Palette.TextMuted },
                    new Label { TextColor = Palette.Error }.Bind(Label.TextProperty, nameof(DoseEditorViewModel.Error))
                        .Bind(IsVisibleProperty, nameof(DoseEditorViewModel.HasError)),
                    states,
                    new VerticalStackLayout { Spacing = 6, Children = { CardEditorPage.Caption("Taken at"), when } }
                        .Bind(IsVisibleProperty, nameof(DoseEditorViewModel.IsTaken)),
                    remove
                }
            }
        }, 0, 1);
        Content = page;
        SafeAreaEdges = SafeAreaEdges.All;
    }

    private async Task SaveAsync()
    {
        var result = _dose.Save();
        if (result == SaveResult.Invalid) return;
        if (result == SaveResult.DeletedElsewhere)
            await DisplayAlertAsync("Task Board", "This was removed on another device, so nothing was saved.", "OK");
        _closed.TrySetResult();
    }

    protected override bool OnBackButtonPressed()
    {
        _closed.TrySetResult();
        return true; // the page is closed by ShowAsync
    }
}
