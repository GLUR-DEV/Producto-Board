using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class WidgetBoardTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static CardRecord Card(string title, CardStatus status = CardStatus.Doing, int due = 3, params bool[] steps) => new()
    {
        Title = title, Status = status, DueDate = Today.AddDays(due),
        Steps = steps.Select((done, i) => new StepRecord { Text = "s", Done = done, Order = i }).ToList()
    };

    private static WidgetBoard Read(CardStatus column, params CardRecord[] cards) =>
        WidgetBoard.From(new BoardDocument { Cards = [.. cards] }, column, Today, null, Now);

    [Fact]
    public void Shows_the_cards_of_its_column_in_board_order()
    {
        var urgent = Card("Urgent");
        urgent.Priority = Priority.High;
        var gone = Card("Gone");
        gone.Deleted = "x";
        var board = Read(CardStatus.Doing, Card("Later", due: 9), Card("Late", due: -1, steps: [true, false, false]), urgent, gone,
            Card("Other", CardStatus.Todo));

        Assert.Equal(["Urgent", "Late", "Later"], board.Cards.Select(c => c.Title));
        Assert.Equal(("DOING", 3, "3 cards", "1 overdue", ""), (board.Title, board.Count, board.CountText, board.OverdueText, board.MoreText));
        Assert.Equal(("Overdue 21 Dec 2026", true, "1/3"), (board.Cards[1].DateText, board.Cards[1].IsOverdue, board.Cards[1].Steps));
        Assert.Equal("", board.Cards[0].Steps);
    }

    [Fact]
    public void Only_done_is_cut_off_and_keeps_its_full_count()
    {
        CardRecord[] Many(CardStatus status) => Enumerable.Range(0, 25).Select(i => Card($"{i}", status)).ToArray();
        var done = Read(CardStatus.Done, Many(CardStatus.Done));
        Assert.Equal((25, 20, "5 more in the app"), (done.Count, done.Cards.Count, done.MoreText));
        Assert.Equal(25, Read(CardStatus.Todo, Many(CardStatus.Todo)).Cards.Count);
    }

    [Fact]
    public void An_empty_column_has_no_overdue_text()
    {
        var board = Read(CardStatus.Todo);
        Assert.Equal((0, "0 cards", ""), (board.Count, board.CountText, board.OverdueText));
    }

    [Fact]
    public void Tells_the_last_sync_only_after_a_day()
    {
        string Stale(DateTimeOffset? last) => WidgetBoard.From(new BoardDocument(), CardStatus.Todo, Today, last, Now).StaleText;
        Assert.Equal("", Stale(null));
        Assert.Equal("", Stale(Now.AddHours(-23)));
        Assert.StartsWith("Last synced ", Stale(Now.AddHours(-24)));
    }

    [Fact]
    public void Changes_by_itself_at_midnight_or_when_the_last_sync_gets_old()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(2), "t", "t");
        var midnight = new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.FromHours(2));
        Assert.Equal(midnight, WidgetBoard.NextChange(Now, zone, null));
        Assert.Equal(midnight, WidgetBoard.NextChange(Now, zone, Now)); // midnight comes first
        Assert.Equal(midnight, WidgetBoard.NextChange(Now, zone, Now.AddDays(-3))); // old already
        Assert.Equal(Now.AddHours(1), WidgetBoard.NextChange(Now, zone, Now.AddHours(-23)));
    }

    [Theory]
    [InlineData(0, 40)]
    [InlineData(74, 70)]
    [InlineData(100, 100)]
    [InlineData(500, 100)]
    public void Opacity_stays_within_its_steps(int given, int expected) => Assert.Equal(expected, WidgetBoard.Opacity(given));

    [Fact]
    public void Links_survive_the_trip_to_the_app()
    {
        foreach (var link in new[] { WidgetLink.NewCard, new(CardStatus.Done), new(CardStatus.Doing, Guid.NewGuid()) })
            Assert.Equal(link, WidgetLink.Parse(link.ToString()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("taskboard://meds")]
    [InlineData("taskboard://pair?host=pc")]
    [InlineData("taskboard://widget/")]
    [InlineData("taskboard://widget/7")]
    [InlineData("taskboard://widget/Doing/nonsense")]
    [InlineData("taskboard://widget/Doing/1/2")]
    public void Other_addresses_are_not_links(string? url) => Assert.Null(WidgetLink.Parse(url));

    [Fact]
    public async Task A_sync_is_remembered_until_unpairing()
    {
        using var r = new PhoneRig();
        await r.Sync.SyncNowAsync();
        PhoneSettings Saved() => PhoneSettings.Load(Path.Combine(r.Board.Folder, "phone-settings.json"));
        Assert.NotNull(Saved().LastSync);
        await new PairingService(r.Board, r.Tokens, r.Settings, _ => r.Pc).UnpairAsync();
        Assert.Null(Saved().LastSync);
    }

    [Fact]
    public async Task A_failed_sync_does_not_count()
    {
        using var r = new PhoneRig();
        r.Pc.SyncHttp = 500;
        await r.Sync.SyncNowAsync();
        Assert.Null(r.Settings.LastSync);
    }

    [Fact]
    public void A_step_has_a_second_line_only_with_something_to_show()
    {
        var step = new StepRow(Guid.NewGuid(), true) { Text = "Buy batteries" };
        Assert.True(step.IsPlain);
        var told = new List<string?>();
        step.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        step.Version = "1.5";
        Assert.True(step.HasDetails);
        Assert.Contains(nameof(StepRow.IsPlain), told);
        (step.Version, step.Prompt) = ("", "Do it");
        Assert.True(step.HasDetails);
        (step.Prompt, step.KindText) = ("", "Code");
        Assert.False(step.IsPlain);
    }
}
