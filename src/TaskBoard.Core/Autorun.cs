namespace TaskBoard.Core;

/// <summary>Starting, answering and stopping autoruns from a card's view. The PC does it; a phone asks the PC.</summary>
public interface IAutorun
{
    bool IsOn { get; }
    /// <summary>Null when it was started or sent, otherwise why not.</summary>
    string? Start(Guid cardId, Guid stepId);
    string? Answer(Guid cardId, Guid stepId, string text, bool allowEdits);
    void Stop(Guid cardId, Guid stepId);
}

/// <summary>Hands everything to the PC, which checks it again.</summary>
public sealed class PhoneAutorun(BoardStore store) : IAutorun
{
    private const string Gone = "This step has gone.";

    public bool IsOn => store.AutorunPhone;

    public string? Start(Guid cardId, Guid stepId)
    {
        if (store.Snapshot().Cards.Find(c => c.Id == cardId && c.Deleted is null) is not { } card) return Gone;
        if (card.Folder.Trim().Length == 0)
            return "This card has no project folder, so the PC would not know where to run the prompt. Tap Edit on the card to add it.";
        return store.Ask(cardId, stepId, RunAction.Start) ? null : Gone;
    }

    public string? Answer(Guid cardId, Guid stepId, string text, bool allowEdits) =>
        text.Trim().Length == 0 ? "Please type an answer." : store.Ask(cardId, stepId, RunAction.Answer, text, allowEdits) ? null : Gone;

    public void Stop(Guid cardId, Guid stepId) => store.Ask(cardId, stepId, RunAction.Stop);
}

/// <param name="Session">The conversation to start, or to go on with.</param>
/// <param name="Edits">Claude may change files. Without it, the tools for that are left out.</param>
/// <param name="Model">Empty for Claude Code's own setting.</param>
public sealed record ClaudeJob(string Folder, string Prompt, string Session, bool Resume, bool Edits, string Model);

/// <summary>Claude Code and Git on this PC.</summary>
public interface IClaude
{
    /// <summary>The full path of a card's project folder, or null when it is not there.</summary>
    string? FindFolder(string folder);
    /// <summary>Why nothing can be run in this folder, or null.</summary>
    string? Problem(string folder);
    /// <summary>Runs until Claude is done. When it is stopped, everything it started has ended before this throws.</summary>
    Task<ClaudeReply> RunAsync(ClaudeJob job, CancellationToken stop);
    /// <summary>The files with uncommitted changes, or null when the folder is not a Git checkout.</summary>
    Task<IReadOnlyList<string>?> ChangedFilesAsync(string folder);
}

/// <param name="Here">Autorun may be started on the PC.</param>
/// <param name="Phone">Autorun may be started by a phone.</param>
public sealed record AutorunSettings(bool Here, bool Phone, string Model);

/// <summary>
/// PC only: runs prompts in the background. One at a time in a project, so that no two change the same files, and in the order
/// they came. Requests from phones are checked here again, because a phone may not know yet that something was turned off.
/// </summary>
public sealed class Autorun(BoardStore store, IClaude claude, Func<AutorunSettings> settings, TimeProvider? time = null) : IAutorun
{
    private sealed class Job
    {
        public required RunRecord Run;
        public required string Prompt;
        public required bool Resume, Edits;
        public readonly CancellationTokenSource Stop = new();
        public string Why = "";   // why it is being stopped; empty when the person did it
        public Task? Work;        // set once it runs
    }

    private const string Removed = "Its step was removed.";
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly List<Job> _jobs = [];
    private bool _handling, _closed = true;

    /// <summary>A run ended, with the step's text. Raised on any thread.</summary>
    public event Action<RunRecord, string>? Ended;
    /// <summary>The number of runs changed. Raised on any thread.</summary>
    public event Action? ActiveChanged;

    public int Active { get { lock (_gate) return _jobs.Count; } }
    public bool IsOn => settings().Here;

    /// <summary>Marks what was cut off when Task Board last closed, and starts to listen to phones.</summary>
    public void Open()
    {
        foreach (var run in store.Runs().Where(r => r.IsActive))
            store.SaveRun(run with { State = RunState.Interrupted, Since = Now, Error = "Task Board or the PC was closed while it was busy." });
        _closed = false;
        store.Changed += OnStoreChanged;
        SettingsChanged();
        HandleAsks();
    }

    /// <summary>Tells the phones whether they can use autorun.</summary>
    public void SettingsChanged()
    {
        store.SetAutorunPhone(settings().Phone);
        lock (_gate) Pump();
    }

