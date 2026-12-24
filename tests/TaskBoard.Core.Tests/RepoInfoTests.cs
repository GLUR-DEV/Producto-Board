using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class RepoInfoTests
{
    private const string Clean = "# branch.oid 909c274de7dd98a1ea2f913ac13bdd5224a2993c\n# branch.head master\n# branch.ab +0 -0\n";

    [Fact]
    public void Status_gives_the_branch_and_counts_every_kind_of_change()
    {
        var info = RepoInfo.FromStatus(Clean + "1 .M N... 100644 100644 100644 a a a.cs\n2 R. N... 100644 100644 100644 a a R100 b.cs\tc.cs\n"
            + "u UU N... 100644 100644 100644 100644 a a a d.cs\n? new file.cs\n", "v1.3.2\n");
        Assert.Equal(new RepoInfo("master", "v1.3.2", 4), info);
        Assert.Equal("  |  v1.3.2  |  4 changed", info!.Rest);
        Assert.Equal(["Branch: master", "Latest tag: v1.3.2", "Uncommitted changes: 4 files"], info.Lines);
    }

    [Fact]
    public void A_clean_checkout_without_tags()
    {
        var info = RepoInfo.FromStatus(Clean.ReplaceLineEndings("\r\n"), "")!;
        Assert.Equal("  |  no changes", info.Rest);
        Assert.Equal(["Branch: master", "Latest tag: none", "Uncommitted changes: none"], info.Lines);
    }

    [Fact]
    public void Without_a_branch_the_commit_is_shown() =>
        Assert.Equal("detached at 909c274", RepoInfo.FromStatus(Clean.Replace("master", "(detached)"), "")!.Branch);

    [Fact]
    public void Remote_gives_the_default_branch_and_the_first_version_tag()
    {
        var info = RepoInfo.FromRemote("a\trefs/tags/weekly\na\trefs/tags/v2.0^{}\na\trefs/tags/v2.0\na\trefs/tags/v1.0\n"
            + "ref: refs/heads/feature/main\tHEAD\na\tHEAD\n")!;
        Assert.Equal(new RepoInfo("feature/main", "v2.0", null), info);
        Assert.True(info.FromGitHub);
        Assert.Equal("  |  v2.0", info.Rest);
        Assert.Equal(["Default branch on GitHub: feature/main", "Latest tag: v2.0"], info.Lines);
    }

    [Fact]
    public void Remote_uses_another_tag_when_none_is_a_version() =>
        Assert.Equal("weekly", RepoInfo.FromRemote("a\trefs/tags/weekly\nref: refs/heads/main\tHEAD\n")!.Tag);

    [Fact]
    public void Nothing_readable_gives_null()
    {
        Assert.Null(RepoInfo.FromStatus("", ""));
        Assert.Null(RepoInfo.FromRemote("")); // an empty repository
    }
}
