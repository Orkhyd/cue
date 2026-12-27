using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Cue.Core;
using Xunit;

namespace Cue.Tests;

static class OwnHome
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    public static void Set() => Environment.SetEnvironmentVariable("CUE_HOME", Path.Combine(Path.GetTempPath(), "cue-tests"));
}

public sealed class Temp : IDisposable
{
    public readonly string Dir = Directory.CreateTempSubdirectory("cue-test").FullName;
    public string Db => Path.Combine(Dir, "m.sqlite");
    public void Dispose()
    {
        GC.Collect(); GC.WaitForPendingFinalizers();
        Directory.Delete(Dir, true);
    }
}

public class PrivacyTests
{
    readonly Settings s = new() { ExcludedHosts = ["client.example"] };

    [Theory]
    [InlineData("key sk-ant-abcdefghijklmnop123 end", "sk-ant")]
    [InlineData("mot de passe : Tulipe88!", "Tulipe88")]
    [InlineData("password is hunter2000", "hunter2000")]
    [InlineData("Authorization: Bearer abc.def.ghi123", "abc.def")]
    [InlineData("Server=x;Password=Zebra42x;", "Zebra42x")]
    [InlineData("postgres://bob:s3cretpw@host/db", "s3cretpw")]
    [InlineData("Votre code est 482 913", "913")]
    [InlineData("card 4111 1111 1111 1111 ok", "1111")]
    [InlineData("IBAN FR76 3000 6000 0112 3456 7890 189", "3456")]
    [InlineData("AccountKey=abcd1234efgh5678==", "abcd1234")]
    public void Hides(string text, string secret) => Assert.DoesNotContain(secret, Privacy.Scrub(text));

    [Theory]
    [InlineData("The flying keys animation, 2026-12-25 at 10:45")]
    [InlineData("Order 4111 1111 1111 1112 is not a card")]
    [InlineData("How tokenizers work in SQLite FTS5")]
    public void Keeps(string text) => Assert.Equal(text, Privacy.Scrub(text));

    [Theory]
    [InlineData("https://a.com/p?utm_source=x&id=3&token=abc#part", "https://a.com/p?id=3")]
    [InlineData("https://bob:pw@a.com/p", "https://a.com/p")]
    [InlineData("https://a.com/reset-password/abc", null)]
    [InlineData("https://a.com/password/reset", null)]
    [InlineData("https://www.paypal.com/activity", null)]
    [InlineData("https://notpaypal.com/x", "https://notpaypal.com/x")]
    [InlineData("https://x.client.example/a", null)]
    [InlineData("file:///C:/a.txt", null)]
    [InlineData("about:blank", null)]
    public void Cleans(string url, string? expected) => Assert.Equal(expected, Privacy.CleanUrl(url, s));

    [Theory]
    [InlineData("Page — Navigation privée de Zen")]
    [InlineData("Page - Google Chrome (Incognito)")]
    [InlineData("Page — Mozilla Firefox Private Browsing")]
    public void PrivateWindows(string title) => Assert.True(Privacy.IsPrivateWindow(title));
}

public class QueryTests
{
    static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 26, 15, 0, 0, DateTimeKind.Local));

    [Theory]
    [InlineData("make it move like that tweet i saw yesterday about the flying keys", Source.Tweet, "flying key")]
    [InlineData("fais comme le tweet que j'ai vu hier sur les touches volantes", Source.Tweet, "touche volante")]
    [InlineData("Utilise l’article que j’ai lu la semaine dernière sur sqlite", Source.Any, "sqlite")]
    [InlineData("reprends la vidéo de lundi sur blender", Source.Video, "blender")]
    [InlineData("use the PR i opened 2 days ago about retention", Source.Code, "retention")]
    [InlineData("I saw something about vector databases", Source.Any, "vector database")]
    public void Finds(string draft, Source source, string terms)
    {
        var q = QueryParser.Reference(draft, Now);
        Assert.NotNull(q);
        Assert.Equal(source, q.Source);
        Assert.Equal(terms, string.Join(' ', q.Terms));
    }

    [Theory]
    [InlineData("fix the failing test in the parser")]
    [InlineData("add a button to this page")]
    [InlineData("corrige la page de connexion")]
    [InlineData("rename the project")]
    [InlineData("like that tweet i saw about keys → Flying keys: https://x.com/a ")]
    [InlineData("that thing")]
    [InlineData("")]
    public void StaysSilent(string draft) => Assert.Null(QueryParser.Reference(draft, Now));

    [Fact]
    public void Times()
    {
        long At(int day, int hour) => new DateTimeOffset(new DateTime(2026, 12, day, hour, 0, 0, DateTimeKind.Local)).ToUnixTimeMilliseconds();
        void Within(string text, long inside, long outside)
        {
            var q = QueryParser.Free(text, Now);
            Assert.True(q.From <= inside && inside < q.To, text);
            Assert.False(q.From <= outside && outside < q.To, text);
        }
        Within("tweet hier", At(25, 10), At(26, 10));
        Within("avant-hier", At(24, 10), At(25, 10));
        Within("this morning", At(26, 9), At(25, 23));
        Within("il y a 3 jours", At(23, 12), At(26, 12));
        Within("lundi", At(21, 12), At(23, 12));
        Within("last week", At(18, 12), At(22, 12));
    }
}

