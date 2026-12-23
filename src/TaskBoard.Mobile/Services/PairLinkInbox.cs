namespace TaskBoard.Mobile.Services;

/// <summary>Holds a taskboard:// link until the app is ready for it, as the link can arrive before the screens exist.</summary>
public static class PairLinkInbox
{
    /// <summary>Not a pairing link: a notification uses it to open Settings.</summary>
    public const string OpenSettings = "taskboard://settings";
    /// <summary>The same, for medication.</summary>
    public const string OpenMeds = "taskboard://meds";

    private static string? _pending;
    private static Action<string>? _handler;

    public static void Offer(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("taskboard://", StringComparison.OrdinalIgnoreCase)) return;
        if (_handler is { } handler) handler(url);
        else _pending = url;
    }

    public static void SetHandler(Action<string> handler)
    {
        _handler = handler;
        if (_pending is not { } waiting) return;
        _pending = null;
        handler(waiting);
    }
}
