using System.Text.Json;
using System.Text.Json.Nodes;

namespace TaskBoard.Core;

/// <summary>First run after 0.3.1: moves daily tasks, schedule and categories out of settings.json.</summary>
public static class SettingsMigration
{
    /// <summary>
    /// Returns false if there was nothing to do. board.json is written before settings.json is touched,
    /// so a failure leaves the old settings as they were. Errors are thrown to the caller.
    /// </summary>
    public static bool Run(string folder, Func<string, ResourceKind> classify, List<string> rejected)
    {
        string board = Path.Combine(folder, "board.json");
        string settingsPath = Path.Combine(folder, "settings.json");
        if (File.Exists(board) || File.Exists(board + ".bak") || !File.Exists(settingsPath)) return false;

        var old = JsonNode.Parse(File.ReadAllText(settingsPath),
            new JsonNodeOptions { PropertyNameCaseInsensitive = true }) as JsonObject
            ?? throw new InvalidDataException("settings.json is not readable.");

        string device = Guid.NewGuid().ToString("N")[..8];
        var clock = new HybridClock(device);
        var source = new JsonObject
        {
            ["version"] = 3,
            ["dailyTasks"] = old["DailyTasks"]?.DeepClone() ?? new JsonArray()
        };
        // Reuses the version 3 reader: task ids are kept, so older daily copies still link to them
        var document = BoardSerializer.Deserialize(source.ToJsonString(), clock, classify, rejected);
        document.DeviceId = device;

        var names = (old["Categories"] as JsonArray ?? new JsonArray())
            .Select(n => Limits.Cut(n?.GetValue<string>().Trim(), Limits.Category))
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string name in names)
            document.Categories.Add(new() { Name = name, Stamp = clock.Next() });

        var days = (old["DailyDays"] as JsonArray ?? new JsonArray())
            .Select(n => Enum.Parse<DayOfWeek>(n!.ToString(), true)).Distinct().Order().ToList();
        if (days.Count == 0) days = Enum.GetValues<DayOfWeek>().ToList();
        document.DailyDays = new() { Value = days, Stamp = clock.Next() };
        document.DailyTime = new() { Value = old["DailyTime"]?.GetValue<string>() ?? "00:01", Stamp = clock.Next() };

        File.WriteAllText(board + ".tmp", BoardSerializer.Serialize(document));
        File.Move(board + ".tmp", board);

        string backup = Path.Combine(folder, "settings.v3.json.bak");
        if (File.Exists(backup)) backup = Path.Combine(folder, $"settings.v3.{DateTime.Now:yyyyMMdd-HHmmss}.json.bak");
        File.Copy(settingsPath, backup);
        foreach (string key in new[] { "Categories", "DailyTasks", "DailyDays", "DailyTime" }) old.Remove(key);
        File.WriteAllText(settingsPath, old.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }
}
