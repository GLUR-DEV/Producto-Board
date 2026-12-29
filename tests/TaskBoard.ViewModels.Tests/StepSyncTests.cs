using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

/// <summary>The step editor keeps the title, version and kind in step with the prompt.</summary>
public class StepSyncTests
{
    private readonly BoardStore _store = new(BoardStore.CreateEmpty(), StoreRole.Hub);

    private string Text(StepKind kind) => Phrases.Of(kind, _store.Snapshot())!.Text;

    private StepEditorViewModel Open(string prompt, string text = "Fix it", string version = "", StepKind kind = StepKind.None, bool gitHub = true) =>
        new(_store, new StepRecord { Text = text, Prompt = prompt, Version = version, Kind = kind }, gitHub, false, _ => true);

    private static string First(StepEditorViewModel e) => e.Prompt.ReplaceLineEndings("\n").Split('\n')[0];
    private static string On(StepEditorViewModel e) => string.Join(",", e.SetPhrases.Where(p => p.IsOn).Select(p => p.Name));

    [Fact]
    public void The_title_and_first_line_follow_each_other()
    {
        var e = Open("1.4 - Fix it\n\nbody", version: "1.4");
        e.Text = "Fix it now ";
        Assert.Equal("1.4 - Fix it now\n\nbody", e.Prompt);
        e.Prompt = "1.5.2 - Mend it\r\n\r\nbody"; // as the PC's box gives it
        Assert.Equal(("Mend it", "1.5.2"), (e.Text, e.Version));
        e.Version = "1.6";
        Assert.StartsWith("1.6 - Mend it", e.Prompt);
        e.Text = "";
        e.Text = "New";
        Assert.StartsWith("1.6 - New\n", e.Prompt);
    }

    [Fact]
    public void Typing_a_version_in_the_prompt_waits_until_it_is_complete()
    {
        var e = Open("Fix it\n\nbody");
        foreach (string typed in new[] { "1", "1.", "1.6", "1.6 ", "1.6 -", "1.6 - " })
        {
            e.Prompt = $"{typed}\n\nbody";
            Assert.Equal(("Fix it", ""), (e.Text, e.Version));
        }
        e.Prompt = "1.6 - F\n\nbody";
        Assert.Equal(("F", "1.6"), (e.Text, e.Version));
        e.Prompt = "1. - F\n\nbody";
        Assert.Equal(("F", "1.6"), (e.Text, e.Version));
    }

    [Fact]
    public void A_removed_or_long_line_keeps_the_title_until_they_match_again()
    {
        var body = $"\n\nbody\n{Text(StepKind.Code)}";
        foreach (string prompt in new[] { "", body, "body", "Other work\n\nother body", "Fix\n it" + body, "Intro\nFix it" + body, new string('x', 201) + body })
        {
            var e = Open("Fix it" + body);
            e.Prompt = prompt;
            Assert.Equal("Fix it", e.Text);
            e.Text = "Fix that";
            Assert.Equal(prompt, e.Prompt);
            e.Prompt = "Fix that" + body; // linked again
            e.Text = "Done";
            Assert.Equal("Done", First(e));
        }
    }

    [Fact]
    public void An_old_prompt_with_another_first_line_stays_apart()
    {
        var e = Open("Look into it\n\nbody");
        e.Text = "Renamed";
        e.Version = "1.4";
        Assert.Equal("Look into it\n\nbody", e.Prompt);
        e.Prompt = "Look closer\n\nbody";
        Assert.Equal("Renamed", e.Text);
    }

    [Fact]
    public void Typing_a_title_never_starts_a_prompt()
    {
        var e = Open("");
        e.Text = "Other";
        e.Version = "1.4";
        Assert.Equal("", e.Prompt);
    }

    [Fact]
    public void Without_a_repository_only_the_title_follows_and_there_are_no_set_phrases()
    {
        var e = Open("Fix it", gitHub: false);
        Assert.Empty(e.SetPhrases);
        e.Prompt = "1.4 - Fix it";
        Assert.Equal(("1.4 - Fix it", ""), (e.Text, e.Version));
        e.Prompt += "\n\n" + Text(StepKind.Code);
        Assert.Equal(StepKind.None, e.Kind);
    }

    [Fact]
    public void The_list_and_the_ticks_are_always_the_same()
    {
        var e = Open("Fix it");
        foreach (var tick in e.SetPhrases)
        {
            e.SetPhrase(tick, true);
            Assert.Equal((tick.Kind, tick.Name), (e.Kind, On(e)));
            Assert.Equal($"Fix it\n\n{Text(tick.Kind)}", e.Prompt);
        }
        e.SetPhrase(e.SetPhrases[2], false);
        Assert.Equal((StepKind.None, "", "Fix it"), (e.Kind, On(e), e.Prompt));
        e.Kind = StepKind.Audit;
        Assert.Equal("Audit", On(e));
    }

    [Fact]
    public void The_kind_follows_the_phrase_in_the_prompt()
    {
        var e = Open("Fix it");
        e.SetPhrase(e.Phrases[0], true);
        e.Kind = StepKind.Audit;
        Assert.Equal($"Fix it\n\n{Text(StepKind.Audit)}\n{e.Phrases[0].Text}", e.Prompt);
        string full = e.Prompt;
        e.Prompt = full.Replace("Audit this", "Check this");
        Assert.Equal((StepKind.None, ""), (e.Kind, On(e)));
        e.Prompt = full;
        Assert.Equal((StepKind.Audit, "Audit"), (e.Kind, On(e)));
    }

    [Fact]
    public void An_old_step_keeps_its_kind_until_its_prompt_is_edited()
    {
        var e = Open("Fix it\n\nbody", kind: StepKind.Code);
        Assert.False(e.HasChanges);
        e.Prompt = "Fix it\r\n\r\nbody"; // only other line breaks
        e.Text = "Fix that";
        Assert.Equal((StepKind.Code, "Code"), (e.Kind, On(e)));
        e.Prompt += "!";
        Assert.Equal((StepKind.None, ""), (e.Kind, On(e)));
    }

    [Fact]
    public void With_two_set_phrases_the_saved_kind_stays_and_a_choice_removes_both()
    {
        var e = Open($"Fix it\n\n{Text(StepKind.Scope)}\n{Text(StepKind.Code)}", kind: StepKind.Code);
        e.Prompt += "\nmore";
        Assert.Equal((StepKind.Code, "Code"), (e.Kind, On(e)));
        e.Kind = StepKind.None;
        Assert.Equal("Fix it\n\nmore", e.Prompt);
    }

    [Fact]
    public void A_kind_that_does_not_fit_is_not_chosen()
    {
        var e = Open("Fix it\n" + new string('x', Limits.Prompt - 20));
        e.Kind = StepKind.Audit;
        Assert.True(e.HasError);
        Assert.Equal((StepKind.None, ""), (e.Kind, On(e)));
    }
}
