namespace TaskBoard.Core;

public enum Priority { High, Medium, Low }
public enum CardStatus { Todo, Doing, Done }
public enum ResourceKind { Web, Path }

public sealed record Resource(string Label, string Url, ResourceKind Kind);

/// <summary>Where a card was put by hand: smallest first. It counts only while the rest still fits the card.</summary>
public sealed record CardPlace(CardStatus Column, Priority Priority, DateOnly Due, double Order);

/// <summary>A card or a daily task. A non-null Deleted stamp makes it a tombstone.</summary>
public sealed class CardRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public List<Resource> Resources { get; set; } = new();
    public string GitHub { get; set; } = "";
    /// <summary>The folder on the PC in which this card's prompts are run. Empty until it is known.</summary>
    public string Folder { get; set; } = "";
    public List<StepRecord> Steps { get; set; } = new();
    public DateOnly DueDate { get; set; }
    public bool IsSameDay { get; set; }
    public Priority Priority { get; set; } = Priority.Medium;
    public CardStatus Status { get; set; }
    public DateOnly? CompletedDate { get; set; }
    public Guid? DailySourceId { get; set; }

    /// <summary>On the card of a daily task, its position in the daily list. Null when that list was never put in order by hand.</summary>
    public int? DailyRank { get; set; }

    /// <summary>Null when the card was not placed by hand. Read it through <see cref="SortRules.IsPlaced"/>.</summary>
    public CardPlace? Place { get; set; }
    public Dictionary<string, string> Stamps { get; set; } = new();
    public string? Deleted { get; set; }
    public long? Seq { get; set; }

    public static readonly string[] Groups =
        { "title", "description", "category", "resources", "gitHub", "due", "priority", "status", "folder", "place" };

    /// <summary>Every stamp the card holds, for keeping the clock ahead of them.</summary>
    internal IEnumerable<string?> AllStamps() =>
        Stamps.Values.Append(Deleted).Concat(Steps.SelectMany(s => s.Stamps.Values.Append(s.Deleted)));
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
    /// <summary>5 added steps, 6 added folders, phrases and running prompts, 7 added medication, 8 added places and the version and kind of steps, 9 added the Audit kind, 10 added autoruns. An older app refuses the file, because it would drop them.</summary>
    public const int CurrentVersion = 10;

    public int Version { get; set; } = CurrentVersion;
    public string DeviceId { get; set; } = "";
    public List<CardRecord> Cards { get; set; } = new();
    public List<CardRecord> DailyTasks { get; set; } = new();
    public List<CategoryRecord> Categories { get; set; } = new();
    public List<PhraseRecord> Phrases { get; set; } = new();
    public List<MedRecord> Medications { get; set; } = new();
    public List<DoseRecord> Doses { get; set; } = new();
    /// <summary>The latest autorun of each step.</summary>
    public List<RunRecord> Runs { get; set; } = new();
    /// <summary>What a phone asked for and the PC has not dealt with yet.</summary>
    public List<RunAsk> Asks { get; set; } = new();
    /// <summary>Whether phones can start autoruns. Set on the PC.</summary>
    public Stamped<bool> AutorunPhone { get; set; } = new();
    public Stamped<List<DayOfWeek>> DailyDays { get; set; } = new();
    public Stamped<string> DailyTime { get; set; } = new();

    /// <summary>PC only. Null until the schedule was first looked at.</summary>
    public DailyRun? DailyRun { get; set; }
}
