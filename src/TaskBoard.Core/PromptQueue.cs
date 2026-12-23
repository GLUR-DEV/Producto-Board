namespace TaskBoard.Core;

public sealed record QueuedPrompt(Guid CardId, Guid StepId, string CardTitle, string StepText, string Prompt, string Folder);

/// <summary>
/// The prompts a phone asked the PC to run. The queue itself is in the board; this only remembers which ones
/// were put off with Later, which lasts until the app restarts.
/// </summary>
public sealed class PromptQueue
{
    private readonly HashSet<Guid> _later = new();

    /// <summary>What to ask about now. A prompt that was cancelled and queued again is asked about again.</summary>
    public List<QueuedPrompt> Pending(BoardDocument board)
    {
        var all = All(board);
        _later.IntersectWith(all.Select(q => q.StepId));
        return all.FindAll(q => !_later.Contains(q.StepId));
    }

    public void Later(Guid stepId) => _later.Add(stepId);

    public static List<QueuedPrompt> All(BoardDocument board) =>
        (from card in board.Cards
         where card.Deleted is null
         from step in Steps.Live(card)
         where step.Queued && step.Prompt.Length > 0
         orderby step.Stamps.GetValueOrDefault("queue", ""), step.Id
         select new QueuedPrompt(card.Id, step.Id, card.Title, step.Text, step.Prompt, card.Folder)).ToList();
}
