using TaskBoard.Core;
using Xunit;

namespace TaskBoard.Core.Tests;

public class SettingsMigrationTests
{
    [Fact]
    public void MovesDataOnceAndKeepsDeviceSettings()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string settings = Path.Combine(folder, "settings.json");
        var id = Guid.NewGuid();
        File.WriteAllText(settings, $$"""
            {"MinimizeToTray":true,"Categories":["Bug","bug"],"DailyDays":["Monday"],"DailyTime":"09:00",
             "DailyTasks":[{"Id":"{{id}}","Title":"Stand-up","DueDate":"2026-12-01T00:00:00"}]}
            """);

        Assert.True(SettingsMigration.Run(folder, _ => ResourceKind.Web, new()));
        var board = BoardFiles.Load(Path.Combine(folder, "board.json"), out _)!;
        Assert.Equal(id, board.DailyTasks[0].Id);
        Assert.Single(board.Categories);
        Assert.Equal("09:00", board.DailyTime.Value);
        Assert.Contains("MinimizeToTray", File.ReadAllText(settings));
        Assert.DoesNotContain("DailyTasks", File.ReadAllText(settings));
        Assert.True(File.Exists(Path.Combine(folder, "settings.v3.json.bak")));
        Assert.False(SettingsMigration.Run(folder, _ => ResourceKind.Web, new()));
        Directory.Delete(folder, true);
    }
}
