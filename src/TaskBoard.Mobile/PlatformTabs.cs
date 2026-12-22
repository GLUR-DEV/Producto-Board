using Microsoft.Maui.Controls.PlatformConfiguration;
using Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;

namespace TaskBoard.Mobile;

/// <summary>Kept apart because the Android-specific namespace reuses names such as Application and TabbedPage.</summary>
internal static class PlatformTabs
{
    public static void Configure(Microsoft.Maui.Controls.TabbedPage tabs) =>
        tabs.On<Microsoft.Maui.Controls.PlatformConfiguration.Android>()
            .SetToolbarPlacement(ToolbarPlacement.Top).SetIsSwipePagingEnabled(true);
}
