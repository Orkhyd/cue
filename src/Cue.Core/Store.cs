using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Cue.Core;

public sealed record Item(string Kind, string App, string Title, string Url, string Text, long At);
public sealed record Stored(long Id, string Kind, string App, string Title, string Url, string Text, long LastSeen);

public sealed class Store : IDisposable
{
    const int TextLimit = 8000;
    const long Hour = 3_600_000;
    readonly SqliteConnection db;
    readonly Lock gate = new();
    readonly Settings settings;

    static Store() => SQLitePCL.Batteries_V2.Init();

    public static string DefaultPath => Path.Combine(Settings.Home, "memory.sqlite");

    public Store(Settings settings, string? path = null)
    {
        this.settings = settings;
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var secret = Key(path);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        Run($"PRAGMA cipher='chacha20'; PRAGMA key='raw:{secret}'");
        Run("""
            PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000; PRAGMA secure_delete=ON; PRAGMA temp_store=MEMORY;
            CREATE TABLE IF NOT EXISTS items(id INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE, kind TEXT NOT NULL, app TEXT NOT NULL,
                title TEXT NOT NULL, url TEXT NOT NULL, text TEXT NOT NULL, last_seen INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS seen(item INTEGER NOT NULL REFERENCES items(id) ON DELETE CASCADE, at INTEGER NOT NULL, PRIMARY KEY(item, at)) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS seen_at ON seen(at);
            CREATE TABLE IF NOT EXISTS marks(name TEXT PRIMARY KEY, value INTEGER NOT NULL);
            CREATE VIRTUAL TABLE IF NOT EXISTS words USING fts5(title, url, text, tokenize="unicode61 remove_diacritics 2");
            PRAGMA foreign_keys=ON;
            """);
    }

