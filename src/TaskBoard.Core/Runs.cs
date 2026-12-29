namespace TaskBoard.Core;

public enum RunState { None, Waiting, Running, Finished, Failed, Stopped, Interrupted, NotStarted }
public enum RunAction { Start, Answer, Stop }

/// <summary>One part of the conversation of a run.</summary>
public sealed record RunMessage(bool FromClaude, string Text, DateTimeOffset At);

/// <summary>The latest autorun of a step, with its conversation. Only the PC writes these; phones receive them.</summary>
public sealed record RunRecord
{
    public Guid StepId { get; init; }
    public Guid CardId { get; init; }
    public RunState State { get; init; }

    /// <summary>When it got this state.</summary>
    public DateTimeOffset Since { get; init; }

    /// <summary>The phone that sent the latest prompt or answer. Empty for the PC.</summary>
    public string Device { get; init; } = "";

    /// <summary>Claude Code's id of the conversation, and the folder it is kept for. Empty before the first run.</summary>
    public string Session { get; init; } = "";
    public string Folder { get; init; } = "";
    public IReadOnlyList<RunMessage> Messages { get; init; } = [];

    /// <summary>What to know about the result: refused commands and changed files.</summary>
    public string Note { get; init; } = "";

    /// <summary>Why it did not finish. Empty when the person stopped it.</summary>
    public string Error { get; init; } = "";

    /// <summary>The last requests from phones that were dealt with, so that none is carried out twice.</summary>
    public IReadOnlyList<Guid> Handled { get; init; } = [];
    public string Stamp { get; init; } = "";
    public long? Seq { get; init; }

    public bool IsActive => State is RunState.Waiting or RunState.Running;
    public bool HasEnded => State is not RunState.None && !IsActive;

    /// <summary>Something the person should hear about. Not when they stopped it themselves.</summary>
    public bool IsNews => HasEnded && !(State == RunState.Stopped && Error.Length == 0);
}

/// <summary>What a phone wants the PC to do with a step. There is one for each step, and it goes when the PC has dealt with it.</summary>
public sealed record RunAsk
{
    public Guid Id { get; init; }
    public Guid StepId { get; init; }
    public Guid CardId { get; init; }
    public RunAction Action { get; init; }
    public string Text { get; init; } = "";
    public bool AllowEdits { get; init; }
    public DateTimeOffset At { get; init; }
    public string Device { get; init; } = "";
    public string Stamp { get; init; } = "";
    public long? Seq { get; init; }
}

/// <summary>The limits of autoruns and the words for them.</summary>
public static class RunRules
{
    /// <summary>All parts of a conversation together.</summary>
    public const int Conversation = 20_000;
    public const int Projects = 3, HandledKept = 10;
    public static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(60);

    /// <summary>A prompt that reaches the PC later than this waits for the person instead.</summary>
    public static readonly TimeSpan LateAfter = TimeSpan.FromHours(1);

    /// <summary>A phone keeps its live connection for a run at most this long after it last heard something about it.</summary>
    private static readonly TimeSpan LiveFor = TimeSpan.FromHours(3);

    /// <summary>Scope and Audit only read, unless the person allows more in an answer.</summary>
    public static bool MayEdit(StepKind kind) => kind is not (StepKind.Scope or StepKind.Audit);

    internal static RunRecord Clean(RunRecord run) => run with
    {
        State = Enum.IsDefined(run.State) ? run.State : RunState.None,
        Device = run.Device ?? "", Session = run.Session ?? "", Folder = run.Folder ?? "", Note = run.Note ?? "", Error = run.Error ?? "",
        Messages = Fit((run.Messages ?? []).Where(m => m is not null)), Handled = run.Handled ?? [], Stamp = run.Stamp ?? ""
    };

    /// <summary>An unknown action must never start something, so it is refused.</summary>
    internal static RunAsk Clean(RunAsk ask) => !Enum.IsDefined(ask.Action) || ask.Id == Guid.Empty
        ? throw new System.Text.Json.JsonException("Unknown value.")
        : ask with { Text = Limits.Cut(ask.Text, Limits.Prompt), Device = Limits.Cut(ask.Device, 8), Stamp = ask.Stamp ?? "" };