[Collection("home")]
public class StoreTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.Now;
    static long Ago(double hours) => Now.AddHours(-hours).ToUnixTimeMilliseconds();
    static readonly double Yesterday = (Now.LocalDateTime - Now.LocalDateTime.Date.AddHours(-12)).TotalHours;

    static Store Filled(Temp t, Settings s)
    {
        var store = new Store(s, t.Db);
        store.AddAll([
            new("web", "zen", "Ana on X: \"keyboard keys flying off\"", "https://x.com/ana/status/1", "The flying keys animation, made in Blender", Ago(Yesterday)),
            new("web", "zen", "Flying lessons near you", "https://fly.example/lessons", "Learn flying", Ago(1)),
            new("web", "zen", "Écrire un moteur SQLite", "https://blog.example/sqlite", "Les pages et les index B-tree", Ago(30)),
            new("web", "zen", "flying keys tweet - Google Search", "https://www.google.com/search?q=flying+keys", "", Ago(Yesterday)),
            new("prompt", "Claude Code", "shop", "", "refactor the retention job so it runs nightly", Ago(50)),
        ]);
        return store;
    }

    [Fact]
    public void OffersTheTweetAndNotItsLookalikes()
    {
        using var t = new Temp(); var s = new Settings(); using var store = Filled(t, s);
        string? Url(string d) => Search.Offer(store, d, s, Now)?.Item.Url;
        Assert.Equal("https://x.com/ana/status/1", Url("make it move like that tweet i saw yesterday about the flying keys"));
        Assert.Equal("https://x.com/ana/status/1", Url("the page i saw yesterday about flying keys"));
        Assert.Equal("https://blog.example/sqlite", Url("utilise l'article que j'ai lu sur le moteur sqlite"));
        Assert.Null(Url("like that tweet i saw about quantum gardening"));
        Assert.Null(Url("like that tweet i saw about sqlite"));
        Assert.Contains("retention job", Search.Offer(store, "do it like that prompt i wrote about retention", s, Now)!.Item.Text);
    }

    [Fact]
    public void ARepoMeansItsFrontPage()
    {
        using var t = new Temp(); var s = new Settings(); using var store = new Store(s, t.Db);
        store.AddAll([
            new("web", "zen", "Forks · ana/flying-keys", "https://github.com/ana/flying-keys/forks", "", Ago(1)),
            new("web", "zen", "Issues · ana/flying-keys", "https://github.com/ana/flying-keys/issues", "", Ago(1)),
            new("web", "zen", "Stars · bob/flying-keys-lite", "https://github.com/bob/flying-keys-lite/stargazers", "", Ago(2)),
            new("web", "zen", "Search flying keys", "https://github.com/search/advanced", "", Ago(3)),
            new("web", "zen", "Keyboard docs", "https://docs.example/keyboard", "", Ago(9)),
            new("web", "zen", "Keyboard docs: install", "https://docs.example/keyboard/install", "", Ago(1)),
        ]);
        var hits = Search.Offers(store, "like that repo i saw about flying keys", s, Now);
        Assert.Equal(["https://github.com/ana/flying-keys", "https://github.com/bob/flying-keys-lite", "https://github.com/search/advanced"], hits.Select(h => h.Item.Url));
        Assert.Equal("ana/flying-keys", hits[0].Item.Title);
        store.Add(new("web", "zen", "GitHub - ana/flying-keys: Keys that fly", "https://github.com/ana/flying-keys", "", Ago(20)));
        Assert.Equal("GitHub - ana/flying-keys: Keys that fly", Search.Offer(store, "like that repo i saw about flying keys", s, Now)!.Item.Title);
        Assert.Contains("/issues", Search.Offer(store, "that issue i saw about flying keys issues", s, Now)!.Item.Url);
        Assert.Equal("https://docs.example/keyboard", Search.Offer(store, "that site i saw about keyboard docs", s, Now)!.Item.Url);
        Assert.Equal("https://docs.example/keyboard/install", Search.Offer(store, "that page i saw about keyboard install", s, Now)!.Item.Url);
    }

    [Fact]
    public void FileIsEncrypted()
    {
        using var t = new Temp();
        using (Filled(t, new())) { }
        var bytes = Encoding.Latin1.GetString(File.ReadAllBytes(t.Db));
        Assert.DoesNotContain("SQLite format 3", bytes);
        Assert.DoesNotContain("flying", bytes);
        using var again = new Store(new(), t.Db);
        Assert.Equal(5, again.Count());
        Assert.ThrowsAny<SqliteException>(() => ReadWithoutKey(t.Db));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void ReadWithoutKey(string file)
    {
        using var plain = new SqliteConnection($"Data Source={file};Pooling=False");
        plain.Open(); using var c = plain.CreateCommand(); c.CommandText = "select count(*) from items"; c.ExecuteScalar();
    }

    [Fact]
    public void RevisitKeepsPageTextAndEarlierDay()
    {
        using var t = new Temp(); var s = new Settings(); using var store = Filled(t, s);
        Assert.True(store.Add(new("web", "zen", "Ana on X", "https://x.com/ana/status/1?utm_source=a", "", Ago(0))));
        var hit = Search.Offer(store, "that tweet i saw yesterday about flying keys", s, Now)!;
        Assert.Contains("Blender", hit.Item.Text);
        Assert.Equal(5, store.Count());
    }

    [Fact]
    public void RefusesWhatIsExcluded()
    {
        using var t = new Temp(); var s = new Settings { ExcludedHosts = ["a.com"], ExcludedApps = ["Vault"] }; using var store = new Store(s, t.Db);
        Assert.False(store.Add(new("web", "zen", "x", "https://b.a.com/", "", Ago(0))));
        Assert.False(store.Add(new("app", "Vault", "x", "", "", Ago(0))));
        Assert.False(store.Add(new("web", "zen", "old", "https://b.com/", "", Ago(24 * 100))));
        s.Paused = true;
        Assert.False(store.Add(new("web", "zen", "x", "https://b.com/", "", Ago(0))));
        Assert.Equal(0, store.Count());
    }

    [Fact]
    public void ClearForgetsAll()
    {
        using var t = new Temp(); using var store = Filled(t, new());
        store.Clear();
        Assert.Equal(0, store.Count());
        Assert.Equal(0, store.Frequency("\"flying\"*"));
        Assert.True(store.Mark("floor") > Ago(0.1));
    }

    [Fact]
    public void InsertionCannotSendOrOpenMenus()
    {
        var text = Search.Insertion(new(1, "web", "zen", "@file\r\n/clear\u2028now \"x\"\u0007", "https://a.com/", "", 0));
        Assert.Equal(" → file clear now 'x': https://a.com/ ", text);
    }

    [Fact]
    public void ReadsBrowserHistories()
    {
        using var t = new Temp();
        string Make(string name, string sql)
        {
            var f = Path.Combine(t.Dir, name);
            using var db = new SqliteConnection($"Data Source={f};Pooling=False"); db.Open();
            using var c = db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); return f;
        }
        long ms = Ago(2);
        using (new Store(new(), t.Db)) { }
        var chrome = Make("History", $"CREATE TABLE urls(id,url,title); CREATE TABLE visits(url,visit_time); INSERT INTO urls VALUES(1,'https://a.com/','A'); INSERT INTO visits VALUES(1,{(ms + 11644473600000) * 1000 + 7})");
        var zen = Make("places.sqlite", $"CREATE TABLE moz_places(id,url,title,description); CREATE TABLE moz_historyvisits(place_id,visit_date,visit_type); INSERT INTO moz_places VALUES(1,'https://b.com/','B',NULL); INSERT INTO moz_historyvisits VALUES(1,{ms * 1000 + 7},1)");
        Assert.Equal(ms, Assert.Single(Importers.Chromium("chrome", chrome, 0)).At);
        Assert.Empty(Importers.Chromium("chrome", chrome, ms));
        Assert.Equal(ms, Assert.Single(Importers.Firefox("zen", zen, 0)).At);
        Assert.Empty(Importers.Firefox("zen", zen, ms));
    }

    [Fact]
    public void McpAnswers()
    {
        using var t = new Temp(); var s = new Settings(); using var store = Filled(t, s);
        var mcp = new McpServer(store, s);
        JsonObject? Ask(string method, string p = "{}") => mcp.Handle($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}","params":{{p}}}""");
        Assert.Equal("2025-06-18", (string?)Ask("initialize", """{"protocolVersion":"2025-06-18"}""")!["result"]!["protocolVersion"]);
        Assert.Equal(3, Ask("tools/list")!["result"]!["tools"]!.AsArray().Count);
        var text = (string?)Ask("tools/call", """{"name":"search_history","arguments":{"query":"flying keys tweet"}}""")!["result"]!["content"]![0]!["text"];
        Assert.Contains("https://x.com/ana/status/1", text);
        Assert.Null(mcp.Handle("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        Assert.NotNull(mcp.Handle("not json")!["error"]);
        Assert.NotNull(Ask("nope")!["error"]);
    }
}

