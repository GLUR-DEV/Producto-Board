using TaskBoard.Models;

namespace TaskBoard;

/// <summary>Translates between the store's records and the TaskItem the existing screens draw and edit.</summary>
internal static class CardMapper
{
    /// <summary>A column's cards, already in the shared sort order.</summary>
    public static List<TaskItem> Column(Core.BoardDocument board, CardStatus status) =>
        Core.SortRules.Column(board.Cards, Enum.Parse<Core.CardStatus>(status.ToString()))
            .Select(c => ToItem(c)).ToList();

    public static List<TaskItem> Daily(Core.BoardDocument board) =>
        Core.SortRules.Daily(board.DailyTasks).Select(t => ToItem(t, daily: true)).ToList();

    /// <summary>Always a new object, so editing it never changes the board.</summary>
    public static TaskItem ToItem(Core.CardRecord c, bool daily = false) => new()
    {
        Id = c.Id,
        Title = c.Title,
        Description = c.Description,
        Category = c.Category,
        Resources = c.Resources.Select(r => new ResourceLink { Label = r.Label, Url = r.Url }).ToList(),
        GitHub = c.GitHub,
        Folder = c.Folder,
        StepsText = Core.Steps.Summary(c, daily),
        DueDate = c.DueDate.ToDateTime(TimeOnly.MinValue),
        IsSameDay = c.IsSameDay,
        Priority = Enum.Parse<Priority>(c.Priority.ToString()),
        Status = Enum.Parse<CardStatus>(c.Status.ToString()),
        CompletedDate = c.CompletedDate?.ToDateTime(TimeOnly.MinValue),
        DailySourceId = c.DailySourceId
    };

    /// <summary>For an edit, convert both the before and after items, so only real changes are stamped.</summary>
    public static Core.CardRecord ToRecord(TaskItem t) => new()
    {
        Id = t.Id,
        Title = t.Title,
        Description = t.Description,
        Category = t.Category,
        Resources = t.Resources.Select(r => new Core.Resource(r.Label, r.Url,
            ResourceOpener.IsPath(r.Url) ? Core.ResourceKind.Path : Core.ResourceKind.Web)).ToList(),
        GitHub = t.GitHub,
        Folder = t.Folder,
        DueDate = DateOnly.FromDateTime(t.DueDate),
        IsSameDay = t.IsSameDay,
        Priority = Enum.Parse<Core.Priority>(t.Priority.ToString()),
        Status = Enum.Parse<Core.CardStatus>(t.Status.ToString()),
        CompletedDate = t.CompletedDate is { } done ? DateOnly.FromDateTime(done) : null,
        DailySourceId = t.DailySourceId
    };
}
