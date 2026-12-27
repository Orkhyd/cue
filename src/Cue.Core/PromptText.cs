using System.Text.RegularExpressions;

namespace Cue.Core;

public static partial class PromptText
{
    const string CodexHint = "Ask Codex to do anything";

    [GeneratedRegex(@"^[\s│|]*([❯›>])(?:[\s\u00A0](.*))?$")]
    private static partial Regex Marker();
    [GeneratedRegex(@"^\s*[─━╌╰└╭┌]{3,}")]
    private static partial Regex Rule();

    public static string? FromTerminal(string screen)
    {
        var lines = screen.Replace("\r", "").Split('\n');
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            var m = Marker().Match(lines[i]);
            if (!m.Success) continue;
            var body = new List<string> { Clean(m.Groups[2].Value) };
            bool ruled = false;
            for (int j = i + 1; j < lines.Length; j++)
            {
                if (Rule().IsMatch(lines[j])) { ruled = true; break; }
                if (m.Groups[1].Value == "›" && string.IsNullOrWhiteSpace(lines[j])) break;
                body.Add(Clean(lines[j]));
            }
            if (!ruled && m.Groups[1].Value != "›") return null;
            var draft = string.Join(' ', body.Where(b => b.Length > 0));
            return draft == CodexHint ? "" : draft;
        }
        return null;
    }
    static string Clean(string s) => s.Trim().Trim('│', '|').Trim();

    public static string Continuation(string draft, string answer)
    {
        var text = Search.OneLine(answer);
        var before = Search.OneLine(draft);
        if (text.Length == 0 || before.Length == 0) return text;
        for (int at = 0; at >= 0; at = before.IndexOf(' ', at) is var space and >= 0 ? space + 1 : -1)
        {
            var end = before[at..];
            if (!text.StartsWith(end, StringComparison.OrdinalIgnoreCase)) continue;
            if (at > 0 && text.Length > end.Length && char.IsLetterOrDigit(text[end.Length])) continue;
            var rest = text[end.Length..];
            if (rest.Length > 0 && char.IsLetterOrDigit(rest[0]) && !char.IsWhiteSpace(draft[^1])) return rest;
            text = rest.TrimStart();
            break;
        }
        if (text.Length == 0) return text;
        return char.IsWhiteSpace(draft[^1]) || text[0] is ',' or '.' or '!' or '?' or ')' ? text : " " + text;
    }
}
