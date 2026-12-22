using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using Xunit;

namespace TaskBoard.ViewModels.Tests;

public class StatusChipTests
{
    [Fact]
    public void Unpaired_phone_says_not_paired_and_opens_settings()
    {
        var chip = StatusChip.For(SyncStatus.Offline, paired: false, phoneIsOlder: false, hasSynced: true);
        Assert.Equal("Not paired", chip.Text);
        Assert.Equal(ChipAction.Settings, chip.Action);
    }

    [Theory]
    [InlineData(SyncStatus.Idle, true, "Synced", ChipAction.None)]
    [InlineData(SyncStatus.Idle, false, "Not synced yet", ChipAction.None)]
    [InlineData(SyncStatus.Syncing, false, "Syncing...", ChipAction.None)]
    [InlineData(SyncStatus.Offline, true, "Offline", ChipAction.Help)]
    [InlineData(SyncStatus.Unauthorized, true, "Pair again", ChipAction.Settings)]
    [InlineData(SyncStatus.ServerStarting, true, "PC starting", ChipAction.None)]
    [InlineData(SyncStatus.TooLarge, true, "Too large", ChipAction.Message)]
    [InlineData(SyncStatus.UpdateRequired, true, "Update needed", ChipAction.Message)]
    public void Each_status_has_its_label_and_tap(SyncStatus status, bool hasSynced, string text, ChipAction action)
    {
        var chip = StatusChip.For(status, paired: true, phoneIsOlder: false, hasSynced: hasSynced);
        Assert.Equal(text, chip.Text);
        Assert.Equal(action, chip.Action);
        Assert.Equal(action == ChipAction.Message, chip.Message is not null);
    }

    [Fact]
    public void Update_message_says_which_side_is_older()
    {
        var phoneOlder = StatusChip.For(SyncStatus.UpdateRequired, true, phoneIsOlder: true, hasSynced: false);
        var pcOlder = StatusChip.For(SyncStatus.UpdateRequired, true, phoneIsOlder: false, hasSynced: false);
        Assert.Contains("this phone", phoneOlder.Message);
        Assert.Contains("on the PC", pcOlder.Message);
        Assert.NotEqual(phoneOlder.Message, pcOlder.Message);
    }
}
