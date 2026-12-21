namespace TaskBoard.Core;

public enum Priority { High, Medium, Low }
public enum CardStatus { Todo, Doing, Done }
public enum ResourceKind { Web, Path }

public sealed record Resource(string Label, string Url, ResourceKind Kind);

/// <summary>A card or a daily task. A non-null Deleted stamp makes it a tombstone.</summary>
public sealed class CardRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public List<Resource> Resources { get; set; } = new();
    public string GitHub { get; set; } = "";
    public DateOnly DueDate { get; set; }
    public bool IsSameDay { get; set; }
    public Priority Priority { get; set; } = Priority.Medium;
    public CardStatus Status { get; set; }
    public DateOnly? CompletedDate { get; set; }
    public Guid? DailySourceId { get; set; }
    public Dictionary<string, string> Stamps { get; set; } = new();
    public string? Deleted { get; set; }
    public long? Seq { get; set; }

    public static readonly string[] Groups =
        { "title", "description", "category", "resources", "gitHub", "due", "priority", "status" };
}

/// <summary>The newest stamp wins, so a removed category can be added again.</summary>
public sealed class CategoryRecord
{
    public string Name { get; set; } = "";
    public string Stamp { get; set; } = "";
    public bool Removed { get; set; }
    public long? Seq { get; set; }
}

public sealed class Stamped<T>
{
    public T? Value { get; set; }
    public string Stamp { get; set; } = "";
    public long? Seq { get; set; }
}

public sealed class BoardDocument
{
    public int Version { get; set; } = 4;
    public string DeviceId { get; set; } = "";
    public List<CardRecord> Cards { get; set; } = new();
    public List<CardRecord> DailyTasks { get; set; } = new();
    public List<CategoryRecord> Categories { get; set; } = new();
    public Stamped<List<DayOfWeek>> DailyDays { get; set; } = new();
    public Stamped<string> DailyTime { get; set; } = new();
}
