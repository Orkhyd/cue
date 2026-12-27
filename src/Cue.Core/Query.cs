using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Core;

public enum Source { Any, Tweet, Video, Mail, Code, Message, Prompt, Repo, Site }
public sealed record Query(string[] Terms, Source Source, long From, long To, bool Timed);

public static partial class QueryParser
{
    static readonly Dictionary<string, Source> Nouns = new()
    {
        ["tweet"] = Source.Tweet,
        ["tweets"] = Source.Tweet,
        ["video"] = Source.Video,
        ["clip"] = Source.Video,
        ["short"] = Source.Video,
        ["mail"] = Source.Mail,
        ["email"] = Source.Mail,
        ["courriel"] = Source.Mail,
        ["pr"] = Source.Code,
        ["issue"] = Source.Code,
        ["repo"] = Source.Repo,
        ["depot"] = Source.Repo,
        ["repository"] = Source.Repo,
        ["commit"] = Source.Code,
        ["ticket"] = Source.Any,
        ["message"] = Source.Message,
        ["conversation"] = Source.Message,
        ["discussion"] = Source.Message,
        ["prompt"] = Source.Prompt,
        ["post"] = Source.Any,
        ["article"] = Source.Any,
        ["page"] = Source.Any,
        ["site"] = Source.Site,
        ["website"] = Source.Site,
        ["blog"] = Source.Any,
        ["doc"] = Source.Any,
        ["docs"] = Source.Any,
        ["documentation"] = Source.Any,
        ["guide"] = Source.Any,
        ["tutorial"] = Source.Any,
        ["tuto"] = Source.Any,
        ["thread"] = Source.Any,
        ["link"] = Source.Any,
        ["lien"] = Source.Any,
        ["tab"] = Source.Any,
        ["onglet"] = Source.Any,
        ["library"] = Source.Site,
        ["librairie"] = Source.Site,
        ["outil"] = Source.Site,
        ["tool"] = Source.Site,
        ["projet"] = Source.Site,
        ["project"] = Source.Site,
        ["thing"] = Source.Any,
        ["truc"] = Source.Any,
        ["one"] = Source.Any,
    };
    static readonly HashSet<string> Filler = [.. """
        a an the that this those these it its i you we he she they my your our me us them and or but so if as at in on of to from for with into by about like is are was were be been
        do did does done have has had can could would should will just also then than there here some any one thing stuff something make use using add put get go give show find look looking
        looked saw seen see read reading watched watch opened open visited found came across remember last earlier ago recently recent previous day days hour hours week weeks month months morning
        night evening afternoon when where what which who how please same similar few minutes minute yesterday today sent wrote said talking talked was
        le la les l un une des du de d ce cet cette ces c est et ou mais donc que qu qui quoi dont où ou je j tu il elle on nous vous ils elles me m te se s mon ma mes ton ta tes son sa ses notre nos
        votre vos au aux en dans sur sous par pour avec sans comme ai as avons avez ont avais avait suis sont etait etais ete vu lu regarde ouvert trouve visite consulte parle parlait parlant
        propos fais fait faire utilise mets ajoute regarder voir y a hier avant matin soir aujourd hui semaine derniere dernier passee passe jour jours heure heures mois minutes tout a l heure truc
        monday tuesday wednesday thursday friday saturday sunday lundi mardi mercredi jeudi vendredi samedi dimanche
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    [GeneratedRegex(@"\b(?:i|we)(?:'ve| have| had)?(?: just| also)? (?:saw|seen|read|watched|opened|visited|found|was reading|was looking at|was watching|looked at|came across|sent|wrote|got)\b|\bi was on\b|\b(?:j'ai|j'avais|on a|on avait|nous avons)(?: deja| bien| aussi)? (?:vue?s?|lue?s?|regardee?s?|ouverte?s?|trouvee?s?|visitee?s?|consultee?s?|envoyee?s?|ecrite?s?|recue?s?)\b|\bje (?:lisais|regardais|consultais)\b")]
    private static partial Regex Seen();
    [GeneratedRegex(@"\b(?:(?:(that)|this|the|a|an|my|ce|cet|cette|le|la|un|une|mon|ma) |l')(?:[\w'-]+ ){0,3}?(NOUNS)\b(?<noun>)")]
    private static partial Regex PhraseShape();
    static readonly Regex Phrase = new(PhraseShape().ToString().Replace("NOUNS", string.Join('|', Nouns.Keys)).Replace("(?<noun>)", ""), RegexOptions.Compiled);
    [GeneratedRegex(@"[.!?](?=\s)|\n|, |; | but | mais | and then | et ensuite | puis ")]
    private static partial Regex Cut();
    [GeneratedRegex(@"[\p{L}\p{N}_]+")]
    private static partial Regex Word();
    [GeneratedRegex(@"\b(?:(\d{1,3}|an?|un|une|two|deux|three|trois|a few|quelques) (minute|hour|heure|day|jour|week|semaine|month|mois)s? ago|il y a (\d{1,3}|une?|deux|trois|quelques) (minute|heure|jour|semaine|mois)s?)\b")]
    private static partial Regex Ago();

    static readonly string[] Weekdays = ["sunday|dimanche", "monday|lundi", "tuesday|mardi", "wednesday|mercredi", "thursday|jeudi", "friday|vendredi", "saturday|samedi"];

    public static string Fold(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c is '’' or '‘' ? '\'' : char.ToLowerInvariant(c));
        return b.ToString();
    }

    public static Query? Reference(string draft, DateTimeOffset now)
    {
        var text = Fold(draft.Length > 4000 ? draft[^4000..] : draft);
        int start = 0;
        var parts = new List<string>();
        foreach (Match m in Cut().Matches(text)) { parts.Add(text[start..m.Index]); start = m.Index + m.Length; }
        parts.Add(text[start..]);
        for (int i = parts.Count - 1; i >= 0; i--)
        {
            var part = parts[i];
            var seen = Seen().Match(part);
            var time = Range(part, now);
            var phrase = Phrase.Matches(part).LastOrDefault();
            if (phrase is null && !seen.Success) continue;
            bool points = seen.Success || time is not null || phrase!.Groups[1].Success;
            if (!points) continue;
            if (string.Join(' ', parts.Skip(i)).Contains("http") || parts.Skip(i).Any(p => p.Contains('→'))) return null;
            int at = Math.Min(phrase?.Index ?? int.MaxValue, seen.Success ? seen.Index : int.MaxValue);
            var source = phrase is null ? Source.Any : Nouns[phrase.Groups[2].Value];
            var terms = Terms(part[at..]);
            if (terms.Length == 0 && (source is Source.Any or Source.Site || !(time is not null || seen.Success))) return null;
            return Build(terms, source, time, now);
        }
        return null;
    }

    public static Query Free(string text, DateTimeOffset now)
    {
        var f = Fold(text);
        var source = Word().Matches(f).Select(m => Nouns.GetValueOrDefault(m.Value)).FirstOrDefault(s => s != Source.Any);
        return Build(Terms(f), source, Range(f, now), now);
    }

    static Query Build(string[] terms, Source source, (DateTimeOffset, DateTimeOffset)? time, DateTimeOffset now) =>
        new(terms, source, time?.Item1.ToUnixTimeMilliseconds() ?? 0, (time?.Item2 ?? now.AddHours(1)).ToUnixTimeMilliseconds(), time is not null);

    static string[] Terms(string folded) => [.. Word().Matches(Ago().Replace(folded, " ")).Select(m => m.Value)
        .Where(w => w.Length > 1 && !Filler.Contains(w) && !Nouns.ContainsKey(w)).Select(Stem).Distinct().Take(12)];

    public static string Stem(string w) => w.Length > 3 && w[^1] is 's' or 'x' && w.Length > 3 && w[^2] != 's' ? w[..^1] : w;

    static (DateTimeOffset, DateTimeOffset)? Range(string s, DateTimeOffset now)
    {
        DateTimeOffset Day(int back) => new(DateTime.SpecifyKind(now.LocalDateTime.Date.AddDays(-back), DateTimeKind.Local));
        bool Has(string p) => Regex.IsMatch(s, $@"\b(?:{p})\b");
        if (Ago().Match(s) is { Success: true } m)
        {
            var n = (m.Groups[1].Success ? m.Groups[1] : m.Groups[3]).Value;
            var unit = (m.Groups[2].Success ? m.Groups[2] : m.Groups[4]).Value;
            int count = int.TryParse(n, out var d) ? d : n is "two" or "deux" ? 2 : n is "three" or "trois" ? 3 : n is "a few" or "quelques" ? 4 : 1;
            return unit switch
            {
                "minute" => (now.AddMinutes(-count * 2 - 5), now.AddHours(1)),
                "hour" or "heure" => (now.AddHours(-count * 1.5 - 1), now.AddHours(-count * 0.5)),
                "day" or "jour" => (Day(count + 1), Day(count - 2 < 0 ? 0 : count - 2)),
                "week" or "semaine" => (Day(count * 7 + 5), Day(Math.Max(0, count * 7 - 5))),
                _ => (Day(count * 30 + 15), Day(Math.Max(0, count * 30 - 15))),
            };
        }
        if (Has("avant-hier|day before yesterday")) return (Day(2), Day(1).AddHours(4));
        if (Has("yesterday|hier|last night")) return (Day(1), Day(0).AddHours(4));
        if (Has("today|this morning|this afternoon|earlier|just now|aujourd'hui|ce matin|cet apres-midi|tout a l'heure")) return (Day(0), now.AddHours(1));
        if (Has("last week|semaine derniere|semaine passee")) return (Day(14), Day(((int)now.LocalDateTime.DayOfWeek + 6) % 7));
        if (Has("this week|cette semaine")) return (Day(((int)now.LocalDateTime.DayOfWeek + 6) % 7), now.AddHours(1));
        if (Has("last month|mois dernier|mois passe")) return (Day(62), Day(now.LocalDateTime.Day - 1));
        for (int i = 0; i < 7; i++)
            if (Has(Weekdays[i]))
            {
                int back = ((int)now.LocalDateTime.DayOfWeek - i + 7) % 7;
                if (back == 0) back = 7;
                return (Day(back), Day(back - 1).AddHours(4));
            }
        return null;
    }
}
