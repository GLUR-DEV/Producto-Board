using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class ResourceAddressTests
{
    [Theory]
    [InlineData(@"C:\Docs\file.txt")]
    [InlineData("c:/docs")]
    [InlineData(@"\\server\share")]
    [InlineData("file:///C:/Docs/a.txt")]
    [InlineData(@"%USERPROFILE%\Documents")]
    [InlineData("\"C:\\My Folder\"")]
    public void Full_paths_look_like_paths(string value)
    {
        Assert.True(ResourceAddress.LooksLikePath(value));
        Assert.False(ResourceAddress.IsWeb(value));
    }

    [Theory]
    [InlineData("https://example.com/a?b=c")]
    [InlineData("http://localhost:8080")]
    public void Web_links_are_web(string value)
    {
        Assert.True(ResourceAddress.IsWeb(value));
        Assert.False(ResourceAddress.LooksLikePath(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("example.com")]
    [InlineData(@"docs\file.txt")]
    [InlineData("C:file.txt")]
    [InlineData("/home/me")]
    [InlineData("ftp://example.com")]
    [InlineData("https://exa mple.com")]
    [InlineData(@"C:\a|b")]
    public void Anything_else_is_neither(string? value)
    {
        Assert.False(ResourceAddress.IsWeb(value));
        Assert.False(ResourceAddress.LooksLikePath(value));
    }

    [Fact]
    public void Clean_trims_and_drops_one_pair_of_quotes() =>
        Assert.Equal(@"C:\My Folder", ResourceAddress.Clean("  \"C:\\My Folder\" "));
}