public class PromptTests
{
    [Theory]
    [InlineData("ok now can you", "can you check the tests", " check the tests")]
    [InlineData("ok now can you ", "can you check the tests", "check the tests")]
    [InlineData("ok now can you", "OK now can you check the tests", " check the tests")]
    [InlineData("ok now can you", "check the tests", " check the tests")]
    [InlineData("fix the", "then run it", " then run it")]
    [InlineData("mak", "make it blue", "e it blue")]
    [InlineData("yes", ", thursday works", ", thursday works")]
    [InlineData("", "run the\ntests", "run the tests")]
    [InlineData("can you", "can you", "")]
    public void ContinuesTheDraft(string draft, string answer, string typed) => Assert.Equal(typed, PromptText.Continuation(draft, answer));

    [Fact]
    public void ReadsClaudeCode() => Assert.Equal("make it like that tweet about flying keys", PromptText.FromTerminal("""
        ❯ earlier prompt
        ● done
        ────────────────────
        ❯ make it like that tweet
          about flying keys
        ────────────────────
          ? for shortcuts
        """));
    [Fact]
    public void ReadsCodex() => Assert.Equal("that tweet about keys", PromptText.FromTerminal("› that tweet about keys\n\n  gpt-5 · 90% left"));
    [Theory]
    [InlineData("❯", "", "")]
    [InlineData("›", " Ask Codex to do anything", "")]
    [InlineData("›", " Ask Codex to do anything else", "Ask Codex to do anything else")]
    [InlineData("❯", " make it like that tweet and then keep going\n  on to the next line, please", "make it like that tweet and then keep going on to the next line, please")]
    [InlineData("›", " make it like that tweet and then keep going\n  on to the next line, please", "make it like that tweet and then keep going on to the next line, please")]
    public void ReadsAPromptBetweenTwoRules(string marker, string typed, string draft)
    {
        var rule = new string('─', 110);
        var screen = $"  earlier text\n\n{rule}\n{marker}{typed}\n{rule}\n  ~\\work\n  ? for shortcuts";
        Assert.Equal(draft, PromptText.FromTerminal(string.Join('\n', screen.Split('\n').Select(l => l.PadRight(110)))));
    }
    [Fact]
    public void IgnoresPowerShell() => Assert.Null(PromptText.FromTerminal("Windows PowerShell 5.1\n\nPS C:\\Users\\me> that tweet i saw"));
    [Fact]
    public void IgnoresAShell() => Assert.Null(PromptText.FromTerminal("❯ git status\nnothing to commit\n❯ that tweet i saw"));
}

