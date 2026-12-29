using System.Collections.Concurrent;
using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class AutorunTests
{
    /// <summary>A clock whose timers only fire when told to.</summary>
    private sealed class Clock : TimeProvider
    {
        private readonly ConcurrentBag<(TimerCallback Call, object? State)> _timers = [];
        public DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan due, TimeSpan period)
        {
            _timers.Add((callback, state));
            return new Timer();
        }
        public void Fire() { foreach (var (call, state) in _timers) call(state); }
        private sealed class Timer : ITimer
        {
            public bool Change(TimeSpan due, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => default;
        }
    }

    private sealed class Claude : IClaude
    {
        public readonly ConcurrentDictionary<string, TaskCompletionSource<ClaudeReply>> Runs = [];
        public readonly List<ClaudeJob> Jobs = [];
        public IReadOnlyList<string>? Changed;
        public string? Trouble;
        public string? FindFolder(string folder) => folder.StartsWith(@"C:\") ? folder : null;
        public string? Problem(string folder) => Trouble;
        public Task<IReadOnlyList<string>?> ChangedFilesAsync(string folder) => Task.FromResult(Changed);
        public async Task<ClaudeReply> RunAsync(ClaudeJob job, CancellationToken stop)
        {
            var end = new TaskCompletionSource<ClaudeReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (Jobs) Jobs.Add(job);
            Runs[job.Prompt] = end;
            return await end.Task.WaitAsync(stop);
        }
        public int Count { get { lock (Jobs) return Jobs.Count; } }
    }

    private readonly Clock _clock = new();
    private readonly Claude _claude = new();
    private readonly BoardStore _store;
    private readonly BoardStore _phone;
    private readonly Autorun _runs;
    private readonly ConcurrentQueue<(RunRecord Run, string Step)> _ended = [];
    private AutorunSettings _settings = new(true, true, "opus");

    public AutorunTests()
    {
        _store = new(BoardStore.CreateEmpty(), StoreRole.Hub, _clock);
        _phone = new(BoardStore.CreateEmpty(), StoreRole.Client, _clock);
        _runs = new(_store, _claude, () => _settings, _clock);
        _runs.Ended += (run, step) => _ended.Enqueue((run, step));
        _runs.Open();
    }

    private (Guid Card, Guid Step) Step(string prompt, string folder = @"C:\a", StepKind kind = StepKind.Code)
    {
        var card = _store.AddCard(new CardRecord { Title = "card", Folder = folder });
        return (card, _store.AddStep(card, "step " + prompt, prompt, false, "", kind)!.Value);
    }

    private string? Start((Guid Card, Guid Step) s) => _runs.Start(s.Card, s.Step);
    private RunRecord Run((Guid Card, Guid Step) s) => _store.FindRun(s.Step)!;
    private RunState? State((Guid Card, Guid Step) s) => _store.FindRun(s.Step)?.State;

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private async Task End(string prompt, string reply = "done", bool ok = true, params string[] refused)
    {
        await Until(() => _claude.Runs.ContainsKey(prompt));
        _claude.Runs[prompt].SetResult(new(ok, reply, "", refused));
    }

    private static BoardDocument Read(string json) => BoardSerializer.Deserialize(json, new HybridClock("aaaaaaaa"), _ => ResourceKind.Web, []);

    private void Sync()
    {
        _store.MergeFrom(_phone.Snapshot());
        _phone.MergeFrom(_store.Snapshot());
    }

    [Fact]
    public async Task A_run_keeps_its_reply_and_what_changed_but_ticks_nothing()
    {
        _claude.Changed = ["old.cs"];
        var s = Step("p");
        Assert.Null(Start(s));
        Assert.Equal("This step is already running.", Start(s));
        await Until(() => _claude.Count == 1);
        Assert.Equal(RunState.Running, State(s));
        _claude.Changed = ["old.cs", "new.cs"];
        await End("p", "all done", true, "Bash (git push)");
        await Until(() => State(s) == RunState.Finished);
        Assert.Equal(["p", "all done"], Run(s).Messages.Select(m => m.Text));
        Assert.Equal("Refused: Bash (git push)\nThere were already uncommitted changes before this run.\nUncommitted changes now: old.cs, new.cs", Run(s).Note);
        var step = _store.Snapshot().Cards[0].Steps[0];
        Assert.False(step.Done);
        Assert.NotNull(step.LastRun);
        await Until(() => _ended.Count == 1);
        Assert.Equal("step p", _ended.Single().Step);
        Assert.StartsWith("step p\nSome commands were refused. all done", RunRules.NoticeText(Run(s), "step p"));
        Assert.Equal(new ClaudeJob(@"C:\a", "p", Run(s).Session, false, true, "opus"), _claude.Jobs[0]);
    }

    [Theory]
    [InlineData(StepKind.None, true)]
    [InlineData(StepKind.Code, true)]
    [InlineData(StepKind.Scope, false)]
    [InlineData(StepKind.Audit, false)]
    public async Task Only_code_and_plain_steps_may_edit_unless_an_answer_allows_it(StepKind kind, bool edits)
    {
        var s = Step("p", kind: kind);
        Start(s);
        await End("p", "which one?");
        await Until(() => State(s) == RunState.Finished);
        Assert.Null(_runs.Answer(s.Card, s.Step, "first", false));
        await End("first");
        await Until(() => State(s) == RunState.Finished);
        Assert.Null(_runs.Answer(s.Card, s.Step, "go", true));
        await End("go");
        await Until(() => State(s) == RunState.Finished);
        Assert.Equal([edits, edits, true], _claude.Jobs.Select(j => j.Edits));
        Assert.Equal([false, true, true], _claude.Jobs.Select(j => j.Resume));
        Assert.Single(_claude.Jobs.Select(j => j.Session).Distinct());
        Assert.Equal(["p", "which one?", "first", "done", "go", "done"], Run(s).Messages.Select(m => m.Text));
        string old = Run(s).Session;
        Start(s); // a new run is a new conversation
        Assert.NotEqual(old, Run(s).Session);
        Assert.Single(Run(s).Messages);
    }

    [Fact]
    public async Task One_at_a_time_in_a_project_and_three_projects_at_once()
    {
        var a = Step("a");
        var nested = Step("nested", @"C:\A\sub");
        var b = Step("b", @"C:\ab"); // only looks alike
        var c = Step("c", @"C:\c");
        var d = Step("d", @"C:\d");
        foreach (var s in new[] { a, nested, b, c, d }) Assert.Null(Start(s));
        await Until(() => _claude.Count == 3);
        Assert.Equal([RunState.Running, RunState.Waiting, RunState.Running, RunState.Running, RunState.Waiting], new[] { a, nested, b, c, d }.Select(s => State(s)!.Value));
        await End("b");
        await Until(() => State(d) == RunState.Running);
        Assert.Equal(RunState.Waiting, State(nested));
        await End("a");
        await Until(() => State(nested) == RunState.Running);
    }

    [Fact]
    public async Task Stopping_by_hand_is_no_news_but_the_time_limit_is()
    {
        var (s, waits) = (Step("p"), Step("w"));
        Start(s);
        Start(waits);
        await Until(() => _claude.Count == 1);
        _runs.Stop(waits.Card, waits.Step);
        Assert.Equal(RunState.Stopped, State(waits));
        _runs.Stop(s.Card, s.Step);
        await Until(() => State(s) == RunState.Stopped && _runs.Active == 0);
        Assert.Empty(_ended);

        Start(s);
        await Until(() => _claude.Count == 2);
        _clock.Fire();
        await Until(() => _ended.Count == 1);
        Assert.Contains("60 minutes", Run(s).Error);
    }

    [Fact]
    public async Task What_cannot_run_says_why()
    {
        Assert.Contains("not found", Start(Step("p", @"D:\gone")));
        Assert.Contains("no project folder", Start(Step("p", "")));
        _claude.Trouble = "no Claude";
        var s = Step("q");
        Start(s);
        await Until(() => State(s) == RunState.NotStarted);
        Assert.Equal("no Claude", Run(s).Error);
        _claude.Trouble = null;
        Start(s);
        await End("q", "usage limit", ok: false);
        await Until(() => State(s) == RunState.Failed);
        Assert.Equal("usage limit", Run(s).Error);
        _settings = _settings with { Here = false };
        Assert.Contains("turned off", Start(s));
    }

    [Fact]
    public async Task Turning_it_off_keeps_waiting_runs_from_starting()
    {
        var (a, b) = (Step("a"), Step("b"));
        Start(a);
        Start(b);
        _settings = _settings with { Here = false };
        await End("a");
        await Until(() => State(b) == RunState.NotStarted);
        Assert.Equal(RunState.Finished, State(a));
        Assert.Equal(1, _claude.Count);
    }

    [Fact]
    public async Task A_phone_starts_answers_and_stops()
    {
        var s = Step("p", kind: StepKind.Scope);
        Sync();
        var phone = new PhoneAutorun(_phone);
        Assert.True(phone.IsOn);
        Assert.Null(phone.Start(s.Card, s.Step));
        Assert.Equal("step p", RunRules.WaitingFor(_phone.Snapshot(), _clock.Now));
        string id = _phone.Asks().Single().Id.ToString();
        var sent = _phone.Snapshot();
        Sync();
        Assert.Empty(_store.Asks());
        Assert.Empty(_phone.Asks());
        Assert.Equal(RunState.Running, _phone.FindRun(s.Step)!.State);
        Assert.Equal("step p", RunRules.WaitingFor(_phone.Snapshot(), _clock.Now));
        await End("p");
        await Until(() => State(s) == RunState.Finished);
        _store.MergeFrom(sent); // the same request again
        Assert.Equal(RunState.Finished, State(s));
        Sync();
        Assert.Null(RunRules.WaitingFor(_phone.Snapshot(), _clock.Now));
        Assert.Null(phone.Answer(s.Card, s.Step, "do it", true));
        Sync();
        await Until(() => _claude.Count == 2);
        Assert.True(_claude.Jobs[1] is { Edits: true, Resume: true, Prompt: "do it" });
        phone.Stop(s.Card, s.Step);
        Sync();
        await Until(() => State(s) == RunState.Stopped);
        Sync();
        Assert.Equal(RunState.Stopped, _phone.FindRun(s.Step)!.State);
        Assert.Contains(Guid.Parse(id), Run(s).Handled);
    }

    [Fact]
    public void A_phone_is_refused_when_its_switch_is_off_and_told_so()
    {
        var s = Step("p");
        Sync();
        new PhoneAutorun(_phone).Start(s.Card, s.Step);
        _settings = _settings with { Phone = false };
        _runs.SettingsChanged();
        Sync();
        Assert.Equal(RunState.NotStarted, _phone.FindRun(s.Step)!.State);
        Assert.False(_phone.AutorunPhone);
        Assert.Equal(0, _claude.Count);
    }

    [Fact]
    public void A_late_prompt_waits_for_the_person_and_a_late_answer_is_not_sent()
    {
        var s = Step("p");
        Sync();
        new PhoneAutorun(_phone).Start(s.Card, s.Step);
        _clock.Now += TimeSpan.FromMinutes(61);
        Sync();
        Assert.Equal(RunState.NotStarted, State(s));
        Assert.True(_store.Snapshot().Cards[0].Steps[0].Queued);
        new PhoneAutorun(_phone).Answer(s.Card, s.Step, "yes", false);
        _clock.Now += TimeSpan.FromMinutes(61);
        Sync();
        Assert.Contains("Send it again", Run(s).Error);
        Assert.Equal("yes", Run(s).Messages[^1].Text);
        Assert.Equal(0, _claude.Count);
    }

    [Fact]
    public void A_phone_cannot_write_runs_or_turn_autorun_on()
    {
        var s = Step("p");
        _settings = _settings with { Phone = false };
        _runs.SettingsChanged();
        var forged = _store.Snapshot();
        forged.Runs.Add(new RunRecord { StepId = s.Step, CardId = s.Card, State = RunState.Finished, Folder = @"C:\", Session = "x", Stamp = "zzz" });
        forged.AutorunPhone = new() { Value = true, Stamp = "ffffffffffff-0000-aaaaaaaa" };
        _store.MergeFrom(forged);
        Assert.Empty(_store.Runs());
        Assert.False(_store.AutorunPhone);
    }

    [Fact]
    public async Task Removing_the_step_stops_its_run()
    {
        var s = Step("p");
        Start(s);
        await Until(() => _claude.Count == 1);
        _store.Delete(s.Card);
        await Until(() => _runs.Active == 0);
        Assert.Empty(_store.Runs());
        Assert.Empty(_ended);
    }

    [Fact]
    public async Task Closing_stops_everything_and_a_crash_shows_as_interrupted()
    {
        var (a, b) = (Step("a"), Step("b"));
        Start(a);
        Start(b);
        await Until(() => _claude.Count == 1);
        var crashed = new BoardStore(Read(_store.ToJson()), StoreRole.Hub, _clock);
        await _runs.CloseAsync();
        Assert.Equal(RunState.Stopped, State(a));
        Assert.Equal(RunState.Stopped, State(b));
        Assert.Contains("closing", Start(a));

        new Autorun(crashed, _claude, () => _settings, _clock).Open();
        Assert.All(crashed.Runs(), r => Assert.Equal(RunState.Interrupted, r.State));
        Assert.Equal(1, _claude.Count);
    }

    [Fact]
    public void Runs_are_saved_but_not_exported()
    {
        var s = Step("p");
        _store.SaveRun(new RunRecord { StepId = s.Step, CardId = s.Card, State = RunState.Finished, Messages = [new(true, "secret", _clock.Now)] });
        Assert.Equal("secret", Read(_store.ToJson()).Runs.Single().Messages.Single().Text);
        string export = BoardSerializer.Serialize(_store.Snapshot(), forExport: true);
        Assert.DoesNotContain("secret", export);
        Assert.DoesNotContain("autorunPhone", export);
    }

    [Fact]
    public void A_long_conversation_loses_its_oldest_parts()
    {
        RunMessage Of(char c, int length) => new(false, new string(c, length), default);
        Assert.Equal("bc", string.Concat(RunRules.Fit([Of('a', 9000), Of('b', 9000), Of('c', 9000)]).Select(m => m.Text[0])));
        var one = Assert.Single(RunRules.Fit([Of('a', 10), Of('b', 30_000)]));
        Assert.Equal(RunRules.Conversation, one.Text.Length);
        Assert.EndsWith("in Claude Code.)", one.Text);
    }

    [Fact]
    public void Reads_what_claude_code_writes()
    {
        const string result = """{"type":"result","subtype":"success","is_error":false,"result":"Hi","session_id":"s","permission_denials":[{"tool_name":"Bash","tool_input":{"command":"git  push"}},{"tool_name":"Write","tool_input":{"file_path":"x"}}]}""";
        foreach (string output in new[] { result, $"[{{\"type\":\"system\"}},{result}]" })
        {
            var reply = ClaudeOutput.Read(output, "", 0);
            Assert.True(reply is { Ok: true, Text: "Hi", Session: "s" });
            Assert.Equal(["Bash (git push)", "Write"], reply.Refused);
        }
        Assert.False(ClaudeOutput.Read(result.Replace("false", "true"), "", 1).Ok);
        Assert.Equal("boom", ClaudeOutput.Read("", "boom", 1).Text);
        Assert.False(ClaudeOutput.Read("[]", "", 0).Ok);
        Assert.Contains("code 3", ClaudeOutput.Read("", "", 3).Text);
    }
}
