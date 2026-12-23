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

    /// <summary>Position in the card, smallest first. Fractions let a step move without touching the others.</summary>
    public double Order { get; set; }
    public Dictionary<string, string> Stamps { get; set; } = new();
    public string? Deleted { get; set; }

    public static readonly string[] Groups = { "text", "done", "prompt", "order" };

    public StepRecord Clone() => new()
    {
        Id = Id, Text = Text, Done = Done, Prompt = Prompt, Order = Order, Stamps = new(Stamps), Deleted = Deleted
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
        var steps = Live(card);
        if (steps.Count == 0) return "";
        string count = daily ? $"{steps.Count}" : $"{steps.Count(s => s.Done)}/{steps.Count}";
        return $"{count} {(steps.Count == 1 ? "step" : "steps")}";
    }

    internal static string OrderText(double order) => order.ToString("R", CultureInfo.InvariantCulture);
}
