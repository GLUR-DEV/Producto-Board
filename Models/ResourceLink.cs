using System.ComponentModel;
using System.Diagnostics;

namespace TaskBoard.Models;

/// <summary>A labelled web link attached to a card (a card can hold up to <see cref="MaxPerCard"/>).</summary>
public sealed class ResourceLink
{
    public const int MaxPerCard = 3;
    public const int MaxLabelLength = 24;
    public const int MaxUrlLength = 300;

    public string Label { get; set; } = "";
    public string Url { get; set; } = "";

    public ResourceLink Clone() => new() { Label = Label, Url = Url };
}

/// <summary>Helpers for resource link URLs.</summary>
internal static class ResourceLinks
{
    /// <summary>True for an absolute http:// or https:// address without spaces.</summary>
    public static bool IsValidUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsWhiteSpace)) return false;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>The text shown for a link: its label, or its address when the label is empty.</summary>
    public static string DisplayText(ResourceLink link) =>
        string.IsNullOrWhiteSpace(link.Label) ? link.Url.Trim() : link.Label.Trim();

    /// <summary>Opens the address in the default browser. Returns false if that failed.</summary>
    public static bool TryOpen(string url)
    {
        url = url.Trim();
        if (!IsValidUrl(url)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
