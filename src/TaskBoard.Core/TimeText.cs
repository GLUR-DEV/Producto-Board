using System.Globalization;

namespace TaskBoard.Core;

internal static class TimeText
{
    /// <summary>"23 Dec, 6:40 pm", on this device's clock.</summary>
    public static string DayAndTime(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        return $"{local.ToString("d MMM, h:mm", CultureInfo.InvariantCulture)} {(local.Hour < 12 ? "am" : "pm")}";
    }
}