    /// <summary>Stops everything. The task ends when nothing runs any more.</summary>
    public Task CloseAsync()
    {
        store.Changed -= OnStoreChanged;
        lock (_gate)
        {
            _closed = true;
            foreach (var job in _jobs.ToList()) End(job, "Task Board was closed on the PC.");
            return Task.WhenAll(_jobs.Select(j => j.Work).OfType<Task>());
        }
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    // ---- Asking for a run ---------------------------------------------------

    public string? Start(Guid cardId, Guid stepId) => Start(cardId, stepId, null);

    public string? Answer(Guid cardId, Guid stepId, string text, bool allowEdits) => Answer(cardId, stepId, text, allowEdits, null);

    public void Stop(Guid cardId, Guid stepId)
    {
        lock (_gate)
            if (_jobs.Find(j => j.Run.StepId == stepId) is { } job) End(job, "");
    }

    private string? Start(Guid cardId, Guid stepId, RunAsk? ask)
    {
        lock (_gate)
        {
            if (Refusal(ask, stepId) is { } refused) return refused;
            if (Find(cardId, stepId) is not ({ } card, { } step)) return Removed;
            if (step.Prompt.Length == 0) return "The step has no prompt.";
            if (claude.FindFolder(card.Folder) is not { } folder)
                return card.Folder.Trim().Length == 0 ? "The card has no project folder." : $"The project folder was not found on the PC: {card.Folder}";
            Add(new Job
            {
                Run = new RunRecord
                {
                    StepId = stepId, CardId = cardId, Device = ask?.Device ?? "", Session = Guid.NewGuid().ToString(), Folder = folder,
                    Messages = [new(false, step.Prompt, Now)]
                },
                Prompt = step.Prompt, Resume = false, Edits = RunRules.MayEdit(step.Kind)
            }, ask);
            return null;
        }
    }

    private string? Answer(Guid cardId, Guid stepId, string text, bool allowEdits, RunAsk? ask)
    {
        text = Limits.Cut(text.ReplaceLineEndings("\n").Trim(), Limits.Prompt);
        if (text.Length == 0) return "Please type an answer.";
        lock (_gate)
        {
            if (Refusal(ask, stepId) is { } refused) return refused;
            if (Find(cardId, stepId) is not ({ }, { } step)) return Removed;
            if (store.FindRun(stepId) is not { Session.Length: > 0 } run) return "There is no conversation to go on with. Run the prompt again.";
            // Claude Code keeps a conversation with the folder it was held in
            if (claude.FindFolder(run.Folder) is null) return $"The project folder was not found on the PC: {run.Folder}";
            Add(new Job
            {
                Run = run with { Device = ask?.Device ?? "", Messages = [.. run.Messages, new(false, text, Now)], Note = "", Error = "" },
                Prompt = text, Resume = true, Edits = allowEdits || RunRules.MayEdit(step.Kind)
            }, ask);
            return null;
        }
    }

    private string? Refusal(RunAsk? ask, Guid stepId) =>
        _closed ? "Task Board is closing."
        : !Allowed(ask is not null) ? Off(ask is not null)
        : _jobs.Exists(j => j.Run.StepId == stepId) ? "This step is already running."
        : null;

    private bool Allowed(bool phone) => phone ? settings().Phone : settings().Here;

    private static string Off(bool phone) => phone ? "Autorun for prompts from the phone is turned off on the PC." : "Autorun is turned off in Settings.";

    private (CardRecord?, StepRecord?) Find(Guid cardId, Guid stepId)
    {
        var card = store.Snapshot().Cards.Find(c => c.Id == cardId && c.Deleted is null);
        return (card, card?.Steps.Find(s => s.Id == stepId && s.Deleted is null));
    }

    // ---- Requests from phones -----------------------------------------------

    private void OnStoreChanged(bool remote, long version)
    {
        lock (_gate)
            foreach (var job in _jobs.Where(j => !store.HasStep(j.Run.CardId, j.Run.StepId)).ToList()) End(job, Removed);
        if (remote) HandleAsks();
    }

    private void HandleAsks()
    {
        lock (_gate)
        {
            if (_handling || _closed) return; // dealing with one also changes the board
            _handling = true;
            try
            {
                foreach (var ask in store.Asks().OrderBy(a => a.At)) Handle(ask);
            }
            finally { _handling = false; }
        }
    }

    private void Handle(RunAsk ask)
    {
        var run = store.FindRun(ask.StepId) ?? new RunRecord { StepId = ask.StepId, CardId = ask.CardId, State = RunState.Stopped, Since = Now };
        bool busy = _jobs.Exists(j => j.Run.StepId == ask.StepId);
        if (ask.Action == RunAction.Stop || busy)
        {
            store.SaveRun(run, ask); // also for one that never started, so the phone knows it was heard
            if (ask.Action == RunAction.Stop) Stop(ask.CardId, ask.StepId);
            return;
        }
        bool late = Now - ask.At > RunRules.LateAfter, start = ask.Action == RunAction.Start;
        string? problem = late && Allowed(phone: true)
            ? start ? "It reached the PC more than an hour late, so it waits there until you press Run."
                : "Your answer reached the PC more than an hour late, so Claude did not get it. Send it again."
            : start ? Start(ask.CardId, ask.StepId, ask) : Answer(ask.CardId, ask.StepId, ask.Text, ask.AllowEdits, ask);
        if (problem is null) return;
        var refused = run with { State = RunState.NotStarted, Since = Now, Device = ask.Device, Note = "", Error = problem };
        if (!start) refused = refused with { Messages = [.. run.Messages, new(false, ask.Text, Now)] }; // so the words are not lost
        if (store.SaveRun(refused, ask)) Tell(refused);
        if (late && start) store.SetStepQueued(ask.CardId, ask.StepId, true);
    }

    // ---- Running ------------------------------------------------------------

    private void Add(Job job, RunAsk? ask)
    {
        job.Run = job.Run with { State = RunState.Waiting, Since = Now };
        _jobs.Add(job);
        if (!store.SaveRun(job.Run, ask)) _jobs.Remove(job);
        Pump();
        ActiveChanged?.Invoke();
    }

    /// <summary>Starts what can start. A run waits for every earlier one in the same project.</summary>
    private void Pump()
    {
        if (_closed) return;
        foreach (var job in _jobs.Where(j => j.Work is null).ToList())
        {
            if (!Allowed(job.Run.Device.Length > 0))
            {
                Finish(job, RunState.NotStarted, Off(job.Run.Device.Length > 0));
                continue;
            }
            if (_jobs.Count(j => j.Work is not null) >= RunRules.Projects) return;
            if (_jobs.TakeWhile(j => j != job).Any(j => RunRules.SameProject(j.Run.Folder, job.Run.Folder))) continue;
            job.Run = job.Run with { State = RunState.Running, Since = Now };
            var ready = new TaskCompletionSource();
            job.Work = Task.Run(async () => { await ready.Task; await WorkAsync(job); });
            store.SaveRun(job.Run, started: true);
            ready.SetResult(); // only now, so that the end cannot be recorded before the start
        }
    }

    private async Task WorkAsync(Job job)
    {
        var (state, error) = (RunState.Finished, "");
        using var limit = new CancellationTokenSource(RunRules.TimeLimit, _time);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(job.Stop.Token, limit.Token);
        try
        {
            string folder = job.Run.Folder;
            if (claude.Problem(folder) is { } problem) (state, error) = (RunState.NotStarted, problem);
            else
            {
                var before = await claude.ChangedFilesAsync(folder);
                stop.Token.ThrowIfCancellationRequested();
                var reply = await claude.RunAsync(new(folder, job.Prompt, job.Run.Session, job.Resume, job.Edits, settings().Model), stop.Token);
                job.Run = job.Run with
                {
                    Session = reply.Session.Length > 0 ? reply.Session : job.Run.Session,
                    Note = RunRules.NoteFor(reply.Refused, before, await claude.ChangedFilesAsync(folder), job.Edits)
                };
                if (reply.Ok) job.Run = job.Run with { Messages = [.. job.Run.Messages, new(true, reply.Text, Now)] };
                else (state, error) = (RunState.Failed, reply.Text);
            }
        }
        catch (OperationCanceledException)
        {
            state = RunState.Stopped;
            error = job.Stop.IsCancellationRequested ? job.Why : $"It was stopped after {RunRules.TimeLimit.TotalMinutes:0} minutes. Changes made so far are still there.";
        }
        catch (Exception ex) { (state, error) = (RunState.Failed, ex.Message); }
        lock (_gate)
        {
            Finish(job, state, error);
            Pump();
        }
    }

    /// <summary>One that runs is only told to stop; it is finished when it has.</summary>
    private void End(Job job, string why)
    {
        if (job.Stop.IsCancellationRequested) return;
        job.Why = why;
        job.Stop.Cancel();
        if (job.Work is not null) return;
        Finish(job, RunState.Stopped, why);
        Pump();
    }

    private void Finish(Job job, RunState state, string error)
    {
        if (!_jobs.Remove(job)) return;
        job.Run = job.Run with { State = state, Since = Now, Error = Limits.Cut(error, 2000) };
        if (store.SaveRun(job.Run)) Tell(job.Run);
        ActiveChanged?.Invoke();
    }

    private void Tell(RunRecord run)
    {
        if (run.IsNews) Ended?.Invoke(run, Find(run.CardId, run.StepId).Item2?.Text ?? "");
    }
}
