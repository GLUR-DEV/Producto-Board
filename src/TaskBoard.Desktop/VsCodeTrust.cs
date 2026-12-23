using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TaskBoard;

/// <summary>
/// Whether VS Code trusts a folder. In one it does not trust, Claude Code is off and its link is dropped without a word.
/// VS Code offers no way to ask, so this reads (and never writes) the list it keeps.
/// </summary>
internal static class VsCodeTrust
{
    /// <summary>Null when it cannot be told, for example because VS Code moved its list.</summary>
    public static bool? IsTrusted(string folder)
    {
        string user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Code", "User");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (folder.StartsWith(@"\\", StringComparison.Ordinal)) return null; // kept in another form
        try
        {
            string settings = Path.Combine(user, "settings.json");
            if (File.Exists(settings)
                && Regex.IsMatch(File.ReadAllText(settings), @"^\s*""security\.workspace\.trust\.enabled""\s*:\s*false", RegexOptions.Multiline))
                return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        bool? result = null;
        // Newer versions of VS Code use the first one, older ones the second
        foreach (string file in new[]
                 {
                     Path.Combine(home, ".vscode-shared", "sharedStorage", "state.vscdb"),
                     Path.Combine(user, "globalStorage", "state.vscdb")
                 })
        {
            if (!File.Exists(file) || ReadList(file) is not { } json) continue;
            if (Covers(json, folder) is not { } covers) continue;
            if (covers) return true;
            result = false;
        }
        return result;
    }

    /// <summary>Trust of a folder includes everything in it. Null when the list is not in the known form.</summary>
    internal static bool? Covers(string json, string folder)
    {
        string wanted = Normal(folder);
        try
        {
            using var list = JsonDocument.Parse(json);
            foreach (var entry in list.RootElement.GetProperty("uriTrustInfo").EnumerateArray())
            {
                var uri = entry.GetProperty("uri");
                if (!entry.GetProperty("trusted").GetBoolean() || uri.GetProperty("scheme").GetString() != "file") continue;
                if (wanted.StartsWith(Normal(uri.GetProperty("path").GetString() ?? "?"), StringComparison.Ordinal)) return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>"/S:/Code" and "s:\Code\" both become "s:/code/".</summary>
    private static string Normal(string path) => path.Replace('\\', '/').Trim('/').ToLowerInvariant() + "/";

    // ---- SQLite, which is a part of Windows ----------------------------------

    private const int ReadOnly = 1, Row = 100;

    private static string? ReadList(string file)
    {
        IntPtr db = 0, query = 0;
        try
        {
            if (sqlite3_open_v2(file, out db, ReadOnly, 0) != 0) return null;
            sqlite3_busy_timeout(db, 500);
            if (sqlite3_prepare_v2(db, "SELECT value FROM ItemTable WHERE key = 'content.trust.model.key'", -1, out query, 0) != 0) return null;
            return sqlite3_step(query) == Row ? Marshal.PtrToStringUTF8(sqlite3_column_text(query, 0)) : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally
        {
            if (query != 0) sqlite3_finalize(query);
            if (db != 0) sqlite3_close(db);
        }
    }

    private const string Dll = "winsqlite3.dll";
    [DllImport(Dll)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll)] private static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Dll)] private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int bytes, out IntPtr query, IntPtr tail);
    [DllImport(Dll)] private static extern int sqlite3_step(IntPtr query);
    [DllImport(Dll)] private static extern IntPtr sqlite3_column_text(IntPtr query, int column);
    [DllImport(Dll)] private static extern int sqlite3_finalize(IntPtr query);
    [DllImport(Dll)] private static extern int sqlite3_close(IntPtr db);
}
