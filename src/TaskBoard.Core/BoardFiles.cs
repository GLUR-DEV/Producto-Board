using System.Text.Json;

namespace TaskBoard.Core;

/// <summary>Loads board.json, falling back to the .bak. A damaged file is moved aside, never overwritten.</summary>
public static class BoardFiles
{
    /// <summary>Null means there is nothing usable: first run, or both files damaged (see warning).</summary>
    public static BoardDocument? Load(string path, out string? warning)
    {
        warning = null;
        foreach (string file in new[] { path, path + ".bak" })
        {
            if (!File.Exists(file)) continue;
            var rejected = new List<string>();
            try
            {
                var document = BoardSerializer.Deserialize(File.ReadAllText(file),
                    new HybridClock("00000000"), _ => ResourceKind.Path, rejected);
                if (rejected.Count > 0) File.Copy(file, Aside(path), true);
                if (rejected.Count > 0) warning = "Some records could not be read. A copy of the file was kept.";
                return document;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
            {
                File.Move(file, Aside(file), true);
                warning = "A damaged board file was set aside.";
            }
        }
        return null;
    }

    private static string Aside(string path) => $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
}
