using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class HybridClockTests
{
    [Fact]
    public void StampsAlwaysRise()
    {
        var clock = new HybridClock("a1b2c3d4");
        string previous = clock.Next();
        for (int i = 0; i < 70_000; i++)
        {
            string next = clock.Next();
            Assert.True(string.CompareOrdinal(next, previous) > 0);
            previous = next;
        }
    }

    [Fact]
    public void SortsAfterReceivedStamp()
    {
        var clock = new HybridClock("a1b2c3d4");
        const string remote = "0fffffffffff-0003-ffffffff";
        clock.Observe(remote);
        Assert.True(string.CompareOrdinal(clock.Next(), remote) > 0);
    }
}
