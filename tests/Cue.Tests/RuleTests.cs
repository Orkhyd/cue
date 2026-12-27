using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Cue.App;
using Cue.Core;
using Xunit;

namespace Cue.Tests;

[Collection("home")]
public sealed class HomeTests : IDisposable
{
    readonly Temp t = new();
    readonly string? before = Environment.GetEnvironmentVariable("CUE_HOME");
    public HomeTests() => Environment.SetEnvironmentVariable("CUE_HOME", t.Dir);
    public void Dispose() { Environment.SetEnvironmentVariable("CUE_HOME", before); t.Dispose(); }

    [Fact]
    public void BrokenSettingsStopTheAppInsteadOfLosingTheExclusions()
    {
        const string broken = """{ "ExcludedHosts": ["client.example"] """;
        File.WriteAllText(Settings.FilePath, broken);
        Assert.ThrowsAny<System.Text.Json.JsonException>(Settings.Load);
        Assert.Equal(broken, File.ReadAllText(Settings.FilePath));
    }

    [Fact]
    public void ReadsAHistoryTheBrowserHasLockedAndLeavesNoCopy()
    {
        using (new Store(new(), t.Db)) { }
        var file = Path.Combine(t.Dir, "History");
        using var browser = new SqliteConnection($"Data Source={file};Pooling=False"); browser.Open();
        void Run(string sql) { using var c = browser.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
        Run("CREATE TABLE urls(id,url,title); CREATE TABLE visits(url,visit_time); INSERT INTO urls VALUES(1,'https://a.com/','A'); INSERT INTO visits VALUES(1,13000000000000000)");
        Run("BEGIN EXCLUSIVE");
        Assert.Single(Importers.Chromium("chrome", file, 0));
        Run("ROLLBACK");
        Assert.Empty(Directory.GetDirectories(t.Dir));
        File.WriteAllText(file + "-bad", "not a database at all, but long enough to be read as one");
        Assert.ThrowsAny<SqliteException>(() => Importers.Chromium("chrome", file + "-bad", 0));
        Assert.Empty(Directory.GetDirectories(t.Dir));
    }

    [Fact]
    public void APlainCopyLeftByAKilledAppIsClearedButNotOneInUse()
    {
        var old = Directory.CreateDirectory(Path.Combine(t.Dir, "read-old"));
        File.WriteAllText(Path.Combine(old.FullName, "copy.sqlite"), "plain");
        old.CreationTimeUtc = DateTime.UtcNow.AddMinutes(-5);
        Directory.CreateDirectory(Path.Combine(t.Dir, "read-now"));
        using var store = new Store(new(), t.Db);
        Importers.Run(store, new() { Paused = true });
        Assert.Equal(["read-now"], new DirectoryInfo(t.Dir).GetDirectories().Select(d => d.Name));
    }

    [Fact]
    public void AHalfWrittenPromptLineIsSkipped()
    {
        var file = Path.Combine(t.Dir, "history.jsonl");
        File.WriteAllText(file, """
            {"display":"first","timestamp":10}
            [1,2]
            {"display":"last","timestamp":20}
            {"display":"cut off he
            """);
        Assert.Equal(["first", "last"], Importers.Prompts("Claude Code", file, 0).Select(i => i.Text));
    }

    [Fact]
    public void TheLogTellsWhereAndNotWhat()
    {
        try { throw new InvalidOperationException("tweet about flying keys"); } catch (InvalidOperationException e) { Log.Write(e); }
        var log = File.ReadAllText(Path.Combine(t.Dir, "errors.log"));
        Assert.Contains("InvalidOperationException", log);
        Assert.Contains(nameof(TheLogTellsWhereAndNotWhat), log);
        Assert.DoesNotContain("flying", log);
    }

    [Fact]
    public void ADatabaseWithoutItsKeyIsNotReplaced()
    {
        using (new Store(new(), t.Db)) { }
        File.Delete(t.Db + ".key");
        Assert.Throws<InvalidOperationException>(() => new Store(new(), t.Db));
        Assert.False(File.Exists(t.Db + ".key"));
    }
}

public class RuleTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.Now;
    static long Ago(double hours) => Now.AddHours(-hours).ToUnixTimeMilliseconds();

