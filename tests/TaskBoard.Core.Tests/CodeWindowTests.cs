using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class CodeWindowTests
{
    private static string Best(string folder, params string[] open) =>
        string.Join(" + ", CodeWindow.Best(folder, open.Select(o => new CodeWindow(o, o.Split('|')))).Select(w => w.Open));

    [Theory]
    [InlineData(@"S:\Code\App", @"S:\Code\App\v1", @"S:\Code\App", @"S:\Code\App")] // the same folder first
    [InlineData(@"S:\Code\App", @"S:\Code", @"S:\Code\App\a\b\c", @"S:\Code\App\a\b\c")] // then inside, however deep
    [InlineData(@"S:\Code\App", @"S:\Code\App\v1\tests", @"S:\Code\App\v1", @"S:\Code\App\v1")] // the nearest inside
    [InlineData(@"S:\Code\App\v1", @"S:\Code", @"S:\Code\App", @"S:\Code\App")] // the nearest around
    public void The_closest_window_wins(string folder, string one, string two, string expected)
    {
        Assert.Equal(expected, Best(folder, one, two));
        Assert.Equal(expected, Best(folder, two, one));
    }

    [Fact]
    public void Windows_that_fit_equally_well_are_all_returned() =>
        Assert.Equal(@"S:\App\v1 + S:\App\v2", Best(@"S:\App", @"S:\App\v1", @"S:\Other", @"S:\App\v2", @"S:\App\v1\src"));

    [Theory]
    [InlineData(@"S:\Code\App", @"S:\Code\App2")] // only starts with the same letters
    [InlineData(@"S:\Code\App", @"C:\Code\App")]
    [InlineData(@"S:\Code\App", @"S:\")] // a whole drive is around everything
    [InlineData(@"S:\", @"S:\Code")]
    [InlineData("", @"S:\Code")]
    public void Other_folders_do_not_fit(string folder, string open) => Assert.Equal("", Best(folder, open));

    [Theory]
    [InlineData(@"S:\Code\App\", "s:/code/app")]
    [InlineData(@"S:\", @"s:\")]
    [InlineData(@"\\server\share\App", @"\\SERVER\share\App")]
    public void The_same_folder_may_be_written_differently(string folder, string open) => Assert.Equal(open, Best(folder, open));

    [Fact]
    public void Any_folder_of_a_workspace_counts() =>
        Assert.Equal(@"S:\Lib|S:\App", Best(@"S:\App", @"S:\App\v1", @"S:\Lib|S:\App"));

    [Fact]
    public void No_windows_is_fine() => Assert.Equal("", Best(@"S:\App"));
}
