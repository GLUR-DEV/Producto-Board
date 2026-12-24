using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TaskBoard.Models;

public enum Priority
{
    High,
    Medium,
    Low
}

public enum CardStatus
{
    Todo,
    Doing,
    Done
}

public sealed class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>Free text category, picked from (or added to) the remembered categories.</summary>
    public string Category { get; set; } = "";

    /// <summary>General resource links (label + URL), at most <see cref="ResourceLink.MaxPerCard"/>.</summary>
    public List<ResourceLink> Resources { get; set; } = new();

    /// <summary>Optional repository in the form owner/repo. Empty when not set.</summary>
    public string GitHub { get; set; } = "";

    /// <summary>The folder in which this card's prompts are run. Empty when not set.</summary>
    public string Folder { get; set; } = "";

    /// <summary>For display only, such as "2/5 steps  |  Queued". The steps themselves stay in the store.</summary>
    public string StepsText { get; init; } = "";

    /// <summary>For display only: the Git info of the project folder or GitHub repository. Null while it is not known.</summary>
    [JsonIgnore]
    public Core.RepoInfo? Git { get; set; }
    public DateTime DueDate { get; set; } = DateTime.Today;

    /// <summary>
    /// "Same day / daily" card: its due date is the day it was created. It shows "Due today" on that day
    /// and the normal date afterwards.
    /// </summary>
    public bool IsSameDay { get; set; }

    /// <summary>Set on a card that was added by the daily schedule: the id of the daily task it was copied from.</summary>
    public Guid? DailySourceId { get; set; }
    public Priority Priority { get; set; } = Priority.Medium;
    public CardStatus Status { get; set; } = CardStatus.Todo;

    /// <summary>Set automatically when a card is moved into the DONE column.</summary>
    public DateTime? CompletedDate { get; set; }

    /// <summary>
    /// The card the daily schedule puts into TODO: the same fields as this daily task, due today,
    /// marked as a same day card and linked back to this task.
    /// </summary>
    internal TaskItem CreateDailyCopy(DateTime today) => new()
    {
        Title = Title,
        Description = Description,
        Category = Category,
        Resources = Resources.Select(r => r.Clone()).ToList(),
        GitHub = GitHub,
        Folder = Folder,
        DueDate = today.Date,
        IsSameDay = true,
        Priority = Priority,
        Status = CardStatus.Todo,
        DailySourceId = Id
    };
}
