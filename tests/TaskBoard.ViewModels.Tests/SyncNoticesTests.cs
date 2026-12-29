using TaskBoard.Core;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class SyncNoticesTests
{
    private sealed class Notifier : INotifier
    {
        public readonly List<string> Shown = [];
        public bool? PairAgain;
        public int Cleared;
        public void ShowDaily(string title, string text) => Shown.Add($"daily|{title}|{text}");
        public void ShowNewCards(string title, string text) => Shown.Add($"new|{title}|{text}");
        public void ShowProblem(string title, string text, bool pairAgain) { Shown.Add($"problem|{title}"); PairAgain = pairAgain; }
        public void ShowRun(Guid step, string title, string text, string open) => Shown.Add($"run|{title}|{text}|{open}");
        public void ClearProblem() => Cleared++;
        public void ClearAll() => Cleared++;
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Notifier _shown = new();
    private readonly Clock _clock = new();

    private SyncNotices Notices(PhoneRig r, bool background = true)
    {
        r.Settings.BackgroundSync = background;
        return new SyncNotices(r.Board.Store, r.Sync, r.Settings, _shown, _clock);
    }

    private static void FromPc(PhoneRig r, Action<BoardStore> change)
    {
        var pc = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub);
        change(pc);
        r.Board.Store.MergeFrom(pc.Snapshot());
    }

    [Fact]
    public void Daily_copies_and_other_new_cards_are_told_apart()
    {
        using var r = new PhoneRig();
        using var notices = Notices(r);
        FromPc(r, pc =>
        {
            pc.AddDaily(new CardRecord { Title = "Water" });
            pc.AddDaily(new CardRecord { Title = "Bins" });
            pc.ReplaceDailyCopies(new DateOnly(2026, 12, 22));
            pc.AddCard(new CardRecord { Title = "Call Sam" });
        });
        Assert.Equal(2, _shown.Shown.Count);
        Assert.Equal("daily|2 daily tasks added to TODO|Bins, Water", _shown.Shown[0]);
        Assert.Equal("new|New card from your PC|Call Sam", _shown.Shown[1]);
    }

    [Fact]
    public void The_end_of_a_run_is_told_once_and_only_on_the_phone_that_sent_it()
    {
        using var r = new PhoneRig();
        using var notices = Notices(r, background: false); // its own thing, not background sync
        notices.SetVisible(true);
        var pc = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub);
        var card = pc.AddCard(new CardRecord { Title = "a", Status = CardStatus.Doing });
        var (mine, other) = (pc.AddStep(card, "mine", "p")!.Value, pc.AddStep(card, "other", "p")!.Value);
        void Save(Guid step, RunState state, string device, string error = "")
        {
            pc.SaveRun(new RunRecord
            {
                StepId = step, CardId = card, State = state, Device = device, Error = error, Since = DateTimeOffset.UtcNow,
                Messages = [new(false, "p", default), new(true, "All\n done", default)]
            });
            r.Board.Store.MergeFrom(pc.Snapshot());
        }
        string phone = r.Board.Store.Snapshot().DeviceId;
        Save(mine, RunState.Running, phone);
        Save(other, RunState.Finished, "");
        Assert.DoesNotContain(_shown.Shown, s => s.StartsWith("run"));
        Save(mine, RunState.Finished, phone);
        r.Board.Store.MergeFrom(pc.Snapshot());
        Assert.Equal($"run|Prompt finished|mine\nAll done|taskboard://widget/Doing/{card}/{mine}", Assert.Single(_shown.Shown, s => s.StartsWith("run")));
        pc.SaveRun(pc.FindRun(mine)!); // saved again, but nothing new
        r.Board.Store.MergeFrom(pc.Snapshot());
        Assert.Single(_shown.Shown, s => s.StartsWith("run"));
        Save(mine, RunState.Stopped, phone); // by hand
        Assert.Single(_shown.Shown, s => s.StartsWith("run"));
        Save(mine, RunState.Failed, phone, "limit reached");
        Assert.Contains(_shown.Shown, s => s.StartsWith("run|Prompt failed|mine\nlimit reached|"));
    }

    [Fact]
    public void Edits_deletions_and_the_phones_own_cards_say_nothing()
    {
        using var r = new PhoneRig();
        var pc = new BoardStore(BoardStore.CreateEmpty(), StoreRole.Hub);
        var id = pc.AddCard(new CardRecord { Title = "a" });
        r.Board.Store.MergeFrom(pc.Snapshot());
        using var notices = Notices(r);

        r.Board.Store.AddCard(new CardRecord { Title = "mine" });
        pc.MergeFrom(r.Board.Store.Snapshot());
        pc.SetStatus(id, CardStatus.Doing, new DateOnly(2026, 12, 22));
        r.Board.Store.MergeFrom(pc.Snapshot());
        pc.Delete(id);
        r.Board.Store.MergeFrom(pc.Snapshot());
        Assert.Empty(_shown.Shown);
    }

    [Fact]
    public void Nothing_is_shown_while_open_or_switched_off_and_not_later_either()
    {
        using var r = new PhoneRig();
        using var notices = Notices(r);
        notices.SetVisible(true);
        FromPc(r, pc => pc.AddCard(new CardRecord { Title = "seen" }));
        notices.SetVisible(false);
        r.Settings.BackgroundSync = false;
        FromPc(r, pc => pc.AddCard(new CardRecord { Title = "off" }));
        r.Settings.BackgroundSync = true;
        Assert.Empty(_shown.Shown);
        FromPc(r, pc => pc.AddCard(new CardRecord { Title = "now" }));
        Assert.Equal("new|New card from your PC|now", Assert.Single(_shown.Shown));
    }

    [Theory]
    [InlineData(401, "Pair this phone again", true)]
    [InlineData(413, "Sync has stopped", false)]
    [InlineData(426, "Sync has stopped", false)]
    public async Task A_problem_that_needs_the_person_is_told_once_at_once(int http, string title, bool pairAgain)
    {
        using var r = new PhoneRig();
        using var notices = Notices(r);
        r.Pc.SyncHttp = http;
        await r.Sync.SyncNowAsync();
        await r.Sync.SyncNowAsync();
        Assert.Equal($"problem|{title}", Assert.Single(_shown.Shown));
        Assert.Equal(pairAgain, _shown.PairAgain);

        r.Pc.SyncHttp = 200; // works again, then breaks again: told again
        await r.Sync.SyncNowAsync();
        Assert.Equal(1, _shown.Cleared);
        r.Pc.SyncHttp = http;
        await r.Sync.SyncNowAsync();
        Assert.Equal(2, _shown.Shown.Count);
    }

    [Fact]
    public async Task An_unreachable_pc_is_told_once_after_a_day_even_across_restarts()
    {
        using var r = new PhoneRig();
        r.Pc.Throw = new HttpRequestException();
        using (Notices(r)) await r.Sync.SyncNowAsync();
        Assert.Empty(_shown.Shown);
        Assert.NotNull(PhoneSettings.Load(Path.Combine(r.Board.Folder, "phone-settings.json")).FailingSince);

        using var later = Notices(r);
        _clock.Now += TimeSpan.FromHours(23);
        await r.Sync.SyncNowAsync();
        Assert.Empty(_shown.Shown);
        _clock.Now += TimeSpan.FromHours(2);
        await r.Sync.SyncNowAsync();
        await r.Sync.SyncNowAsync();
        Assert.Equal("problem|Not synced for a day", Assert.Single(_shown.Shown));
    }

    [Fact]
    public async Task A_good_sync_restarts_the_day()
    {
        using var r = new PhoneRig();
        using var notices = Notices(r);
        r.Pc.Throw = new HttpRequestException();
        await r.Sync.SyncNowAsync();
        r.Pc.Throw = null;
        await r.Sync.SyncNowAsync();
        r.Pc.Throw = new HttpRequestException();
        _clock.Now += TimeSpan.FromHours(30);
        await r.Sync.SyncNowAsync();
        Assert.Empty(_shown.Shown);
    }

    [Fact]
    public async Task A_problem_seen_in_the_open_app_is_still_told_once_it_is_hidden()
    {
        using var r = new PhoneRig();
        using var notices = Notices(r);
        notices.SetVisible(true);
        r.Pc.SyncHttp = 401;
        await r.Sync.SyncNowAsync();
        Assert.Empty(_shown.Shown);
        notices.SetVisible(false);
        await r.Sync.SyncNowAsync();
        Assert.Single(_shown.Shown);
    }

    [Fact]
    public async Task An_unpaired_phone_reports_no_problem()
    {
        using var r = new PhoneRig(paired: false);
        using var notices = Notices(r);
        await r.Sync.SyncNowAsync();
        Assert.Empty(_shown.Shown);
    }
}
