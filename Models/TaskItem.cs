using System.Text.Json;
using System.Text.Json.Serialization;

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
    public DateTime DueDate { get; set; } = DateTime.Today;
    public Priority Priority { get; set; } = Priority.Medium;
    public CardStatus Status { get; set; } = CardStatus.Todo;

    /// <summary>Set automatically when a card is moved into the DONE column.</summary>
    public DateTime? CompletedDate { get; set; }
}

/// <summary>Reads and writes the board as a JSON file.</summary>
internal static class BoardFile
{
    internal sealed class Document
    {
        public int Version { get; set; } = 1;
        public List<TaskItem> Cards { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Save(string path, IEnumerable<TaskItem> cards)
    {
        var document = new Document { Cards = cards.ToList() };
        File.WriteAllText(path, JsonSerializer.Serialize(document, Options));
    }

    public static List<TaskItem> Load(string path)
    {
        var document = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), Options)
                       ?? throw new InvalidDataException("The file is empty.");

        var cards = document.Cards ?? new List<TaskItem>();
        foreach (var card in cards)
        {
            card.Title ??= "";
            card.Description ??= "";
        }
        return cards;
    }
}

/// <summary>The example cards shown on first launch (taken from the mockup).</summary>
internal static class SampleData
{
    public static List<TaskItem> Create() => new()
    {
        new TaskItem
        {
            Title = "Design login screen",
            Description = "Sketch the layout and choose controls for the sign-in form.",
            DueDate = new DateTime(2026, 12, 28),
            Priority = Priority.High,
            Status = CardStatus.Todo
        },
        new TaskItem
        {
            Title = "Write unit tests",
            Description = "Cover the data access layer.",
            DueDate = new DateTime(2027, 1, 2),
            Priority = Priority.Medium,
            Status = CardStatus.Todo
        },
        new TaskItem
        {
            Title = "Settings dialog",
            Description = "Build the options form and wire up saving.",
            DueDate = new DateTime(2026, 12, 22),
            Priority = Priority.High,
            Status = CardStatus.Doing
        },
        new TaskItem
        {
            Title = "Fix grid flicker",
            Description = "Enable double buffering on the list view.",
            DueDate = new DateTime(2026, 12, 30),
            Priority = Priority.Low,
            Status = CardStatus.Doing
        },
        new TaskItem
        {
            Title = "Set up solution",
            Description = "Create projects and add NuGet packages.",
            DueDate = new DateTime(2026, 12, 15),
            Priority = Priority.Low,
            Status = CardStatus.Done,
            CompletedDate = new DateTime(2026, 12, 15)
        },
        new TaskItem
        {
            Title = "Database schema",
            Description = "Tables for tasks and users.",
            DueDate = new DateTime(2026, 12, 17),
            Priority = Priority.Medium,
            Status = CardStatus.Done,
            CompletedDate = new DateTime(2026, 12, 17)
        }
    };
}
