namespace TaskBoard.Core;

/// <summary>Autoruns: what phones ask for, and what the PC made of it.</summary>
public sealed partial class BoardStore
{
    /// <summary>The PC runs prompts that this phone sends. Only the PC can change it.</summary>
    public bool AutorunPhone { get { lock (_gate) return _doc.AutorunPhone.Value; } }

    public void SetAutorunPhone(bool on) => Commit(() =>
    {
        if (_doc.AutorunPhone.Value == on && _doc.AutorunPhone.Stamp.Length > 0) return false;
        _doc.AutorunPhone = new() { Value = on, Stamp = _clock.Next(), Seq = ++_seq };
        return true;
    });

    public List<RunRecord> Runs() { lock (_gate) return _doc.Runs.ToList(); }
    public List<RunAsk> Asks() { lock (_gate) return _doc.Asks.ToList(); }
    public RunRecord? FindRun(Guid stepId) { lock (_gate) return _doc.Runs.Find(r => r.StepId == stepId); }
    public bool HasStep(Guid cardId, Guid stepId)
    {
        lock (_gate) return FindLive(cardId, false)?.Steps.Exists(s => s.Id == stepId && s.Deleted is null) == true;
    }

    /// <summary>Phone only: asks the PC for something. A newer request for the same step takes the place of one that is not sent yet.</summary>
    public bool Ask(Guid cardId, Guid stepId, RunAction action, string text = "", bool allowEdits = false)
    {
        bool asked = false;
        Commit(() =>
        {
            if (FindLive(cardId, false)?.Steps.Exists(s => s.Id == stepId && s.Deleted is null) != true) return false;
            _doc.Asks.RemoveAll(a => a.StepId == stepId);
            _doc.Asks.Add(RunRules.Clean(new RunAsk
            {
                Id = Guid.NewGuid(), StepId = stepId, CardId = cardId, Action = action, Text = PromptText(text), AllowEdits = allowEdits,
                At = _clock.Now, Device = _doc.DeviceId, Stamp = _clock.Next(), Seq = ++_seq
            }));
            return asked = true;
        });
        return asked;
    }

    /// <summary>PC only: records how a run stands. False when its step has gone.</summary>
    /// <param name="ask">The request that this deals with.</param>
    /// <param name="started">Also sets the time of the step's last run, and takes the step out of the queue.</param>
    public bool SaveRun(RunRecord run, RunAsk? ask = null, bool started = false)
    {
        bool saved = false;
        Commit(() =>
        {
            if (ask is not null) _doc.Asks.RemoveAll(a => a.Id == ask.Id);
            if (FindLive(run.CardId, false) is not { } card || card.Steps.Find(s => s.Id == run.StepId && s.Deleted is null) is not { } step)
                return ask is not null;
            var handled = _doc.Runs.Find(r => r.StepId == run.StepId)?.Handled ?? [];
            if (ask is not null) handled = handled.Append(ask.Id).TakeLast(RunRules.HandledKept).ToList();
            _doc.Runs.RemoveAll(r => r.StepId == run.StepId);
            _doc.Runs.Add(run with { Messages = RunRules.Fit(run.Messages), Handled = handled, Stamp = _clock.Next(), Seq = ++_seq });
            if (started)
            {
                step.LastRun = run.Since.ToUniversalTime();
                step.Stamps["run"] = _clock.Next();
                SetQueued(step, false);
                card.Seq = ++_seq;
            }
            return saved = true;
        });
        return saved;
    }

    /// <summary>Phone only: what the PC said about autoruns no longer counts, because the phone leaves it or gets another one.</summary>
    public void ForgetRuns() => Commit(() =>
    {
        bool any = _doc.Asks.Count > 0 || _doc.AutorunPhone.Value || _doc.Runs.Exists(r => r.IsActive);
        _doc.Asks.Clear();
        _doc.AutorunPhone = new();
        _doc.Runs.RemoveAll(r => r.IsActive);
        return any;
    });

    /// <summary>Runs and requests go with their step. On a phone a request also goes once the PC has dealt with it.</summary>
    private void PruneRuns()
    {
        if (_doc.Runs.Count == 0 && _doc.Asks.Count == 0) return;
        var steps = _doc.Cards.Where(c => c.Deleted is null).SelectMany(c => c.Steps).Where(s => s.Deleted is null).Select(s => s.Id).ToHashSet();
        _doc.Runs.RemoveAll(r => !steps.Contains(r.StepId));
        _doc.Asks.RemoveAll(a => !steps.Contains(a.StepId) || _doc.Runs.Exists(r => r.StepId == a.StepId && r.Handled.Contains(a.Id)));
    }
}
