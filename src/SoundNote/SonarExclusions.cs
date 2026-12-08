using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SoundNote;

/// <summary>
/// The devices excluded in SteelSeries Sonar's own device lists (per channel), read from Sonar's
/// local settings database. The database is never opened in place: a temporary copy is read
/// read-only with Windows' built-in SQLite and deleted straight away. Any failure means "no exclusions".
/// </summary>
internal sealed class SonarExclusions
{
    private static readonly string DbPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "SteelSeries", "GG", "apps", "sonar", "db", "database.db");

    private readonly Dictionary<string, (HashSet<string> ids, HashSet<string> hwids)> _lists = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _loadedStamp = DateTime.MinValue;

    // Sonar's list names. Output channels exclude render devices, the mic excludes capture devices.
    public const string Game = "GAME", Chat = "CHAT_RENDER", Media = "MEDIA", Aux = "AUX", Mic = "CHAT_CAPTURE";
    public static readonly string[] OutputLists = { Game, Chat, Media, Aux };

    /// <summary>List name for a Sonar route key (game, chat, media, aux, mic, monitoring, streaming).</summary>
    public static string[] ListsForRoute(string key) => key.ToLowerInvariant() switch
    {
        "game" => new[] { Game },
        "chat" => new[] { Chat },
        "media" => new[] { Media },
        "aux" => new[] { Aux },
        "mic" => new[] { Mic },
        _ => OutputLists, // streamer mode mixes every channel into one output
    };

    /// <summary>True if the device is excluded in any of the given Sonar lists.</summary>
    public bool IsExcluded(string deviceId, string? hardwareId, IEnumerable<string> lists)
    {
        Refresh();
        foreach (var l in lists)
        {
            if (!_lists.TryGetValue(l, out var e)) continue;
            if (e.ids.Contains(deviceId)) return true;
            if (hardwareId != null && e.hwids.Contains(hardwareId)) return true;
        }
        return false;
    }

    private void Refresh()
    {
        try
        {
            if (!File.Exists(DbPath)) { _lists.Clear(); return; }
            var stamp = File.GetLastWriteTimeUtc(DbPath);
            var wal = DbPath + "-wal";
            if (File.Exists(wal)) stamp = new[] { stamp, File.GetLastWriteTimeUtc(wal) }.Max();
            if (stamp == _loadedStamp) return;
            var values = ReadKeyValues();
            if (values == null) return; // keep the last good lists
            _lists.Clear();
            foreach (var name in OutputLists.Append(Mic))
            {
                var ids = ParseList(values, name + "_FALLBACK_EXCLUDED_DEVICES", "devices");
                var hw = ParseList(values, name + "_FALLBACK_EXCLUDED_HWID", null);
                _lists[name] = (ids, hw);
            }
            _loadedStamp = stamp;
        }
        catch { /* exclusions are optional */ }
    }

    private static HashSet<string> ParseList(Dictionary<string, string> values, string key, string? property)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!values.TryGetValue(key, out var json) || string.IsNullOrWhiteSpace(json)) return set;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (property != null && root.TryGetProperty(property, out var p)) root = p;
                else
                {
                    // Unknown wrapper: take the first array inside it.
                    foreach (var prop in root.EnumerateObject())
                        if (prop.Value.ValueKind == JsonValueKind.Array) { root = prop.Value; break; }
                }
            }
            if (root.ValueKind == JsonValueKind.Array)
                foreach (var e in root.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } s) set.Add(s);
        }
        catch { }
        return set;
    }

    /// <summary>Reads Sonar's key_value table from a temporary copy of its database.</summary>
    private static Dictionary<string, string>? ReadKeyValues()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "SoundNote");
        var copy = Path.Combine(tmpDir, $"sonar-{Guid.NewGuid():N}.db");
        try
        {
            Directory.CreateDirectory(tmpDir);
            using (var src = new FileStream(DbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = new FileStream(copy, FileMode.CreateNew, FileAccess.Write))
                src.CopyTo(dst);
            var wal = DbPath + "-wal";
            if (File.Exists(wal))
            {
                using var src = new FileStream(wal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var dst = new FileStream(copy + "-wal", FileMode.CreateNew, FileAccess.Write);
                src.CopyTo(dst);
            }
            return Sqlite.ReadKeyValue(copy);
        }
        catch { return null; }
        finally
        {
            foreach (var f in new[] { copy, copy + "-wal", copy + "-shm", copy + "-journal" })
                try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }

    /// <summary>Minimal read-only access through winsqlite3.dll, which ships with Windows 10 and 11.</summary>
    private static class Sqlite
    {
        private const string Dll = "winsqlite3.dll";
        private const int SQLITE_OK = 0, SQLITE_ROW = 100, SQLITE_OPEN_READONLY = 1;

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_close(IntPtr db);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, IntPtr tail);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_column_bytes(IntPtr stmt, int col);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        private static extern int sqlite3_finalize(IntPtr stmt);

        private static byte[] Utf8Z(string s) => Encoding.UTF8.GetBytes(s + "\0");

        private static string? Column(IntPtr stmt, int col)
        {
            var p = sqlite3_column_text(stmt, col);
            if (p == IntPtr.Zero) return null;
            int n = sqlite3_column_bytes(stmt, col);
            var buf = new byte[n];
            Marshal.Copy(p, buf, 0, n);
            return Encoding.UTF8.GetString(buf);
        }

        public static Dictionary<string, string>? ReadKeyValue(string file)
        {
            if (sqlite3_open_v2(Utf8Z(file), out var db, SQLITE_OPEN_READONLY, IntPtr.Zero) != SQLITE_OK)
            {
                if (db != IntPtr.Zero) sqlite3_close(db);
                return null;
            }
            try
            {
                if (sqlite3_prepare_v2(db, Utf8Z("SELECT key, value FROM key_value WHERE key LIKE '%_FALLBACK_EXCLUDED_%'"), -1, out var stmt, IntPtr.Zero) != SQLITE_OK)
                    return null;
                try
                {
                    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    while (sqlite3_step(stmt) == SQLITE_ROW)
                        if (Column(stmt, 0) is { } k) result[k] = Column(stmt, 1) ?? "";
                    return result;
                }
                finally { sqlite3_finalize(stmt); }
            }
            finally { sqlite3_close(db); }
        }
    }
}
