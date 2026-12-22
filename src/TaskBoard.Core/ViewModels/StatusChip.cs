namespace TaskBoard.Core.ViewModels;

public enum ChipKind { Ok, Busy, Warning, Error }

/// <summary>What happens when the chip is tapped.</summary>
public enum ChipAction { None, Help, Settings, Message }

/// <summary>The sync status chip on the board screen.</summary>
public sealed record StatusChip(string Text, ChipKind Kind, ChipAction Action, string? Message = null)
{
    public static StatusChip For(SyncStatus status, bool paired, bool phoneIsOlder, bool hasSynced)
    {
        if (!paired) return new("Not paired", ChipKind.Warning, ChipAction.Settings);
        return status switch
        {
            SyncStatus.Syncing => new("Syncing...", ChipKind.Busy, ChipAction.None),
            SyncStatus.Offline => new("Offline", ChipKind.Warning, ChipAction.Help),
            SyncStatus.Unauthorized => new("Pair again", ChipKind.Error, ChipAction.Settings),
            SyncStatus.UpdateRequired => new("Update needed", ChipKind.Error, ChipAction.Message,
                phoneIsOlder
                    ? "The PC runs a newer version of Task Board than this phone. Install the latest Task Board app on this phone."
                    : "This phone runs a newer version of Task Board than the PC. Update Task Board on the PC."),
            SyncStatus.ServerStarting => new("PC starting", ChipKind.Warning, ChipAction.None),
            SyncStatus.TooLarge => new("Too large", ChipKind.Error, ChipAction.Message,
                "The PC refused the changes because they are too large. Remove some cards or shorten long text, then sync again."),
            _ => hasSynced
                ? new("Synced", ChipKind.Ok, ChipAction.None)
                : new("Not synced yet", ChipKind.Busy, ChipAction.None)
        };
    }
}
