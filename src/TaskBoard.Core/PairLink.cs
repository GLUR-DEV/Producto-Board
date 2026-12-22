using System.Text;

namespace TaskBoard.Core;

/// <summary>What the desktop's QR code and taskboard:// link carry. Typed entries are cleaned up the same way.</summary>
public sealed record PairLink(string Host, string Code, string? ServerId)
{
    /// <summary>taskboard://pair?host=NAME&amp;code=XXXXX-XXXXX&amp;server=ID, or null if it is anything else.</summary>
    public static PairLink? Parse(string? text)
    {
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var uri)
            || !uri.Scheme.Equals("taskboard", StringComparison.OrdinalIgnoreCase)
            || !uri.Host.Equals("pair", StringComparison.OrdinalIgnoreCase)) return null;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq > 0) values[part[..eq]] = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
        }
        string host = NormaliseHost(values.GetValueOrDefault("host"));
        string? code = NormaliseCode(values.GetValueOrDefault("code"));
        if (host.Length == 0 || code is null) return null;
        string? server = values.GetValueOrDefault("server")?.Trim();
        return new PairLink(host, code, string.IsNullOrEmpty(server) ? null : server);
    }

    /// <summary>The tailnet name alone: no scheme, path or spaces, lower case. Empty if there is nothing usable.</summary>
    public static string NormaliseHost(string? text)
    {
        string host = (text ?? "").Trim();
        foreach (string scheme in new[] { "https://", "http://" })
            if (host.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) host = host[scheme.Length..];
        int slash = host.IndexOf('/');
        if (slash >= 0) host = host[..slash];
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        return host.Any(char.IsWhiteSpace) ? "" : host;
    }

    /// <summary>XXXXX-XXXXX in capitals. Null unless exactly ten letters or digits were given.</summary>
    public static string? NormaliseCode(string? text)
    {
        var sb = new StringBuilder();
        foreach (char c in (text ?? "").ToUpperInvariant())
        {
            if (!char.IsLetterOrDigit(c)) continue;
            sb.Append(c switch { 'O' => '0', 'I' or 'L' => '1', _ => c }); // the alphabet has no O, I or L
        }
        return sb.Length == 10 ? $"{sb.ToString(0, 5)}-{sb.ToString(5, 5)}" : null;
    }
}
