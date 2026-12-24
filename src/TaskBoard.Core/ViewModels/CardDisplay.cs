using System.Globalization;
using System.Text.RegularExpressions;

namespace TaskBoard.Core.ViewModels;

/// <summary>What a card shows in a list: category, title, description preview, steps done, priority and the date line.</summary>
public sealed record CardDisplay(Guid Id, string Title, string CategoryText, string Description,
    Priority Priority, string DateText, bool IsOverdue, string StepsText, bool IsQueued)
{
    public bool HasCategory => CategoryText.Length > 0;
    public bool HasDescription => Description.Length > 0;
    public bool HasSteps => StepsText.Length > 0;
    /// <summary>The steps line, with "Queued" while a prompt waits for the PC.</summary>
    public string StepsLine => IsQueued ? $"{StepsText}  |  Queued" : StepsText;
    public string PriorityText => Priority.ToString();

    /// <summary>One sentence for screen readers.</summary>
    public string AccessibleText =>
        $"{Title}. {Priority} priority. {DateText}." + (HasCategory ? $" Category {CategoryText}." : "")
        + (HasSteps ? $" {StepsText}{(StepsText.Contains('/') ? " done" : "")}." : "")
        + (IsQueued ? " A prompt is queued for the PC." : "");

    /// <summary>Same wording as the desktop card. Overdue means TODO or DOING with a due date before today.
    /// A card of a daily task never is: it stays until the next run replaces it.</summary>
    public static CardDisplay From(CardRecord card, DateOnly today)
    {
        string Date(DateOnly d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

        bool daily = card.DailySourceId is not null;
        bool dueToday = card.IsSameDay && card.DueDate == today;
        bool overdue = card.Status != CardStatus.Done && !daily && !dueToday && card.DueDate < today;
        string date = card.Status == CardStatus.Done ? $"Done {Date(card.CompletedDate ?? card.DueDate)}"
            : daily ? "Daily"
            : dueToday ? "Due today"
            : overdue ? $"Overdue {Date(card.DueDate)}"
            : $"Due {Date(card.DueDate)}";

        return Create(card, date, overdue, Steps.Progress(card));
    }

    /// <summary>A daily task shows "Daily" in place of a date and is never overdue, as on the desktop.</summary>
    public static CardDisplay FromDaily(CardRecord task) => Create(task, "Daily", false, Steps.Progress(task, daily: true));

    private static CardDisplay Create(CardRecord card, string date, bool overdue, string steps)
    {
        // Line breaks would use up the two preview lines
        string description = Regex.Replace(card.Description ?? "", @"\s*[\r\n]+\s*", " ").Trim();
        return new(card.Id, card.Title, (card.Category ?? "").Trim().ToUpperInvariant(), description,
            card.Priority, date, overdue, steps, Steps.AnyQueued(card));
    }
}