public class KeyTests
{
    const int A = 0x41;
    static KeyGate Live() => new() { Offer = true };

    [Fact]
    public void DoubleTabAccepts()
    {
        var g = Live();
        Assert.Equal(KeyAction.Swallow, g.Key(KeyGate.Tab, true, false, 0));
        Assert.Equal(KeyAction.Swallow, g.Key(KeyGate.Tab, false, false, 50));
        Assert.Equal(KeyAction.Accept, g.Key(KeyGate.Tab, true, false, 200));
        Assert.Equal(KeyAction.Swallow, g.Key(KeyGate.Tab, false, false, 250));
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Tab, true, false, 300));
    }
    [Fact]
    public void SingleTabComesBack()
    {
        var g = Live();
        g.Key(KeyGate.Tab, true, false, 0); g.Key(KeyGate.Tab, false, false, 50);
        Assert.False(g.Expired(300)); Assert.True(g.Expired(500)); Assert.False(g.Expired(900));
        g = Live(); g.Key(KeyGate.Tab, true, false, 0); g.Key(KeyGate.Tab, false, false, 50);
        Assert.Equal(KeyAction.ReplayTabThenKey, g.Key(A, true, false, 100));
    }
    [Fact]
    public void HoldingTabIsNotTwoTabs()
    {
        var g = Live(); g.Key(KeyGate.Tab, true, false, 0);
        Assert.Equal(KeyAction.Swallow, g.Key(KeyGate.Tab, true, false, 100));
    }
    [Fact]
    public void WithoutAnOfferTabIsUntouched()
    {
        var g = new KeyGate();
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Tab, true, false, 0)); Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Tab, false, false, 10));
        g = Live(); Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Tab, true, true, 0));
    }
    [Theory]
    [InlineData(KeyGate.Tab)]
    [InlineData(KeyGate.Esc)]
    [InlineData(KeyGate.Enter)]
    public void AKeyTheAppSawGoDownAlsoComesUpThere(int key)
    {
        var g = new KeyGate();
        Assert.Equal(KeyAction.Pass, g.Key(key, true, false, 0));
        g.Completion = true; g.Offer = true;
        Assert.Equal(KeyAction.Pass, g.Key(key, true, false, 500));
        Assert.True(g.Offer);
        Assert.Equal(KeyAction.Pass, g.Key(key, false, false, 530));
    }
    [Fact]
    public void ArrowsChooseOnlyBetweenSeveral()
    {
        var g = Live();
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Down, true, false, 0));
        g.Choices = 3;
        Assert.Equal(KeyAction.Next, g.Key(KeyGate.Down, true, false, 0)); Assert.Equal(KeyAction.Previous, g.Key(KeyGate.Up, true, false, 10));
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Down, true, true, 20)); Assert.True(g.Offer);
        g.Offer = false;
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Down, true, false, 30));
    }
    [Fact]
    public void EscDropsWithoutReachingTheApp()
    {
        foreach (var g in new[] { Live(), new KeyGate { Busy = true } })
        {
            Assert.Equal(KeyAction.Dismiss, g.Key(KeyGate.Esc, true, false, 0));
            Assert.Equal(KeyAction.Swallow, g.Key(KeyGate.Esc, true, false, 30));
            Assert.Equal(KeyAction.Swallow, g.Key(KeyGate.Esc, false, false, 60));
            Assert.False(g.Offer); Assert.False(g.Busy);
            Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Esc, true, false, 90)); Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Esc, false, false, 95));
        }
    }
    [Fact]
    public void RightCtrlAsksAgainAndTabIsFreeWhileWriting()
    {
        var g = Live();
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.RightCtrl, true, false, 0)); Assert.Equal(KeyAction.Reply, g.Key(KeyGate.RightCtrl, false, false, 90));
        Assert.Equal(KeyAction.Pass, new KeyGate { Busy = true }.Key(KeyGate.Tab, true, false, 0));
    }
    [Fact]
    public void EnterSendsOnlyACompletion()
    {
        var g = Live();
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Enter, true, false, 0));
        g = Live(); g.Completion = true;
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Enter, true, true, 0)); g.Key(KeyGate.Enter, false, true, 5);
        Assert.Equal(KeyAction.AcceptAndSend, g.Key(KeyGate.Enter, true, false, 10));
        Assert.Equal(KeyAction.Swallow, g.Key(KeyGate.Enter, true, false, 40));
        Assert.Equal(KeyAction.Swallow, g.Key(KeyGate.Enter, false, false, 60));
        Assert.Equal(KeyAction.Pass, g.Key(KeyGate.Enter, true, false, 90));
    }
    [Fact]
    public void RightCtrlTap()
    {
        var g = new KeyGate();
        g.Key(KeyGate.RightCtrl, true, false, 0); Assert.Equal(KeyAction.Reply, g.Key(KeyGate.RightCtrl, false, false, 100));
        g.Key(KeyGate.RightCtrl, true, false, 200); g.Key(A, true, true, 250); Assert.Equal(KeyAction.Pass, g.Key(KeyGate.RightCtrl, false, false, 300));
        g.Key(KeyGate.RightCtrl, true, false, 400); Assert.Equal(KeyAction.Pass, g.Key(KeyGate.RightCtrl, false, false, 1400));
    }
}
