using System.ComponentModel;
using CommunityToolkit.Maui.Markup;
using Microsoft.Maui.Controls.Shapes;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Mobile.Services;

namespace TaskBoard.Mobile.Views;

/// <summary>Shows a card or daily task and its steps. Steps are changed here and saved at once; Edit opens the editor.</summary>
public sealed class CardViewPage : ContentPage
{
    private const string EditStep = "Edit", AddPrompt = "Add prompt", Up = "Move up", Down = "Move down", Remove = "Delete";

    private readonly CardPageViewModel _card;
    private readonly CardListViewModel _list;
    private readonly TaskCompletionSource<bool> _closed = new();
    private readonly TaskCompletionSource _gone = new();
    private readonly VerticalStackLayout _links = new() { Spacing = 8 };
    private readonly VerticalStackLayout _steps = new() { Spacing = 10 };
    private readonly BoxView _dropLine = new()
    {
        Color = Palette.Accent, HeightRequest = 2, VerticalOptions = LayoutOptions.Start, InputTransparent = true, IsVisible = false
    };
    private readonly ScrollView _scroll = new();
    private bool _busy; // another page or question is open over this one, or a step is being dragged

    // A step that is being dragged
    private View? _dragged;
    private IDispatcherTimer? _dragScroll;
    private Guid? _dropBefore; // null is the end of the list
    private float _finger;

    /// <summary>Opens the view over the current page. Returns once it has closed.</summary>
    /// <param name="step">The step to open and bring into view.</param>
    public static async Task ShowAsync(INavigation navigation, CardListViewModel list, Guid id, Guid? step = null)
    {
        using var card = list.OpenCard(id);
        if (card is null) return;
        var page = new CardViewPage(card, list);
        await navigation.PushModalAsync(page);
        // The window can go without closing the page, and the board outlasts it
        if (page.Window is { } window) window.Destroying += (_, _) => card.Dispose();
        if (step is { } wanted) await page.ShowStepAsync(wanted);
        bool delete = await page._closed.Task;
        try { await navigation.PopModalAsync(); }
        finally { page._gone.TrySetResult(); }
        if (delete) list.RequestDelete(id);
    }

    public Guid CardId => _card.Id;

    public async Task ShowStepAsync(Guid id)
    {
        if (_card.Steps.FirstOrDefault(s => s.Id == id) is not { } step) return;
        step.IsExpanded = true;
        await Task.Delay(250); // until it has its place
        if (_steps.Children.OfType<View>().FirstOrDefault(v => v.BindingContext == step) is { } view)
            await _scroll.ScrollToAsync(view, ScrollToPosition.Start, true);
    }

    /// <summary>Closes the view for something else to open. False when a page or question is open over it.</summary>
    public async Task<bool> TryCloseAsync()
    {
        if (_busy) return false;
        _closed.TrySetResult(false);
        await _gone.Task;
        return true;
    }

