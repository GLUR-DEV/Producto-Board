using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class CardDisplayTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);

    private static CardRecord Card(Action<CardRecord>? change = null)
    {
        var card = new CardRecord { Title = "Fix it", DueDate = Today.AddDays(3), Priority = Priority.High, Status = CardStatus.Todo };
        change?.Invoke(card);
        return card;
    }

    [Fact]
    public void Future_card_says_due_and_the_date()
    {
        var d = CardDisplay.From(Card(), Today);
        Assert.Equal("Due 25 Dec 2026", d.DateText);
        Assert.False(d.IsOverdue);
        Assert.Equal("High", d.PriorityText);
    }

    [Fact]
    public void Same_day_card_says_due_today_only_on_its_day()
    {
        var onTheDay = CardDisplay.From(Card(c => { c.IsSameDay = true; c.DueDate = Today; }), Today);
        Assert.Equal("Due today", onTheDay.DateText);
        Assert.False(onTheDay.IsOverdue);

        var nextDay = CardDisplay.From(Card(c => { c.IsSameDay = true; c.DueDate = Today; }), Today.AddDays(1));
        Assert.Equal("Overdue 22 Dec 2026", nextDay.DateText);
        Assert.True(nextDay.IsOverdue);
    }

    [Theory]
    [InlineData(CardStatus.Todo, true)]
    [InlineData(CardStatus.Doing, true)]
    [InlineData(CardStatus.Done, false)]
    public void Only_todo_and_doing_cards_can_be_overdue(CardStatus status, bool overdue)
    {
        var d = CardDisplay.From(Card(c => { c.Status = status; c.DueDate = Today.AddDays(-2); c.CompletedDate = Today; }), Today);
        Assert.Equal(overdue, d.IsOverdue);
    }

    [Fact]
    public void Done_card_shows_the_completed_date_or_falls_back_to_the_due_date()
    {
        var withDate = CardDisplay.From(Card(c => { c.Status = CardStatus.Done; c.CompletedDate = new DateOnly(2026, 12, 1); }), Today);
        Assert.Equal("Done 01 Dec 2026", withDate.DateText);
        var without = CardDisplay.From(Card(c => c.Status = CardStatus.Done), Today);
        Assert.Equal("Done 25 Dec 2026", without.DateText);
    }

    [Fact]
    public void Category_is_upper_case_and_description_loses_its_line_breaks()
    {
        var d = CardDisplay.From(Card(c => { c.Category = " work "; c.Description = "one\r\n\r\n  two\nthree "; }), Today);
        Assert.Equal("WORK", d.CategoryText);
        Assert.True(d.HasCategory);
        Assert.Equal("one two three", d.Description);
        var empty = CardDisplay.From(Card(), Today);
        Assert.False(empty.HasCategory);
        Assert.False(empty.HasDescription);
    }

    [Fact]
    public void Accessible_text_names_title_priority_and_date()
    {
        var d = CardDisplay.From(Card(c => c.Category = "ops"), Today);
        Assert.Equal("Fix it. High priority. Due 25 Dec 2026. Category OPS.", d.AccessibleText);
    }
}
