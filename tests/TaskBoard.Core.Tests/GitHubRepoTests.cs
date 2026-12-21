using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class GitHubRepoTests
{
    [Theory]
    [InlineData("GLUR-DEV/Producto-Board")]
    [InlineData("a/b")]
    [InlineData("owner/repo.name_1")]
    public void Accepts_owner_slash_repo(string value) => Assert.True(GitHubRepo.IsValid(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("owner")]
    [InlineData("-owner/repo")]
    [InlineData("owner/")]
    [InlineData("owner/..")]
    [InlineData("owner/.")]
    [InlineData("owner/re po")]
    [InlineData("owner/repo/extra")]
    public void Rejects_everything_else(string? value) => Assert.False(GitHubRepo.IsValid(value));

    [Fact]
    public void Url_is_github_dot_com_plus_repo() =>
        Assert.Equal("https://github.com/a/b", GitHubRepo.ToUrl("a/b"));
}