    private CardViewPage(CardPageViewModel card, CardListViewModel list)
    {
        (_card, _list) = (card, list);
        BindingContext = card;
        BackgroundColor = Palette.Window;

        var close = CardEditorPage.SmallButton("Close", Palette.Column);
        close.Clicked += (_, _) => _closed.TrySetResult(false);
        var edit = CardEditorPage.SmallButton("Edit", Palette.Accent);
        edit.Clicked += async (_, _) => await OverAsync(EditCardAsync);
        var header = new Grid
        {
            Padding = new Thickness(16, 8), BackgroundColor = Palette.Chrome,
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
        header.Add(close, 0);
        header.Add(new Label
        {
            Text = card.IsDaily ? "Daily task" : "Card", TextColor = Palette.Text, FontSize = 18,
            FontAttributes = FontAttributes.Bold, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center
        }, 1);
        header.Add(edit, 2);

        const string display = nameof(CardPageViewModel.Display) + ".", record = nameof(CardPageViewModel.Card) + ".";
        var category = new Label { FontSize = 12, TextColor = Palette.TextMuted }
            .Bind(Label.TextProperty, display + nameof(CardDisplay.CategoryText))
            .Bind(IsVisibleProperty, display + nameof(CardDisplay.HasCategory));
        var title = new Label { FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Palette.Text }
            .Bind(Label.TextProperty, record + nameof(CardRecord.Title));
        var pill = new Border
        {
            Padding = new Thickness(10, 2), StrokeThickness = 0, VerticalOptions = LayoutOptions.Center,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new Label { FontSize = 12 }
                .Bind(Label.TextProperty, display + nameof(CardDisplay.PriorityText))
                .Bind(Label.TextColorProperty, display + nameof(CardDisplay.Priority), converter: new PriorityColorConverter(text: true))
        }.Bind(BackgroundColorProperty, display + nameof(CardDisplay.Priority), converter: new PriorityColorConverter(text: false));
        var date = new Label { FontSize = 13, VerticalOptions = LayoutOptions.Center }
            .Bind(Label.TextProperty, display + nameof(CardDisplay.DateText))
            .Bind(Label.TextColorProperty, display + nameof(CardDisplay.IsOverdue), converter: new OverdueColorConverter());
        var description = new Label { FontSize = 15, TextColor = Palette.Text, Margin = new Thickness(0, 8, 0, 0) }
            .Bind(Label.TextProperty, record + nameof(CardRecord.Description),
                convert: (string? text) => (text ?? "").ReplaceLineEndings("\n").Trim()) // saved with Windows line breaks
            .Bind(IsVisibleProperty, display + nameof(CardDisplay.HasDescription));

        BindableLayout.SetItemsSource(_steps, card.Steps);
        BindableLayout.SetItemTemplate(_steps, new DataTemplate(StepView));
        BindableLayout.SetEmptyView(_steps, new Label { Text = "No steps yet. Add the first one below.", TextColor = Palette.TextMuted });

        var body = new VerticalStackLayout
        {
            Padding = 16, Spacing = 6,
            Children =
            {
                category, title, new HorizontalStackLayout { Spacing = 10, Children = { pill, date } }, description, _links,
                new BoxView { HeightRequest = 1, Color = Palette.CardBorder, Margin = new Thickness(0, 10) },
                new Label { FontAttributes = FontAttributes.Bold, TextColor = Palette.TextMuted }
                    .Bind(Label.TextProperty, nameof(CardPageViewModel.StepsTitle)),
                new Grid { Children = { _steps, _dropLine } }
            }
        };

        var page = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        page.Add(header, 0, 0);
        _scroll.Content = body;
        page.Add(_scroll, 0, 1);
        page.Add(AddRow(), 0, 2);
        Content = page;
        // Keeps the header clear of the status bar and the add row clear of the keyboard
        SafeAreaEdges = SafeAreaEdges.All;

        ShowLinks();
        card.PropertyChanged += OnCardChanged;
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CardPageViewModel.Card)) ShowLinks();
        if (e.PropertyName == nameof(CardPageViewModel.IsGone)) CloseIfGone();
    }

    /// <summary>Deleted elsewhere. With something open over this page it waits until that closes.</summary>
    private void CloseIfGone()
    {
        if (_card.IsGone && !_busy) _closed.TrySetResult(false);
    }

    /// <summary>Runs something that opens over this page, one at a time.</summary>
    private async Task OverAsync(Func<Task> show)
    {
        if (_busy) return;
        _busy = true;
        try { await show(); }
        finally { _busy = false; }
        CloseIfGone();
    }

    private async Task EditCardAsync()
    {
        if (_list.CreateEditor(_card.Id) is not { } editor) return;
        if (await CardEditorPage.ShowAsync(Navigation, editor) == EditorResult.Delete) _closed.TrySetResult(true);
    }

    // ---- Parts --------------------------------------------------------------

    private void ShowLinks()
    {
        _links.Clear();
        foreach (var resource in _card.Card.Resources)
        {
            // Paths belong to the PC, so here they are only shown
            string address = ResourceAddress.Clean(resource.Url);
            bool web = resource.Kind == ResourceKind.Web && ResourceAddress.IsWeb(address);
            _links.Add(Link(web ? resource.Label : $"{resource.Label}: {address}", web ? address : null));
        }
        string repo = _card.Card.GitHub.Trim();
        if (repo.Length > 0) _links.Add(Link(repo, GitHubRepo.IsValid(repo) ? GitHubRepo.ToUrl(repo) : null));
        if (_card.Card.Folder.Length > 0) _links.Add(Link($"Project folder: {_card.Card.Folder}", null));
        _links.IsVisible = _links.Count > 0;
    }

    private Label Link(string text, string? address)
    {
        var label = new Label
        {
            Text = text, FontSize = 15, Padding = new Thickness(0, 6), TextColor = address is null ? Palette.TextMuted : Palette.Accent
        };
        if (address is not null) OnTap(label, () => OverAsync(() => LinkOpener.OpenAsync(this, address)));
        return label;
    }

    private static void OnTap(View view, Func<Task> action)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await action();
        view.GestureRecognizers.Add(tap);
    }

    private View AddRow()
    {
        var text = new Entry
        {
            Placeholder = "Add a step", MaxLength = Limits.StepText, TextColor = Palette.Text,
            PlaceholderColor = Palette.TextMuted, BackgroundColor = Palette.Field, ReturnType = ReturnType.Done
        }.SemanticDescription("New step");
        var add = CardEditorPage.SmallButton("Add", Palette.Accent);
        void Add()
        {
            if (_card.AddStep(text.Text ?? "")) text.Text = "";
        }
        add.Clicked += (_, _) => Add();
        text.Completed += (_, _) => Add();
        var row = new Grid
        {
            Padding = new Thickness(16, 8), ColumnSpacing = 6, BackgroundColor = Palette.Chrome,
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) },
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }
        };
        var error = new Label { TextColor = Palette.Error, FontSize = 13 }
            .Bind(Label.TextProperty, nameof(CardPageViewModel.StepError))
            .Bind(IsVisibleProperty, nameof(CardPageViewModel.HasStepError));
        row.Add(error, 0, 0);
        row.SetColumnSpan(error, 2);
        row.Add(text, 0, 1);
        row.Add(add, 1, 1);
        // Below the text, which needs the width
        var version = StepEditorPage.VersionEntry(nameof(CardPageViewModel.NewVersion));
        var kind = StepEditorPage.KindPicker(nameof(CardPageViewModel.NewKind));
        (version.WidthRequest, kind.WidthRequest) = (110, 110);
        var details = new HorizontalStackLayout { Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { version, kind } }
            .Bind(IsVisibleProperty, nameof(CardPageViewModel.HasGitHub));
        row.Add(details, 0, 2);
        row.SetColumnSpan(details, 2);
        return row.Bind(IsVisibleProperty, nameof(CardPageViewModel.CanAddStep));
    }

    private View StepView()
    {
        // A label, not a CheckBox, because that one also reports the changes that come from the board
        var tick = new Label { FontSize = 24, WidthRequest = 36, TextColor = Palette.Accent, VerticalOptions = LayoutOptions.Start }
            .Bind(Label.TextProperty, nameof(StepRow.Done), convert: (bool done) => done ? "\u2611" : "\u2610")
            .Bind(SemanticProperties.DescriptionProperty, nameof(StepRow.Done), convert: (bool done) => done ? "Done" : "Not done")
            .Bind(IsVisibleProperty, nameof(StepRow.CanTick));
        var text = new Label { FontSize = 16, Padding = new Thickness(0, 6, 8, 6), VerticalOptions = LayoutOptions.Start }
            .Bind(Label.TextProperty, nameof(StepRow.Text))
            .Bind(Label.TextColorProperty, nameof(StepRow.Done), convert: (bool done) => done ? Palette.TextMuted : Palette.Text)
            .Bind(Label.TextDecorationsProperty, nameof(StepRow.Done),
                convert: (bool done) => done ? TextDecorations.Strikethrough : TextDecorations.None);
        var version = new Label { FontSize = 14, TextColor = Palette.TextMuted, VerticalOptions = LayoutOptions.Center }
            .Bind(Label.TextProperty, nameof(StepRow.Version))
            .Bind(IsVisibleProperty, nameof(StepRow.HasVersion));
        var kind = new Label { FontSize = 14, TextColor = Palette.TextMuted, VerticalOptions = LayoutOptions.Center }
            .Bind(Label.TextProperty, nameof(StepRow.KindText))
            .Bind(IsVisibleProperty, nameof(StepRow.HasKind));
        var prompt = CardEditorPage.SmallButton("Prompt", Palette.Column)
            .Bind(Button.TextProperty, nameof(StepRow.PromptLabel))
            .Bind(IsVisibleProperty, nameof(StepRow.HasPrompt))
            .Bind(BackgroundColorProperty, nameof(StepRow.IsExpanded), convert: (bool open) => open ? Palette.Accent : Palette.Column);
        // A plain step has the actions beside its text, any other step on the line below it
        var more = CardEditorPage.SmallButton("...", Palette.Column).SemanticDescription("Step actions");
        var moreBeside = CardEditorPage.SmallButton("...", Palette.Column).SemanticDescription("Step actions")
            .Bind(IsVisibleProperty, nameof(StepRow.IsPlain));
        moreBeside.VerticalOptions = LayoutOptions.Start;

        var handle = new Label
        {
            Text = "\u2261", FontSize = 26, WidthRequest = 36, HeightRequest = 40, TextColor = Palette.TextMuted, VerticalOptions = LayoutOptions.Start,
            HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center
        }.SemanticDescription("Drag to reorder. The step actions can also move it.");

        // The text gets all the width that the tick and the handle leave. No column spacing, because hidden columns would take it too.
        var details = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }
        }.Bind(IsVisibleProperty, nameof(StepRow.HasDetails));
        prompt.Margin = new Thickness(8, 0);
        details.Add(new HorizontalStackLayout { Spacing = 10, Children = { version, kind } }, 0);
        details.Add(prompt, 1);
        details.Add(more, 2);

        var line = new Grid
        {
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }
        };
        line.Add(tick, 0);
        line.Add(text, 1);
        line.Add(moreBeside, 2);
        line.Add(handle, 3);
        line.Add(details, 1, 1);
        line.SetColumnSpan(details, 3);

        var copy = CardEditorPage.SmallButton("Copy", Palette.Accent);
        var edit = CardEditorPage.SmallButton("Edit", Palette.Column);
        // Not on a daily task: its prompts are run on the copies in TODO
        var run = CardEditorPage.SmallButton("Run on PC", Palette.Column)
            .Bind(Button.TextProperty, nameof(StepRow.IsQueued), convert: (bool queued) => queued ? "Queued - cancel" : "Run on PC")
            .Bind(IsVisibleProperty, nameof(StepRow.CanTick));
        var autorun = CardEditorPage.SmallButton("Autorun", Palette.Column).Bind(IsVisibleProperty, nameof(StepRow.CanAutorun));
        var stop = CardEditorPage.SmallButton("Stop", Palette.Column).Bind(IsVisibleProperty, nameof(StepRow.IsActive));
        var buttons = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, JustifyContent = Microsoft.Maui.Layouts.FlexJustify.End };
        foreach (var button in new[] { copy, edit, run, autorun, stop })
        {
            button.Margin = new Thickness(8, 4, 0, 4);
            buttons.Add(button);
        }
        var opened = new Border
        {
            BackgroundColor = Palette.Field, Stroke = Palette.CardBorder, StrokeThickness = 1, Padding = 12,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new Label { FontSize = 14, TextColor = Palette.Text }.Bind(Label.TextProperty, nameof(StepRow.Prompt)),
                    new Label { FontSize = 12, TextColor = Palette.TextMuted }
                        .Bind(Label.TextProperty, nameof(StepRow.LastRunText))
                        .Bind(IsVisibleProperty, nameof(StepRow.HasLastRun)),
                    buttons, RunView()
                }
            }
        }.Bind(IsVisibleProperty, nameof(StepRow.ShowPrompt));

        var view = new VerticalStackLayout { Spacing = 6, Children = { line, opened } };
        async Task With(Func<StepRow, Task> action)
        {
            if (view.BindingContext is StepRow step) await action(step);
        }
        DragHandle.Attach(handle, () => StartDrag(view), MoveDrag, EndDrag);
        OnTap(tick, () => With(TickAsync));
        OnTap(text, () => With(TickAsync));
        prompt.Clicked += async (_, _) => await With(step => { step.IsExpanded = !step.IsExpanded; return Task.CompletedTask; });
        foreach (var button in new[] { more, moreBeside })
            button.Clicked += async (_, _) => await With(step => OverAsync(() => ActionsAsync(step)));
        edit.Clicked += async (_, _) => await With(step => OverAsync(() => EditStepAsync(step)));
        run.Clicked += async (_, _) => await With(step =>
        {
            _card.SetQueued(step.Id, !step.IsQueued);
            return Task.CompletedTask;
        });
        autorun.Clicked += async (_, _) => await With(step => OverAsync(() => AutorunAsync(step)));
        stop.Clicked += async (_, _) => await With(step => { _card.StopRun(step.Id); return Task.CompletedTask; });
        copy.Clicked += async (_, _) => await With(async step =>
        {
            await Clipboard.Default.SetTextAsync(step.Prompt);
            copy.Text = "Copied";
            await Task.Delay(1500);
            copy.Text = "Copy";
        });
        return view;
    }

    // ---- Autorun ------------------------------------------------------------

    /// <summary>How the step's run stands, the conversation, and the box to answer in.</summary>
    private View RunView()
    {
        var talk = new VerticalStackLayout { Spacing = 10 }.Bind(BindableLayout.ItemsSourceProperty, nameof(StepRow.Messages));
        BindableLayout.SetItemTemplate(talk, new DataTemplate(() => new VerticalStackLayout
        {
            Children =
            {
                new Label { FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Palette.TextMuted }
                    .Bind(Label.TextProperty, nameof(RunMessage.FromClaude), convert: (bool claude) => claude ? "Claude" : "You"),
                new Label { FontSize = 14, TextColor = Palette.Text }.Bind(Label.TextProperty, nameof(RunMessage.Text))
            }
        }));
        var allow = new Switch { OnColor = Palette.Accent }
            .Bind(Switch.IsToggledProperty, nameof(StepRow.AllowEdits), BindingMode.TwoWay).SemanticDescription("Allow edits");
        var edits = new HorizontalStackLayout
        {
            Spacing = 8, Children = { new Label { Text = "Allow edits", TextColor = Palette.Text, VerticalOptions = LayoutOptions.Center }, allow }
        }.Bind(IsVisibleProperty, nameof(StepRow.AsksForEdits));
        var send = CardEditorPage.SmallButton("Send", Palette.Accent);
        send.Clicked += async (_, _) =>
        {
            if (send.BindingContext is StepRow step) await OverAsync(() => AnswerAsync(step));
        };
        var last = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        last.Add(edits, 0);
        last.Add(send, 1);
        var answer = new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new Editor
                {
                    Placeholder = "Answer Claude", MaxLength = Limits.Prompt, AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 80,
                    TextColor = Palette.Text, PlaceholderColor = Palette.TextMuted, BackgroundColor = Palette.Window
                }.Bind(Editor.TextProperty, nameof(StepRow.Answer), BindingMode.TwoWay).SemanticDescription("Answer"),
                last
            }
        }.Bind(IsVisibleProperty, nameof(StepRow.CanAnswer));
        return new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new BoxView { HeightRequest = 1, Color = Palette.CardBorder },
                new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Palette.TextMuted }
                    .Bind(Label.TextProperty, nameof(StepRow.RunLine)),
                new Label { FontSize = 14, TextColor = Palette.Error }
                    .Bind(Label.TextProperty, nameof(StepRow.RunError)).Bind(IsVisibleProperty, nameof(StepRow.HasRunError)),
                talk,
                new Label { FontSize = 12, TextColor = Palette.TextMuted }
                    .Bind(Label.TextProperty, nameof(StepRow.RunNote)).Bind(IsVisibleProperty, nameof(StepRow.HasRunNote)),
                answer
            }
        }.Bind(IsVisibleProperty, nameof(StepRow.HasRun));
    }

    private async Task AutorunAsync(StepRow step)
    {
        bool folder = _card.Card.Folder.Trim().Length > 0; // without one there is nothing to agree to
        if (folder && !await DisplayAlertAsync("Run now on your PC?", _card.ConfirmText(step.Id), "Run", "Cancel")) return;
        if (folder) await AskNotificationsAsync();
        await SentAsync(_card.Autorun(step.Id));
    }

    private async Task AnswerAsync(StepRow step)
    {
        if (!string.IsNullOrWhiteSpace(step.Answer))
        {
            if (!await DisplayAlertAsync("Send this to Claude on your PC?", _card.ConfirmText(step.Id, answer: true), "Send", "Cancel")) return;
            await AskNotificationsAsync();
        }
        await SentAsync(_card.SendAnswer(step.Id));
    }

    /// <param name="problem">Why nothing was sent, or null.</param>
    private async Task SentAsync(string? problem)
    {
        if (problem is not null) await DisplayAlertAsync("Not sent", problem, "OK");
    }

    /// <summary>The end of the run is told with a notification. Asked before sending, as a short run can end while the question is open.</summary>
    private static async Task AskNotificationsAsync()
    {
        var system = IPlatformApplication.Current!.Services.GetRequiredService<IBackgroundSync>();
        if (!system.NotificationsAllowed) await system.AskNotificationsAsync();
    }

    // ---- Dragging a step ----------------------------------------------------

    private bool StartDrag(View step)
    {
        if (_busy) return false;
        _busy = true;
        _dragged = step;
        step.Opacity = 0.4;
        _dropLine.IsVisible = true;
        _dragScroll = Dispatcher.CreateTimer();
        _dragScroll.Interval = TimeSpan.FromMilliseconds(30);
        _dragScroll.Tick += (_, _) => ScrollWhileDragging();
        _dragScroll.Start();
        return true;
    }

    private void MoveDrag(float finger)
    {
        _finger = finger;
        var rows = _steps.Children.OfType<View>().ToList();
        if (_dragged is null || rows.Count == 0) return;
        double y = DragHandle.Within(_steps, finger);
        var next = rows.Find(r => y < r.Y + r.Height / 2);
        _dropBefore = (next?.BindingContext as StepRow)?.Id;
        _dropLine.TranslationY = next is null ? rows[^1].Y + rows[^1].Height + 4 : Math.Max(0, next.Y - 6); // in the middle of the gap
    }

    /// <summary>Near the upper or lower edge the page scrolls along.</summary>
    private async void ScrollWhileDragging()
    {
        const double edge = 56, speed = 10;
        double y = DragHandle.Within(_scroll, _finger);
        double by = y < edge ? -speed : y > _scroll.Height - edge ? speed : 0;
        double to = Math.Clamp(_scroll.ScrollY + by, 0, Math.Max(0, _scroll.ContentSize.Height - _scroll.Height));
        if (_dragged is null || by == 0 || to == _scroll.ScrollY) return;
        await _scroll.ScrollToAsync(0, to, false);
        MoveDrag(_finger);
    }

    private void EndDrag(bool drop)
    {
        if (_dragged is not { } view) return;
        _dragScroll?.Stop();
        (_dragged, _dragScroll, _busy) = (null, null, false);
        _dropLine.IsVisible = false;
        view.Opacity = 1;
        if (drop && view.BindingContext is StepRow step) _card.PlaceStep(step.Id, _dropBefore);
        CloseIfGone();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        EndDrag(false);
    }

    // ---- Steps --------------------------------------------------------------

    private async Task TickAsync(StepRow step)
    {
        if (_busy || !step.CanTick || !_card.SetDone(step.Id, !step.Done)) return;
        await OverAsync(async () =>
        {
            if (await DisplayAlertAsync("All steps are done", "Move this card to DONE?", "Move", "Not now")) _card.MoveToDone();
        });
    }

    private async Task ActionsAsync(StepRow step)
    {
        int at = _card.Steps.IndexOf(step);
        var actions = new List<string> { EditStep };
        if (!step.HasPrompt) actions.Add(AddPrompt);
        if (at > 0) actions.Add(Up);
        if (at < _card.Steps.Count - 1) actions.Add(Down);
        switch (await DisplayActionSheetAsync(step.Text, "Cancel", Remove, [.. actions]))
        {
            case EditStep:
                await EditStepAsync(step);
                break;
            case AddPrompt:
                await EditStepAsync(step, addPrompt: true);
                break;
            case Up:
                _card.MoveStep(step.Id, up: true);
                break;
            case Down:
                _card.MoveStep(step.Id, up: false);
                break;
            case Remove:
                if (await DisplayAlertAsync("Delete step?", step.Text, "Delete", "Cancel")) _card.DeleteStep(step.Id);
                break;
        }
    }

    private async Task EditStepAsync(StepRow step, bool addPrompt = false)
    {
        if (_card.CreateStepEditor(step.Id, addPrompt) is { } editor) await StepEditorPage.ShowAsync(Navigation, editor);
    }

    protected override bool OnBackButtonPressed()
    {
        _closed.TrySetResult(false);
        return true; // the page is closed by ShowAsync
    }
}
