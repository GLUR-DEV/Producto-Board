using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class BoardSerializerTests
{
    private static BoardDocument Load(string json, List<string> rejected) =>
        BoardSerializer.Deserialize(json, new HybridClock("a1b2c3d4"), _ => ResourceKind.Path, rejected);

    [Fact]
    public void ReadsVersion3AndRoundTrips()
    {
        const string old = """
            {"Version":3,"Cards":[{"Title":"A","DueDate":"2026-12-28T00:00:00",
              "Resources":[{"Label":"x","Url":"C:\\a"}]},{"Priority":"Urgent"}]}
            """;
        var rejected = new List<string>();
        var card = Assert.Single(Load(old, rejected).Cards);
        Assert.Single(rejected);
        Assert.Equal(new DateOnly(2026, 12, 28), card.DueDate);
        Assert.Equal(10, card.Stamps.Count);

        var again = Load(BoardSerializer.Serialize(new BoardDocument { Cards = { card } }), rejected);
        Assert.Equal(card.Resources, again.Cards[0].Resources);
    }

    [Fact]
    public void RefusesNewerFiles() =>
        Assert.Throws<InvalidDataException>(() => Load("{\"version\":11}", new()));
}
