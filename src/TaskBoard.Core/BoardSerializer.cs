using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace TaskBoard.Core;

public static class BoardSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(null, false), new DateConverter() }
    };

    public static string Serialize(BoardDocument document, bool forExport = false)
    {
        var root = JsonSerializer.SerializeToNode(document, Options)!.AsObject();
        foreach (string list in new[] { "cards", "dailyTasks" })
        {
            var array = root[list]!.AsArray();
            foreach (var item in array.ToList())
            {
                var card = item!.AsObject();
                if (card["deleted"] is not null)
                {
                    if (forExport) { array.Remove(item); continue; }
                    foreach (string key in card.Select(p => p.Key).ToList())
                        if (key is not ("id" or "deleted" or "seq")) card.Remove(key);
                }
                if (!forExport) continue;
                card.Remove("seq");
                if (card["steps"] is JsonArray steps)
                    foreach (var step in steps.Where(s => s!["deleted"] is not null).ToList()) steps.Remove(step);
            }
        }
        if (forExport)
        {
            // An exported file is made to be passed on, so it never holds medication
            root.Remove("medications");
            root.Remove("doses");
            root.Remove("dailyRun");
            // Nor what Claude said, or anything that could start a run
            foreach (string name in new[] { "runs", "asks", "autorunPhone" }) root.Remove(name);
            var phrases = root["phrases"]!.AsArray();
            foreach (var phrase in phrases.ToList())
                if (phrase!["removed"]!.GetValue<bool>()) phrases.Remove(phrase);
                else phrase.AsObject().Remove("seq");
            foreach (var category in root["categories"]!.AsArray()) category!.AsObject().Remove("seq");
            root["dailyDays"]!.AsObject().Remove("seq");
            root["dailyTime"]!.AsObject().Remove("seq");
        }
        return root.ToJsonString(Options);
    }

    /// <summary>Reads versions 3 to 10. Bad records are skipped and reported in <paramref name="rejected"/>.</summary>
    /// <param name="classify">Version 3 resources have no kind, so the desktop supplies it.</param>
    public static BoardDocument Deserialize(string json, HybridClock clock,
        Func<string, ResourceKind> classify, List<string> rejected)
    {
        var root = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true }) as JsonObject
                   ?? throw new InvalidDataException("This is not a board file.");
        int version = root["version"]?.GetValue<int>() ?? 0;
        if (version > BoardDocument.CurrentVersion) throw new InvalidDataException("This file was made by a newer version of the app.");
        if (version < 3) throw new InvalidDataException("This board file version is not supported.");

        List<CardRecord> Read(string name)
        {
            var result = new List<CardRecord>();
            foreach (var node in root[name] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject item) continue;
                try
                {
                    if (version == 3)
                        foreach (var resource in item["resources"] as JsonArray ?? new JsonArray())
                            if (resource is JsonObject r)
                                r["kind"] = classify(r["url"]?.GetValue<string>() ?? "").ToString();
                    var card = item.Deserialize<CardRecord>(Options)!;
                    if (!Enum.IsDefined(card.Priority) || !Enum.IsDefined(card.Status))
                        throw new JsonException("Unknown value.");
                    Limits.Apply(card);
                    if (version == 3)
                        foreach (string group in CardRecord.Groups) card.Stamps[group] = clock.Next();
                    foreach (string? stamp in card.AllStamps()) clock.Observe(stamp);
                    result.Add(card);
                }
                catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
                {
                    rejected.Add($"{item["id"]}: {ex.Message}");
                }
            }
            return result;
        }

        List<T> ReadEach<T>(string name, Func<T, T> clean, Func<T, string> stamp)
        {
            var result = new List<T>();
            foreach (var node in root[name] as JsonArray ?? new JsonArray())
            {
                if (node is not JsonObject item) continue;
                try
                {
                    var record = clean(item.Deserialize<T>(Options)!);
                    clock.Observe(stamp(record));
                    result.Add(record);
                }
                catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
                {
                    rejected.Add($"{item["id"]}: {ex.Message}");
                }
            }
            return result;
        }

        var cards = Read("cards");
        var daily = Read("dailyTasks");
        var meds = ReadEach<MedRecord>("medications", MedRules.Clean, m => m.Stamp);
        var doses = ReadEach<DoseRecord>("doses", MedRules.Clean, d => d.Stamp);
        var runs = ReadEach<RunRecord>("runs", RunRules.Clean, r => r.Stamp);
        var asks = ReadEach<RunAsk>("asks", RunRules.Clean, a => a.Stamp);
        foreach (string list in new[] { "cards", "dailyTasks", "medications", "doses", "runs", "asks" }) root.Remove(list);
        var document = root.Deserialize<BoardDocument>(Options)!;
        document.Version = BoardDocument.CurrentVersion;
        document.Cards = cards;
        document.DailyTasks = daily;
        document.Medications = meds.DistinctBy(m => m.Id).ToList();
        document.Doses = doses.DistinctBy(d => d.Id).ToList();
        document.Runs = runs.DistinctBy(r => r.StepId).ToList();
        document.Asks = asks.DistinctBy(a => a.StepId).ToList();
        document.AutorunPhone ??= new();
        document.AutorunPhone.Stamp ??= "";
        clock.Observe(document.AutorunPhone.Stamp);
        document.Phrases = (document.Phrases ?? new()).Where(p => p is not null).DistinctBy(p => p.Id).ToList();
        foreach (var p in document.Phrases)
        {
            Limits.Apply(p);
            clock.Observe(p.Stamp);
        }
        foreach (var c in document.Categories)
        {
            c.Name = Limits.Cut(c.Name, Limits.Category);
            clock.Observe(c.Stamp);
        }
        clock.Observe(document.DailyDays.Stamp);
        clock.Observe(document.DailyTime.Stamp);
        return document;
    }

    /// <summary>Writes yyyy-MM-dd; also reads the old 2026-12-28T00:00:00 form.</summary>
    private sealed class DateConverter : JsonConverter<DateOnly>
    {
        public override DateOnly Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            string text = reader.GetString() ?? "";
            return DateOnly.ParseExact(text.Length > 10 ? text[..10] : text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
}