    [Fact]
    public void TrimDropsOnlyWhatIsPastTheRetention()
    {
        using var t = new Temp(); var s = new Settings(); using var store = new Store(s, t.Db);
        store.AddAll([new("web", "zen", "Old zebra", "https://a.com/old", "", Ago(72)), new("web", "zen", "New zebra", "https://a.com/new", "", Ago(1))]);
        s.RetentionDays = 1;
        store.Trim();
        Assert.Equal(1, store.Count());
        Assert.Equal(1, store.Frequency("\"zebra\"*"));
    }

    [Fact]
    public void AWrongDayStillFindsItOnlyWhenTheWordsFit()
    {
        using var t = new Temp(); var s = new Settings(); using var store = new Store(s, t.Db);
        store.Add(new("web", "zen", "Ana on X: keyboard keys flying off", "https://x.com/ana/status/1", "", Ago(24 * 5)));
        Assert.NotNull(Search.Offer(store, "like that tweet i saw yesterday about flying keys", s, Now));
        Assert.Null(Search.Offer(store, "like that tweet i saw yesterday about flying gardens", s, Now));
    }

    [Theory]
    [InlineData(2026, 3, 30)]
    [InlineData(2026, 10, 26)]
    public void YesterdayRunsFromLocalMidnightToFourInTheMorningWhenTheClocksChange(int year, int month, int day)
    {
        var noon = new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Local);
        var q = QueryParser.Free("tweet hier", new(noon));
        Assert.Equal(new DateTimeOffset(DateTime.SpecifyKind(noon.Date.AddDays(-1), DateTimeKind.Local)).ToUnixTimeMilliseconds(), q.From);
        Assert.Equal(new DateTimeOffset(DateTime.SpecifyKind(noon.Date, DateTimeKind.Local)).AddHours(4).ToUnixTimeMilliseconds(), q.To);
    }

    [Theory]
    [InlineData("run it\n")]
    [InlineData("run it\r")]
    [InlineData("run\tit")]
    [InlineData("run\u001bit")]
    public void TypingRefusesControlCharacters(string text)
    {
        bool reached = false;
        Assert.Throws<ArgumentException>(() => Native.Type(text, Native.OwnKeys, () => { reached = true; return false; }));
        Assert.False(reached);
    }

    [Theory]
    [InlineData("cue.ico", 16, true)]
    [InlineData("cue.ico", 32, true)]
    [InlineData("cue-paused.ico", 16, false)]
    [InlineData("cue-paused.ico", 32, false)]
    public void TheTrayIconCanBeReadAndItsLampShowsPause(string name, int size, bool lit)
    {
        using var file = typeof(Layered).Assembly.GetManifestResourceStream(name)!;
        using var icon = new System.Drawing.Icon(file, size, size);
        using var picture = icon.ToBitmap();
        Assert.Equal(size, picture.Width);
        Assert.True(picture.GetPixel(0, 0).A < 200);
        var tile = picture.GetPixel(size * 222 / 512, size / 2);
        Assert.True(tile.A == 255 && Math.Max(tile.R, Math.Max(tile.G, tile.B)) < 60);
        var lamp = picture.GetPixel(size * 366 / 512, size / 2);
        Assert.Equal(lit, lamp.R > 200);
        Assert.InRange(lamp.R, lit ? 200 : 90, lit ? 255 : 170);
        var letter = picture.GetPixel(size * 86 / 512, size / 2);
        Assert.InRange(letter.R - letter.B, lit ? 90 : 0, lit ? 255 : 10);
    }

    [Fact]
    public void KeyInputHasTheSizeWindowsExpects() => Assert.Equal(40, Native.InputSize);

    [Theory]
    [InlineData("Inter", "Inter")]
    [InlineData("SomeAppMono", "Consolas")]
    [InlineData("Tiempos Text", "Georgia")]
    [InlineData("", "Segoe UI")]
    [InlineData("Open Sans-Serif", "Segoe UI")]
    public void AFontThisPcLacksGetsOneOfItsKind(string name, string expected) => Assert.Contains(expected, Lettering.Family(name).Source);

    [Fact]
    public void TheSizeIsMeasuredBecauseAppsLeaveOutTheirZoom()
    {
        var face = Lettering.Face("Segoe UI", 400, false);
        var wide = new FormattedText("ok now can you", System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, face, 17, Brushes.Black, 1).Width;
        Assert.Equal(17, Lettering.Fit("ok now can you", wide, face), 0.1);
        Assert.True(Lettering.Likely(4 / 3.0 * 1.2, 1));
        Assert.False(Lettering.Likely(0.1, 1));
        Assert.False(Lettering.Likely(9, 1));
    }
}
