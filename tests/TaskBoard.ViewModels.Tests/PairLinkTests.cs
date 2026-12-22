using TaskBoard.Core;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class PairLinkTests
{
    [Fact]
    public void Parses_the_desktop_link()
    {
        var link = PairLink.Parse("taskboard://pair?host=PC.tail1234.ts.net&code=7M3Q9-4XK2B&server=abc-123");
        Assert.NotNull(link);
        Assert.Equal("pc.tail1234.ts.net", link.Host);
        Assert.Equal("7M3Q9-4XK2B", link.Code);
        Assert.Equal("abc-123", link.ServerId);
    }

    [Fact]
    public void Server_id_is_optional()
    {
        var link = PairLink.Parse("taskboard://pair?host=pc.ts.net&code=7M3Q94XK2B");
        Assert.NotNull(link);
        Assert.Null(link.ServerId);
    }

    [Theory]
    [InlineData("https://pair?host=pc.ts.net&code=7M3Q9-4XK2B")]
    [InlineData("taskboard://other?host=pc.ts.net&code=7M3Q9-4XK2B")]
    [InlineData("taskboard://pair?host=pc.ts.net")]
    [InlineData("taskboard://pair?host=pc.ts.net&code=123")]
    [InlineData("taskboard://pair?code=7M3Q9-4XK2B")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_anything_else(string? text) => Assert.Null(PairLink.Parse(text));

    [Fact]
    public void Typed_codes_are_cleaned_up()
    {
        Assert.Equal("7M3Q9-4XK2B", PairLink.NormaliseCode(" 7m3q9 4xk2b "));
        Assert.Equal("00000-11111", PairLink.NormaliseCode("o0o0o-iLiLi"));
    }

    [Fact]
    public void Typed_hosts_lose_scheme_and_path()
    {
        Assert.Equal("pc.ts.net", PairLink.NormaliseHost(" https://PC.ts.net/ "));
        Assert.Equal("", PairLink.NormaliseHost("my pc"));
    }
}
