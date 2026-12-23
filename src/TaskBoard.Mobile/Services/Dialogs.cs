using TaskBoard.Core;

namespace TaskBoard.Mobile.Services;

public static class Dialogs
{
    private const string Keep = "Keep my cards and merge", Wipe = "Wipe this phone's board first",
        WipeMeds = "Wipe this phone's board and medication first";

    public static async Task<ReplaceChoice> AskReplaceAsync(bool hasMedication)
    {
        if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page is not { } page)
            return ReplaceChoice.Cancel;
        string? answer = await page.DisplayActionSheetAsync(
            "This is not the PC you paired with before", "Cancel", null, Keep, hasMedication ? WipeMeds : Wipe);
        return answer switch
        {
            Keep => ReplaceChoice.KeepAndMerge,
            Wipe or WipeMeds => ReplaceChoice.Wipe,
            _ => ReplaceChoice.Cancel
        };
    }
}
