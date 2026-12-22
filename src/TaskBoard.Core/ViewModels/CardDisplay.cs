using System.Globalization;
using System.Text.RegularExpressions;

namespace TaskBoard.Core.ViewModels;

/// <summary>What a card shows in a list: category, title, description preview, priority and the date line.</summary>
public sealed record CardDisplay(Guid Id, string Title, string CategoryText, string Description,
    Priority Priority, string DateText, bool IsOverdue)
{
    public bool HasCategory => CategoryText.Length > 0;
    public bool HasDescription => Description.Length > 0;
    public string PriorityText => Priority.ToString();

    /// <summary>One sentence for screen readers.</summary>
    public string AccessibleText =>
        $"{Title}. {Priority} priority. {DateText}." + (HasCategory ? $" Category {CategoryText}." : "");

    /// <summary>Same wording as the desktop card. Overdue means TODO or DOING with a due date before today.</summary>
    public static CardDisplay From(CardRecord card, DateOnly today)
    {
        string Date(DateOnly d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

        bool dueToday = card.IsSameDay && card.DueDate == today;
        bool overdue = card.Status != CardStatus.Done && !dueToday && card.DueDate < today;
        string date = card.Status == CardStatus.Done ? $"Done {Date(card.CompletedDate ?? card.DueDate)}"
            : dueToday ? "Due today"
            : overdue ? $"Overdue {Date(card.DueDate)}"
            : $"Due {Date(card.DueDate)}";

        return Create(card, date, overdue);
    }

    /// <summary>A daily task shows "Daily" in place of a date and is never overdue, as on the desktop.</summary>
    public static CardDisplay FromDaily(CardRecord task) => Create(task, "Daily", false);

    private static CardDisplay Create(CardRecord card, string date, bool overdue)
    {
        // Line breaks would use up the two preview lines
        string description = Regex.Replace(card.Description ?? "", @"\s*[\r\n]+\s*", " ").Trim();
        return new(card.Id, card.Title, (card.Category ?? "").Trim().ToUpperInvariant(), description,
            card.Priority, date, overdue);
    }
}
