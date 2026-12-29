using System.Globalization;

namespace TaskBoard.Core;

/// <summary>One step of a card. It merges on its own, so ticks on two devices are both kept. Deleted makes it a tombstone.</summary>
public sealed class StepRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = "";
    public bool Done { get; set; }

    /// <summary>Optional text to copy into another tool. Line breaks are \n.</summary>
    public string Prompt { get; set; } = "";

    /// <summary>The version it is for, such as 1.4.1, or empty. Asked for on cards with a GitHub repository, like the kind.</summary>
    public string Version { get; set; } = "";
    public StepKind Kind { get; set; }

    /// <summary>Position in the card, smallest first. Fractions let a step move without touching the others.</summary>
    public double Order { get; set; }

    /// <summary>When the prompt was last opened in Claude Code on the PC. Whether it was then sent is not known.</summary>
    public DateTimeOffset? LastRun { get; set; }

    /// <summary>A phone asked the PC to run the prompt, and the PC has not run or dismissed it yet.</summary>
    public bool Queued { get; set; }
    public Dictionary<string, string> Stamps { get; set; } = new();
    public string? Deleted { get; set; }

    public static readonly string[] Groups = { "text", "done", "prompt", "order", "run", "queue", "version", "kind" };

    public StepRecord Clone() => new()
    {
        Id = Id, Text = Text, Done = Done, Prompt = Prompt, Order = Order, LastRun = LastRun, Queued = Queued,
        Version = Version, Kind = Kind, Stamps = new(Stamps), Deleted = Deleted
    };
}

/// <summary>Reading a card's steps.</summary>
public static class Steps
{
    /// <summary>The steps that are not deleted, in the order both apps show them.</summary>
    public static List<StepRecord> Live(CardRecord card) =>
        card.Steps.Where(s => s.Deleted is null).OrderBy(s => s.Order).ThenBy(s => s.Id).ToList();

    /// <summary>"2/5 steps", or "5 steps" for a daily task, whose steps are never ticked. Empty without steps.</summary>
    public static string Progress(CardRecord card, bool daily = false)
    {
        int count = Live(card).Count;
        return count == 0 ? "" : $"{(daily ? $"{count}" : Count(card))} {(count == 1 ? "step" : "steps")}";
    }

    /// <summary>"2/5", or empty without steps.</summary>
    public static string Count(CardRecord card)
    {
        var steps = Live(card);
        return steps.Count == 0 ? "" : $"{steps.Count(s => s.Done)}/{steps.Count}";
    }

    public static bool AnyQueued(CardRecord card) => card.Steps.Exists(s => s.Deleted is null && s.Queued);

    /// <summary>The line on a card in a list: its progress, and whether a prompt waits for the PC.</summary>
    public static string Summary(CardRecord card, bool daily = false) =>
        Progress(card, daily) + (AnyQueued(card) ? "  |  Queued" : "");

    internal static string OrderText(double order) => order.ToString("R", CultureInfo.InvariantCulture);
}
