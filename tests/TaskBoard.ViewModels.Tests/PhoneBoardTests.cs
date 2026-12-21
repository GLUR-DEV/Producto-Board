using TaskBoard.Core;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class PhoneBoardTests
{
    private static string NewFolder() => Path.Combine(Directory.CreateTempSubdirectory().FullName, "app");

    [Fact]
    public void First_run_starts_empty_and_writes_the_board()
    {
        using var board = PhoneBoard.Open(NewFolder());
        Assert.True(board.IsNew);
        Assert.Null(board.Warning);
        Assert.True(File.Exists(board.BoardPath));
    }

    [Fact]
    public void Device_id_and_cards_survive_a_restart()
    {
        string folder = NewFolder();
        string deviceId, title = "Buy milk";
        using (var first = PhoneBoard.Open(folder))
        {
            deviceId = first.Store.Snapshot().DeviceId;
            first.Store.AddCard(new CardRecord { Id = Guid.NewGuid(), Title = title });
            Assert.True(first.Flush());
        }
        using var second = PhoneBoard.Open(folder);
        Assert.False(second.IsNew);
        Assert.Equal(deviceId, second.Store.Snapshot().DeviceId);
        Assert.Contains(second.Store.Snapshot().Cards, c => c.Title == title);
    }

    [Fact]
    public void Damaged_board_is_set_aside_with_a_warning()
    {
        string folder = NewFolder();
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "board.json"), "{ not json");
        using var board = PhoneBoard.Open(folder);
        Assert.True(board.IsNew);
        Assert.NotNull(board.Warning);
        Assert.Contains(Directory.GetFiles(folder), f => f.Contains(".corrupt-"));
    }
}
