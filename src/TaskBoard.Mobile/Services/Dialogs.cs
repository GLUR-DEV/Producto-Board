using TaskBoard.Core;

namespace TaskBoard.Mobile.Services;

public static class Dialogs
{
    private const string Keep = "Keep my cards and merge", Wipe = "Wipe this phone's board first";

    public static async Task<ReplaceChoice> AskReplaceAsync()
    {
        if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page is not { } page)
            return ReplaceChoice.Cancel;
        string? answer = await page.DisplayActionSheetAsync(
            "This is not the PC you paired with before", "Cancel", null, Keep, Wipe);
        return answer switch
        {
            Keep => ReplaceChoice.KeepAndMerge,
            Wipe => ReplaceChoice.Wipe,
            _ => ReplaceChoice.Cancel
        };
    }
}