    static string Key(string dbPath)
    {
        var file = dbPath + ".key";
        if (File.Exists(file)) return Convert.ToHexString(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser));
        if (File.Exists(dbPath)) throw new InvalidOperationException($"The key {file} is missing, so {dbPath} cannot be opened.");
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            f.Write(ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser));
        }
        catch (IOException) when (File.Exists(file)) { Thread.Sleep(200); return Key(dbPath); }
        return Convert.ToHexString(key);
    }

    public bool Add(Item item) => AddAll([item]) == 1;

    public int AddAll(IEnumerable<Item> items)
    {
        lock (gate)
        {
            if (settings.Paused) return 0;
            int n = 0;
            using var tx = db.BeginTransaction();
            foreach (var item in items) if (AddOne(item)) n++;
            tx.Commit();
            return n;
        }
    }

    bool AddOne(Item e)
    {
        if (e.At < Cutoff || Settings.Named(settings.ExcludedApps, e.App) || Privacy.IsPrivateWindow(e.Title)) return false;
        var url = "";
        if (e.Kind == "web")
        {
            if (Privacy.CleanUrl(e.Url, settings) is not { } clean) return false;
            url = clean;
        }
        var title = Clip(Privacy.Scrub(e.Title).Trim(), 300);
        var text = Clip(Privacy.Scrub(e.Text).Trim(), TextLimit);
        if (title.Length == 0 && text.Length == 0) return false;
        var key = e.Kind switch { "web" => "web " + url, "prompt" => "prompt " + text, _ => $"app {e.App} {title}" };

        var old = Rows("SELECT id,kind,app,title,url,text,last_seen FROM items WHERE key=$k", ("$k", key)).FirstOrDefault();
        long id;
        if (old is null)
        {
            id = (long)Scalar("INSERT INTO items(key,kind,app,title,url,text,last_seen) VALUES($k,$kind,$app,$title,$url,$text,$at) RETURNING id",
                ("$k", key), ("$kind", e.Kind), ("$app", e.App), ("$title", title), ("$url", url), ("$text", text), ("$at", e.At))!;
            Run("INSERT INTO words(rowid,title,url,text) VALUES($id,$t,$u,$x)", ("$id", id), ("$t", title), ("$u", url), ("$x", text));
        }
        else
        {
            id = old.Id;
            bool newer = e.At >= old.LastSeen;
            var nt = title.Length > 0 && (newer || old.Title.Length == 0) ? title : old.Title;
            var nx = text.Length > 0 && (newer || old.Text.Length == 0) ? text : old.Text;
            if (nt != old.Title || nx != old.Text)
            {
                Run("UPDATE items SET title=$t, text=$x WHERE id=$id", ("$id", id), ("$t", nt), ("$x", nx));
                Run("DELETE FROM words WHERE rowid=$id", ("$id", id));
                Run("INSERT INTO words(rowid,title,url,text) VALUES($id,$t,$u,$x)", ("$id", id), ("$t", nt), ("$u", url), ("$x", nx));
            }
            Run("UPDATE items SET last_seen=max(last_seen,$at) WHERE id=$id", ("$id", id), ("$at", e.At));
        }
        Run("INSERT OR IGNORE INTO seen VALUES($id,$at)", ("$id", id), ("$at", e.At / Hour * Hour));
        return true;
    }

    long Cutoff => DateTimeOffset.UtcNow.AddDays(-settings.RetentionDays).ToUnixTimeMilliseconds();
    static string Clip(string s, int n) => s.Length <= n ? s : s[..(char.IsHighSurrogate(s[n - 1]) ? n - 1 : n)];

    public List<Stored> Match(string fts, long from, long to, int limit)
    {
        lock (gate) return Rows("""
            SELECT i.id,i.kind,i.app,i.title,i.url,i.text,i.last_seen FROM words JOIN items i ON i.id=words.rowid
            WHERE words MATCH $q AND EXISTS(SELECT 1 FROM seen s WHERE s.item=i.id AND s.at>=$from AND s.at<$to)
            ORDER BY bm25(words,6,3,1) LIMIT $n
            """, ("$q", fts), ("$from", from / Hour * Hour), ("$to", to), ("$n", limit));
    }

    public List<Stored> Recent(long from, long to, int limit)
    {
        lock (gate) return Rows("""
            SELECT i.id,i.kind,i.app,i.title,i.url,i.text,i.last_seen FROM items i
            WHERE EXISTS(SELECT 1 FROM seen s WHERE s.item=i.id AND s.at>=$from AND s.at<$to) ORDER BY i.last_seen DESC LIMIT $n
            """, ("$from", from / Hour * Hour), ("$to", to), ("$n", limit));
    }

    public Stored? Get(long id) { lock (gate) return Rows("SELECT id,kind,app,title,url,text,last_seen FROM items WHERE id=$id", ("$id", id)).FirstOrDefault(); }
    public long Frequency(string fts) { lock (gate) return (long)Scalar("SELECT count(*) FROM words WHERE words MATCH $q", ("$q", fts))!; }
    public long Count(string? kind = null) { lock (gate) return (long)Scalar("SELECT count(*) FROM items WHERE $k='' OR kind=$k", ("$k", kind ?? ""))!; }
    public long Mark(string name) { lock (gate) return Scalar("SELECT value FROM marks WHERE name=$n", ("$n", name)) as long? ?? 0; }
    public void SetMark(string name, long value) { lock (gate) Run("INSERT INTO marks VALUES($n,$v) ON CONFLICT(name) DO UPDATE SET value=$v", ("$n", name), ("$v", value)); }

    public void Trim()
    {
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            Run("DELETE FROM seen WHERE at<$c", ("$c", Cutoff / Hour * Hour));
            Run("DELETE FROM words WHERE rowid IN (SELECT id FROM items WHERE last_seen<$c)", ("$c", Cutoff));
            Run("DELETE FROM items WHERE last_seen<$c", ("$c", Cutoff));
            tx.Commit();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            Run("DELETE FROM seen; DELETE FROM words; DELETE FROM items;");
            Run("INSERT INTO marks VALUES('floor',$v) ON CONFLICT(name) DO UPDATE SET value=$v", ("$v", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            Run("VACUUM"); Run("PRAGMA wal_checkpoint(TRUNCATE)");
        }
    }

    SqliteCommand Command(string sql, (string, object)[] args)
    {
        var c = db.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in args) c.Parameters.AddWithValue(n, v);
        return c;
    }
    void Run(string sql, params (string, object)[] args) { using var c = Command(sql, args); c.ExecuteNonQuery(); }
    object? Scalar(string sql, params (string, object)[] args) { using var c = Command(sql, args); return c.ExecuteScalar(); }
    List<Stored> Rows(string sql, params (string, object)[] args)
    {
        using var c = Command(sql, args);
        using var r = c.ExecuteReader();
        var list = new List<Stored>();
        while (r.Read()) list.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt64(6)));
        return list;
    }
    public void Dispose() { lock (gate) db.Dispose(); }
}
