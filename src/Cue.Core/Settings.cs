using System.Text.Json;

namespace Cue.Core;

public sealed class Settings
{
    public bool Paused { get; set; }
    public int RetentionDays { get; set; } = 90;
    public bool ImportBrowserHistory { get; set; } = true;
    public bool ImportAgentPrompts { get; set; } = true;
    public bool CapturePageText { get; set; } = true;
    public bool Replies { get; set; } = true;
    public string ReplyModel { get; set; } = "haiku";
    public double SuggestionSize { get; set; } = 1;
    public string? ClaudeConfigDir { get; set; }
    public List<string> ExcludedHosts { get; set; } = [];
    public List<string> ExcludedApps { get; set; } = ["1Password", "Bitwarden", "KeePass", "KeePassXC", "LastPass", "Dashlane", "ProtonPass"];
    public List<string> AgentApps { get; set; } = ["T3 Code", "Claude", "Codex", "ChatGPT", "Cursor", "OpenCode"];
    public List<string> AgentHosts { get; set; } = ["claude.ai", "chatgpt.com", "gemini.google.com", "t3.chat", "grok.com"];
    public List<string> TerminalApps { get; set; } = ["WindowsTerminal", "WindowsTerminalPreview"];
    public List<string> ChatApps { get; set; } = ["Discord", "Slack", "ms-teams", "WhatsApp", "WhatsApp.Root", "Signal", "Telegram", "olk", "OUTLOOK"];
    public List<string> BrowserApps { get; set; } = ["chrome", "msedge", "brave", "vivaldi", "chromium", "firefox", "zen", "librewolf"];

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static string Home => Environment.GetEnvironmentVariable("CUE_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cue");
    public static string FilePath => Path.Combine(Home, "settings.json");

    public static Settings Load()
    {
        Directory.CreateDirectory(Home);
        if (!File.Exists(FilePath)) { var s = new Settings(); s.Save(); return s; }
        return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Home);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, true);
    }

    public static bool Named(IEnumerable<string> list, string app) =>
        list.Any(a => app.Equals(a, StringComparison.OrdinalIgnoreCase) || app.StartsWith(a + " ", StringComparison.OrdinalIgnoreCase));
}
