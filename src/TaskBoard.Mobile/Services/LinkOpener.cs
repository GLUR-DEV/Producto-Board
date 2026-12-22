namespace TaskBoard.Mobile.Services;

/// <summary>Opens a web link, asking each time whether to use the browser or stay in the app.</summary>
public static class LinkOpener
{
    private const string External = "Open in browser", InApp = "Open in the app";

    public static async Task OpenAsync(Page page, string address)
    {
        string? answer = await page.DisplayActionSheetAsync(address, "Cancel", null, External, InApp);
        if (answer is not (External or InApp)) return;
        bool opened;
        try
        {
            opened = await Browser.Default.OpenAsync(new Uri(address),
                answer == InApp ? BrowserLaunchMode.SystemPreferred : BrowserLaunchMode.External);
        }
        catch (Exception) { opened = false; } // no browser installed, or it refused the address
        if (!opened) await page.DisplayAlertAsync("Can't open the link", address, "OK");
    }
}
