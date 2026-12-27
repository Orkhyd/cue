using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Cue.Core;

public static class Importers
{
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static readonly string User = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static List<string> Run(Store store, Settings settings)
    {
        var report = new List<string>();
        ClearLeftovers();
        if (settings.Paused) return report;
        void Try(string name, string file, Func<string, long, IEnumerable<Item>> read)
        {
            try
            {
                var since = Math.Max(store.Mark(name + "|" + file), store.Mark("floor"));
                var oldest = DateTimeOffset.UtcNow.AddDays(-settings.RetentionDays).ToUnixTimeMilliseconds();
                var items = read(file, Math.Max(since, oldest)).ToList();
                var n = store.AddAll(items);
                if (items.Count > 0) store.SetMark(name + "|" + file, items.Max(i => i.At));
                report.Add($"{name}: {items.Count} new, {n} kept");
            }
            catch (Exception e) when (e is IOException or SqliteException or UnauthorizedAccessException) { report.Add($"{name}: {e.Message}"); }
        }
        if (settings.ImportBrowserHistory)
        {
            foreach (var (name, dir) in new[] { ("chrome", @"Google\Chrome"), ("msedge", @"Microsoft\Edge"), ("brave", @"BraveSoftware\Brave-Browser"), ("vivaldi", "Vivaldi"), ("chromium", "Chromium") })
                foreach (var file in Profiles(Path.Combine(Local, dir, "User Data"), "History")) Try(name, file, (f, s) => Chromium(name, f, s));
            foreach (var (name, dir) in new[] { ("firefox", @"Mozilla\Firefox\Profiles"), ("zen", @"zen\Profiles"), ("librewolf", @"librewolf\Profiles") })
                foreach (var file in Profiles(Path.Combine(Roaming, dir), "places.sqlite")) Try(name, file, (f, s) => Firefox(name, f, s));
        }
        if (settings.ImportAgentPrompts)
        {
            var claude = new[] { settings.ClaudeConfigDir, Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"), Path.Combine(User, ".claude") };
            foreach (var dir in claude.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                if (File.Exists(Path.Combine(dir, "history.jsonl"))) Try("Claude Code", Path.Combine(dir, "history.jsonl"), (f, s) => Prompts("Claude Code", f, s));
            var codex = Path.Combine(User, ".codex", "history.jsonl");
            if (File.Exists(codex)) Try("Codex", codex, (f, s) => Prompts("Codex", f, s));
        }
        store.Trim();
        return report;
    }

    static IEnumerable<string> Profiles(string root, string file) =>
        !Directory.Exists(root) ? [] : Directory.EnumerateDirectories(root).Select(d => Path.Combine(d, file)).Where(File.Exists);

    const long Epoch1601 = 11_644_473_600_000;

    public static List<Item> Chromium(string app, string file, long since) => Read(app, file,
        "SELECT u.url, u.title, v.visit_time/1000-11644473600000, '' FROM visits v JOIN urls u ON u.id=v.url WHERE v.visit_time>$since", (since + Epoch1601 + 1) * 1000 - 1);
    public static List<Item> Firefox(string app, string file, long since) => Read(app, file,
        "SELECT p.url, p.title, v.visit_date/1000, p.description FROM moz_historyvisits v JOIN moz_places p ON p.id=v.place_id WHERE v.visit_date>$since AND v.visit_type NOT IN (4,7,8)", (since + 1) * 1000 - 1);

    public static void ClearLeftovers()
    {
        foreach (var dir in new DirectoryInfo(Settings.Home).EnumerateDirectories("read-*").Where(d => d.CreationTimeUtc < DateTime.UtcNow.AddMinutes(-2)))
            try { dir.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static List<Item> Read(string app, string file, string sql, long since)
    {
        var dir = Path.Combine(Settings.Home, "read-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var copy = Path.Combine(dir, "copy.sqlite");
            Copy(file, copy);
            if (File.Exists(file + "-wal")) Copy(file + "-wal", copy + "-wal");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString());
            db.Open();
            using var c = db.CreateCommand();
            c.CommandText = sql;
            c.Parameters.AddWithValue("$since", since);
            using var r = c.ExecuteReader();
            var items = new List<Item>();
            while (r.Read()) items.Add(new("web", app, r.IsDBNull(1) ? "" : r.GetString(1), r.GetString(0), r.IsDBNull(3) ? "" : r.GetString(3), r.GetInt64(2)));
            return items;
        }
        finally { Directory.Delete(dir, true); }
    }

    static void Copy(string from, string to)
    {
        using var a = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var b = File.Create(to);
        a.CopyTo(b);
    }

    public static List<Item> Prompts(string app, string file, long since)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var items = new List<Item>();
        while (reader.ReadLine() is { } line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var o = doc.RootElement;
                var text = o.TryGetProperty("display", out var d) ? d.GetString() : o.TryGetProperty("text", out var t) ? t.GetString() : null;
                long at = o.TryGetProperty("timestamp", out var ms) ? ms.GetInt64() : o.TryGetProperty("ts", out var s) ? s.GetInt64() * 1000 : 0;
                if (string.IsNullOrWhiteSpace(text) || text.StartsWith('/') || at <= since) continue;
                var project = o.TryGetProperty("project", out var p) ? Path.GetFileName(p.GetString()?.TrimEnd('\\', '/')) : null;
                items.Add(new("prompt", app, project ?? "", "", text, at));
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        }
        return items;
    }
}
