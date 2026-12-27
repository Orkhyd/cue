using System.Text.RegularExpressions;
using Xunit;

namespace Cue.Tests;

public class InvariantTests
{
    static readonly string Root = FindRoot();

    static string FindRoot()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "Cue.sln"))) at = at.Parent;
        return at?.FullName ?? throw new InvalidOperationException("Cue.sln not found above the tests.");
    }

    static IEnumerable<(string File, string Text)> Sources() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]"))
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    static void Forbid(string pattern, string message, params string[] except)
    {
        var found = Sources().Where(s => !except.Contains(s.File) && Regex.IsMatch(s.Text, pattern)).Select(s => s.File).ToList();
        Assert.True(found.Count == 0, $"{string.Join(", ", found)}: {message}");
    }

    [Fact]
    public void DatabaseKeyIsSetWithPragma() => Forbid(@"\bPassword\s*=(?!=)[^""\n]*[,}]",
        "SqliteConnectionStringBuilder.Password writes files that cannot be opened again with this cipher. Use PRAGMA key, as in Store.");

    [Fact]
    public void OnlyRepliesLeaveThePc() => Forbid(@"\b(HttpClient|HttpWebRequest|WebClient|TcpClient|UdpClient|ClientWebSocket|System\.Net\.(Http|Sockets))\b",
        "Cue has no network code: only Claude Code, started in Replies, sends anything. Changing that is the owner's decision, with the README.");

    [Fact]
    public void WindowsNeverTakeTheKeyboard()
    {
        var bad = Sources().Where(s => Regex.IsMatch(s.Text, @"class \w+(\([^)]*\))? : (Window|Form)\b") && !s.Text.Contains("Layered.Setup(this)")).Select(s => s.File).ToList();
        Assert.True(bad.Count == 0, $"{string.Join(", ", bad)}: call Layered.Setup(this) in the constructor, or the window takes the focus from the app the user types in.");
        var setup = Body("Layered.cs", "public static void Setup(");
        Assert.True(setup.Contains("ShowActivated = false") && setup.Contains("| 0x08000000 | 0x80 | 0x20 |"), "Layered.Setup: keep no-activate, tool window and click-through.");
    }

    [Fact]
    public void EnterIsSentFromOnePlace()
    {
        var places = Sources().Where(s => s.File != "SelfCheck.cs").SelectMany(s => Regex.Matches(s.Text, @"Press\((KeyGate\.Enter|0x0D|13)\b").Select(_ => s.File)).ToList();
        Assert.True(places is ["Assistant.cs"], $"Enter sends a message to other people. Send it only from Assistant.Insert, after Arrived. Found in: {string.Join(", ", places)}.");
    }

    [Fact]
    public void TheLogHoldsNoContent()
    {
        var watcher = Sources().Single(s => s.File == "Watcher.cs").Text;
        var log = watcher[watcher.IndexOf("static class Log", StringComparison.Ordinal)..];
        Assert.False(log.Contains(".Message") || log.Contains("{e}"), "Log: a message can hold a title, an address or text. Write the type and the stack only.");
        Forbid(@"errors\.log""\)", "write errors through Log, which leaves out content.", "Watcher.cs");
    }

    [Theory]
    [InlineData("a.cs", "var x = 1; // why", true)]
    [InlineData("a.cs", "/// <summary>", true)]
    [InlineData("a.cs", "/* why */", true)]
    [InlineData("a.cs", "var u = \"https://a.com\";", false)]
    [InlineData("a.cs", "#pragma warning disable CS0618", false)]
    [InlineData("a.ps1", "# why", true)]
    [InlineData("a.ps1", "$x = 1 # why", true)]
    [InlineData("a.ps1", "$x = '#fff'", false)]
    public void KnowsAComment(string file, string line, bool expected) => Assert.Equal(expected, IsComment(file, line));

    static bool IsComment(string file, string line)
    {
        var code = Regex.Replace(line, @"@?""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'", "");
        return file.EndsWith(".ps1") ? Regex.IsMatch(code, @"(^|\s)#(?!requires)|<#") : Regex.IsMatch(code, @"//|/\*");
    }

    [Fact]
    public void NoFileHoldsAComment()
    {
        var found = Directory.EnumerateFiles(Root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".ps1"))
            .Where(f => !Regex.IsMatch(Path.GetRelativePath(Root, f), @"(^|[\\/])(bin|obj|dist|\.git)[\\/]"))
            .SelectMany(f => File.ReadLines(f).Where(l => !l.Contains("[InlineData(") && IsComment(f, l)).Select(l => $"{Path.GetRelativePath(Root, f)}: {l.Trim()}"))
            .ToList();
        Assert.True(found.Count == 0, "Remove the comment. If the rule matters, make it a test here or in RuleTests.\n" + string.Join("\n", found.Take(15)));
    }

    static string Source(string file) => Sources().Single(s => s.File == file).Text;

    static string Body(string file, string signature)
    {
        var text = Source(file);
        int start = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{file}: '{signature}' is gone. Point this rule at the code that does its job now.");
        int at = text.IndexOf('{', start), depth = 0;
        for (int i = at; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[at..(i + 1)];
        }
        throw new InvalidOperationException($"{file}: '{signature}' has no end.");
    }

    static void InOrder(string body, string message, params string[] steps)
    {
        int at = 0;
        foreach (var step in steps)
        {
            int next = body.IndexOf(step, at, StringComparison.Ordinal);
            Assert.True(next >= 0, $"'{step}' is missing or too early. {message}");
            at = next + step.Length;
        }
    }

    [Fact]
    public void ACompletionIsTypedAndSentInThisOrder() => InOrder(Body("Assistant.cs", "void Insert(bool send)"),
        "Insert: check that the draft is unchanged, cover the box so the text does not come in pieces, type, wait until all of it is there, wait again in a terminal (Claude Code takes a fast Enter for part of a paste), check the window, then Enter. The cover goes away in finally.",
        "Typed(box) != p.Draft", "overlay.Cover(", "Native.Type(", "Arrived(p.Window, p.Draft + addition)", "if (!all)", "if (box.Terminal) Thread.Sleep(", "GetForegroundWindow() == p.Window", "Press(KeyGate.Enter", "finally", "overlay.Finish");

    [Theory]
    [InlineData("unsafe nint OnKey(")]
    [InlineData("nint OnMouse(")]
    [InlineData("void Drop()")]
    [InlineData("void Withdraw()")]
    [InlineData("void Touched()")]
    public void TheKeyThreadNeverWaits(string method)
    {
        var direct = Regex.Replace(Body("Assistant.cs", method), @"\b(Do|Ui)\((?>[^()]+|\((?<d>)|\)(?<-d>))*(?(d)(?!))\)", "");
        Assert.False(Regex.IsMatch(direct, @"\b(screen|store|Search|Thread)\.|\.(Invoke|Wait|Result|Join)\b|\block\b"),
            $"{method}: Windows drops a hook that answers slowly, and then no key works. Hand the work over with Do or Ui.");
    }

    [Fact]
    public void WhatWindowsHoldsIsKeptInAField()
    {
        var bad = Sources().SelectMany(s => Regex.Matches(s.Text, @"= Native\.SetWindowsHookExW\(\d+, (\w+)").Where(m => !Regex.IsMatch(s.Text, $@"readonly Native\.HookProc [^;]*\b{m.Groups[1].Value}\b")).Select(m => $"{s.File}: {m.Groups[1].Value}")).ToList();
        Assert.True(bad.Count == 0, $"{string.Join(", ", bad)}: keep the hook callback in a readonly field, or it is collected while Windows still calls it.");
        Forbid(@"\b(var|Mutex\??) \w+ = new Mutex\(", "keep the mutex in a static field, or it is collected and a second Cue can start.");
    }

    [Fact]
    public void OwnKeysAreMarked()
    {
        var bad = Sources().Where(s => s.File is not ("SelfCheck.cs" or "Native.cs")).SelectMany(s => s.Text.Split('\n').Where(l => Regex.IsMatch(l, @"Native\.(Press|Type)\(") && Regex.Matches(l, @"Native\.(Press|Type)\(").Count != Regex.Matches(l, @"Native\.OwnKeys").Count).Select(l => $"{s.File}: {l.Trim()}")).ToList();
        Assert.True(bad.Count == 0, $"Pass Native.OwnKeys, or the hook takes Cue's own keys for the user's:\n{string.Join("\n", bad)}");
    }

    [Fact]
    public void ClaudeOnlyWritesText()
    {
        var write = Body("Replies.cs", "public static async Task<string> Write(");
        foreach (var part in new[] { "\"--tools\", \"\"", "\"--strict-mcp-config\"", "\"--safe-mode\"", "\"--no-session-persistence\"" })
            Assert.True(write.Contains(part), $"Replies.Write: {part} is missing. The screen holds text from other people, so Claude gets no tools, no settings and no saved session.");
        Assert.True(write.Contains("{Privacy.Scrub(title)}") && write.Contains("{Privacy.Scrub(conversation)}"), "Replies.Write: scrub the title and the screen before they are sent.");
    }

    [Fact]
    public void PasswordsAndPrivateWindowsAreNotRead()
    {
        InOrder(Body("Screen.cs", "public Focus? Focused()"), "Focused: return null for an excluded app and for a password box before any text is read.", "ExcludedApps", "IsPassword) return null", "Read(e");
        Assert.True(Regex.IsMatch(Body("Screen.cs", "public bool Private(nint window)"), @"when \(Gone\(x\)\) \{ return true; \}"), "Private: when a window cannot be read, answer true, so that nothing is kept.");
        InOrder(Body("Watcher.cs", "public Item? Capture("), "Capture: check that the window is not private before it is read.", "screen.Private(window)) return null", "screen.Read(window");
    }

    [Fact]
    public void AgentsCannotChangeTheHistory() => Assert.False(Regex.IsMatch(Source("McpServer.cs"), @"\bstore\.(Add|AddAll|Clear|Trim|SetMark)\b"),
        "McpServer: an agent may look things up and change nothing.");

    [Fact]
    public void TheGreyTextIsPlacedAsMeasured()
    {
        Assert.True(Regex.IsMatch(Body("Layered.cs", "public static void Put("), @"i < 2; i\+\+\) SetWindowPos"), "Layered.Put: place the window twice. The first move can change its scale, and with it its size.");
        Assert.True(Regex.Matches(Source("Ghost.cs"), "WordEllipsis").Count == 1 && Regex.IsMatch(Source("Ghost.cs"), @"if \(height > line \* MostLines[^\n]*WordEllipsis"), "Ghost: trim only text that is too long. With trimming always on, WPF drops lines that would fit.");
    }
}
