using System.Text.Json;

namespace TaskBoard.Core;

/// <summary>What a background run of Claude Code came to.</summary>
/// <param name="Ok">False when it ended with an error; <paramref name="Text"/> then says which.</param>
/// <param name="Session">The conversation, or empty when it is not known.</param>
/// <param name="Refused">The tools and commands that it was not allowed to use.</param>
public sealed record ClaudeReply(bool Ok, string Text, string Session, IReadOnlyList<string> Refused);

/// <summary>Reads what "claude --print --output-format json" writes.</summary>
public static class ClaudeOutput
{
    public static ClaudeReply Read(string output, string errors, int exitCode)
    {
        try
        {
            using var json = JsonDocument.Parse(output);
            var root = json.RootElement;
            // With verbose output on, it is a list with the result at the end
            if (root.ValueKind == JsonValueKind.Array) root = root.EnumerateArray().Last();
            if (Text(root, "type") == "result")
            {
                bool ok = exitCode == 0 && Text(root, "subtype") == "success"
                    && !(root.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True);
                string text = Text(root, "result").Trim();
                if (text.Length == 0 && root.TryGetProperty("errors", out var list) && list.ValueKind == JsonValueKind.Array)
                    text = string.Join("\n", list.EnumerateArray().Select(e => e.ToString())).Trim();
                if (text.Length == 0) text = ok ? "(Claude finished without a reply.)" : $"Claude Code stopped with an error ({Text(root, "subtype")}).";
                return new(ok, text, Text(root, "session_id"), Refused(root));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        string said = Limits.Cut(errors.Trim().Length > 0 ? errors.Trim() : output.Trim(), 500);
        return new(false, said.Length > 0 ? said : $"Claude Code stopped without an answer (code {exitCode}).", "", []);
    }

    private static string Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static List<string> Refused(JsonElement root)
    {
        var refused = new List<string>();
        if (!root.TryGetProperty("permission_denials", out var list) || list.ValueKind != JsonValueKind.Array) return refused;
        foreach (var item in list.EnumerateArray())
        {
            string tool = Text(item, "tool_name");
            if (tool.Length == 0) continue;
            string command = item.TryGetProperty("tool_input", out var input) && input.ValueKind == JsonValueKind.Object ? Text(input, "command") : "";
            command = string.Join(" ", command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            refused.Add(command.Length == 0 ? tool : $"{tool} ({(command.Length > 80 ? Limits.Cut(command, 80) + "..." : command)})");
        }
        return refused;
    }
}