    /// <summary>Leaves out the oldest parts of a conversation that is too long.</summary>
    public static IReadOnlyList<RunMessage> Fit(IEnumerable<RunMessage> messages)
    {
        const string cut = "\n\n(The rest is on the PC, in Claude Code.)";
        var all = messages.Select(m => m with { Text = m.Text ?? "" }).ToList();
        if (all.Count > 0 && all[^1].Text.Length > Conversation)
            all[^1] = all[^1] with { Text = Limits.Cut(all[^1].Text, Conversation - cut.Length) + cut };
        int total = all.Sum(m => m.Text.Length);
        while (total > Conversation)
        {
            total -= all[0].Text.Length;
            all.RemoveAt(0);
        }
        return all;
    }

    /// <summary>True when the folders are the same or one is inside the other, so runs in them could change the same files.</summary>
    public static bool SameProject(string one, string two)
    {
        static string Whole(string path) => path.Replace('/', '\\').TrimEnd('\\') + "\\";
        string a = Whole(one), b = Whole(two);
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The step that this phone waits for, or null when it needs no live connection.</summary>
    public static string? WaitingFor(BoardDocument board, DateTimeOffset now)
    {
        string? Text(Guid card, Guid step) =>
            board.Cards.Find(c => c.Id == card && c.Deleted is null)?.Steps.Find(s => s.Id == step && s.Deleted is null)?.Text;
        foreach (var ask in board.Asks)
            if (now - ask.At < LateAfter && Text(ask.CardId, ask.StepId) is { } asked) return asked;
        foreach (var run in board.Runs)
            if (run.IsActive && run.Device == board.DeviceId && now - run.Since < LiveFor && Text(run.CardId, run.StepId) is { } running) return running;
        return null;
    }

    // ---- Words --------------------------------------------------------------

    /// <summary>One word for the step's line.</summary>
    public static string Label(RunRecord? run, RunAsk? ask) => ask is not null ? ask.Action == RunAction.Stop ? "Stopping" : "Sent"
        : run?.State switch
        {
            RunState.Waiting => "Waiting", RunState.Running => "Running", RunState.Finished => "Finished", RunState.Failed => "Failed",
            RunState.Stopped => "Stopped", RunState.Interrupted => "Interrupted", RunState.NotStarted => "Not started", _ => ""
        };

    /// <summary>The line above the conversation.</summary>
    public static string Line(RunRecord? run, RunAsk? ask)
    {
        if (ask is not null) return ask.Action == RunAction.Stop ? "Stopping it on the PC" : "Sent to the PC, waiting for it to answer";
        if (run is null || run.State == RunState.None) return "";
        string at = TimeText.DayAndTime(run.Since);
        return run.State switch
        {
            RunState.Waiting => "Waiting for another run to end", RunState.Running => $"Running since {at}",
            RunState.NotStarted => $"Couldn't start, {at}", _ => $"{Label(run, null)} {at}"
        };
    }

    public static string NoticeTitle(RunRecord run) => run.State switch
    {
        RunState.Finished => "Prompt finished", RunState.Failed => "Prompt failed", RunState.NotStarted => "Prompt couldn't start",
        _ => "Prompt stopped"
    };

    /// <summary>The step, and why it did not finish or the start of the reply.</summary>
    public static string NoticeText(RunRecord run, string step)
    {
        string text = run.State == RunState.Finished ? run.Messages.LastOrDefault(m => m.FromClaude)?.Text ?? "" : run.Error;
        if (run is { State: RunState.Finished, Note.Length: > 0 } && run.Note.StartsWith(Refused, StringComparison.Ordinal))
            text = $"Some commands were refused. {text}";
        text = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return $"{step}\n{(text.Length > 300 ? Limits.Cut(text, 300) + "..." : text)}".TrimEnd();
    }

    private const string Refused = "Refused: ";

    /// <param name="before">Files with uncommitted changes before the run. Null when the folder is not a Git checkout.</param>
    public static string NoteFor(IReadOnlyList<string> refused, IReadOnlyList<string>? before, IReadOnlyList<string>? after, bool edits)
    {
        static string List(IReadOnlyList<string> items, int most) =>
            string.Join(", ", items.Take(most)) + (items.Count > most ? $" and {items.Count - most} more" : "");
        var lines = new List<string>();
        if (refused.Count > 0) lines.Add(Refused + List(refused.Distinct().ToList(), 5));
        if (before is not null && after is not null && (edits || !before.SequenceEqual(after)))
        {
            if (before.Count > 0) lines.Add("There were already uncommitted changes before this run.");
            lines.Add(after.Count == 0 ? "No uncommitted changes now." : $"Uncommitted changes now: {List(after, 15)}");
        }
        return string.Join("\n", lines);
    }
}
