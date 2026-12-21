using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class BoardMergerTests
{
    private static BoardDocument Random(Random r)
    {
        var doc = new BoardDocument();
        for (int i = 1; i <= 3; i++)
        {
            if (r.Next(4) == 0) continue;
            var card = new CardRecord { Id = new Guid(i, 0, 0, new byte[8]) };
            if (r.Next(5) == 0) card.Deleted = $"{r.Next(5)}";
            else
            {
                card.Title = $"t{r.Next(5)}";
                card.Priority = (Priority)r.Next(3);
                card.Stamps["title"] = $"{r.Next(5)}";
                card.Stamps["priority"] = $"{r.Next(5)}";
            }
            doc.Cards.Add(card);
        }
        doc.Categories.Add(new() { Name = r.Next(2) == 0 ? "Bug" : "bug", Stamp = $"{r.Next(5)}", Removed = r.Next(2) == 0 });
        doc.DailyTime = new() { Value = $"0{r.Next(5)}:00", Stamp = $"{r.Next(5)}" };
        return doc;
    }

    private static BoardDocument Merge(BoardDocument a, BoardDocument b) => BoardMerger.Merge(a, b).Document;

    private static string Print(BoardDocument d) => string.Join(";",
        d.Cards.OrderBy(c => c.Id).Select(c => $"{c.Id} {c.Deleted} {c.Title} {c.Priority} " +
            string.Join(",", c.Stamps.OrderBy(s => s.Key)))
        .Concat(d.Categories.Select(c => $"{c.Name} {c.Stamp} {c.Removed}"))
        .Append($"{d.DailyTime.Value} {d.DailyTime.Stamp}"));

    [Fact]
    public void MergeOrderNeverMatters()
    {
        for (int seed = 0; seed < 1000; seed++)
        {
            var r = new Random(seed);
            BoardDocument a = Random(r), b = Random(r), c = Random(r);
            Assert.Equal(Print(Merge(a, b)), Print(Merge(b, a)));
            Assert.Equal(Print(Merge(Merge(a, b), c)), Print(Merge(a, Merge(b, c))));
            Assert.Equal(Print(Merge(a, b)), Print(Merge(Merge(a, b), b)));
        }
    }
}
