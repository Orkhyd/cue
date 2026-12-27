using System.Text.RegularExpressions;

namespace Cue.Core;

public sealed record Hit(Stored Item, double Score);

public static partial class Search
{
    public const double OfferScore = 0.55;
    static readonly string[] Chats = ["web.whatsapp.com", "discord.com", "app.slack.com", "teams.microsoft.com", "teams.live.com", "messenger.com", "web.telegram.org"];
    static readonly string[] Mails = ["mail.google.com", "outlook.live.com", "outlook.office.com", "outlook.office365.com", "outlook.cloud.microsoft", "mail.proton.me"];
    static readonly string[] Videos = ["youtube.com", "youtu.be", "vimeo.com", "twitch.tv", "dailymotion.com", "loom.com", "tiktok.com"];
    static readonly string[] Codes = ["github.com", "gitlab.com", "dev.azure.com", "visualstudio.com", "bitbucket.org", "codeberg.org"];

    static string Host(Stored i) => i.Url.Length > 0 && Uri.TryCreate(i.Url, UriKind.Absolute, out var u) ? u.Host : "";
    static bool On(string host, string[] list) => list.Any(d => Privacy.HostIs(host, d));

    static bool Fits(Stored i, Source source, Settings s) => source switch
    {
        Source.Tweet => On(Host(i), ["x.com", "twitter.com", "bsky.app"]),
        Source.Video => On(Host(i), Videos) || On(Host(i), ["x.com", "twitter.com"]),
        Source.Mail => On(Host(i), Mails) || i.App.Equals("OUTLOOK", StringComparison.OrdinalIgnoreCase) || i.App == "olk",
        Source.Code or Source.Repo => On(Host(i), Codes),
        Source.Message => On(Host(i), Chats) || i.Kind == "app" && Settings.Named(s.ChatApps, i.App),
        Source.Prompt => i.Kind == "prompt",
        _ => true,
    };

    [GeneratedRegex(@"^https?://(?:www\.)?(?:google\.[a-z.]+/search|duckduckgo\.com/\?|bing\.com/search|ecosia\.org/search|search\.brave\.com/)")]
    private static partial Regex ResultsPage();

    public static List<Hit> Run(Store store, Query q, Settings settings, DateTimeOffset now, int limit)
    {
        if (q.Terms.Length == 0)
            return [.. store.Recent(q.From, q.To, 500).Where(i => Fits(i, q.Source, settings)).Take(limit).Select(i => new Hit(i, 0.6))];
        var words = q.Terms.Select(t => $"\"{t}\"*").ToArray();
        var total = store.Count() + 1.0;
        var weight = words.Select(w => Math.Log(1 + total / (store.Frequency(w) + 0.5))).ToArray();
        var patterns = q.Terms.Select(t => new Regex($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(t)}", RegexOptions.CultureInvariant)).ToArray();
        var ms = now.ToUnixTimeMilliseconds();
        return [.. store.Match(string.Join(" OR ", words), q.From, q.To, 400).Where(i => Fits(i, q.Source, settings)).Select(i =>
        {
            string title = QueryParser.Fold(i.Title), url = QueryParser.Fold(i.Url), text = QueryParser.Fold(i.Text);
            double got = 0;
            for (int k = 0; k < patterns.Length; k++)
                got += weight[k] * (patterns[k].IsMatch(title) ? 1 : patterns[k].IsMatch(url) ? 0.9 : patterns[k].IsMatch(text) ? 0.75 : 0);
            var age = Math.Max(0, ms - i.LastSeen) / 86_400_000.0;
            return new Hit(i, got / weight.Sum() + 0.08 * Math.Exp(-age / 7));
        }).OrderByDescending(h => h.Score).Take(limit)];
    }

    public static Hit? Offer(Store store, string draft, Settings settings, DateTimeOffset now) => Offers(store, draft, settings, now).FirstOrDefault();

    public static List<Hit> Offers(Store store, string draft, Settings settings, DateTimeOffset now, int limit = 5)
    {
        if (QueryParser.Reference(draft, now) is not { } q) return [];
        bool Usable(Hit h) => h.Score >= OfferScore && (q.Source == Source.Prompt
            ? !Same(h.Item.Text, draft)
            : h.Item.Url.Length > 0 && !ResultsPage().IsMatch(h.Item.Url) && !On(Host(h.Item), [.. settings.AgentHosts]));
        var hits = Run(store, q, settings, now, 60).Where(Usable).ToList();
        if (hits.Count == 0 && q.Timed && q.Terms.Length > 1)
            hits = [.. Run(store, q with { From = 0, To = now.AddHours(1).ToUnixTimeMilliseconds(), Timed = false }, settings, now, 60).Where(h => Usable(h) && h.Score >= 0.85)];
        if (q.Source is Source.Repo or Source.Site) hits = MainPages(hits);
        return [.. hits.DistinctBy(h => h.Item.Url.Length > 0 ? h.Item.Url.TrimEnd('/') : h.Item.Text).Take(limit)];
    }

    static readonly string[] RepoHosts = ["github.com", "codeberg.org", "bitbucket.org"];
    static readonly HashSet<string> NotOwners = ["orgs", "settings", "search", "notifications", "features", "marketplace", "topics", "explore", "sponsors", "login", "users", "apps", "collections", "trending", "stars", "about", "account", "dashboard", "workspace"];

    static List<Hit> MainPages(List<Hit> hits)
    {
        var seen = new Dictionary<string, Stored>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in hits) seen.TryAdd(h.Item.Url.TrimEnd('/'), h.Item);
        return [.. hits.Select(h =>
        {
            var u = new Uri(h.Item.Url);
            var parts = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (RepoHosts.Contains(u.Host.ToLowerInvariant()) && parts.Length >= 2 && !NotOwners.Contains(parts[0].ToLowerInvariant()))
            {
                var front = $"{u.Scheme}://{u.Authority}/{parts[0]}/{parts[1]}";
                return h with { Item = seen.GetValueOrDefault(front) ?? h.Item with { Url = front, Title = $"{parts[0]}/{parts[1]}" } };
            }
            for (int n = 0; n < parts.Length; n++)
            {
                var above = $"{u.Scheme}://{u.Authority}{string.Concat(parts.Take(n).Select(p => "/" + p))}";
                if (seen.TryGetValue(above, out var page) && hits.First(x => x.Item == page).Score >= h.Score - 0.1) return h with { Item = page };
            }
            return h;
        })];
    }
    static bool Same(string a, string b) => a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);

    public static string Insertion(Stored i)
    {
        var words = OneLine(i.Kind == "prompt" ? i.Text : i.Title).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimStart('@', '/', '#', '$', '!'));
        var label = string.Join(' ', words.Where(w => w.Length > 0)).Replace('"', '\'');
        if (label.Length > 100) label = label[..99].TrimEnd() + "…";
        return i.Kind == "prompt" ? $" → \"{label}\" " : label.Length > 0 ? $" → {label}: {i.Url} " : $" → {i.Url} ";
    }

    public static string OneLine(string s) => Regex.Replace(Regex.Replace(s, @"[\p{C}\p{Zl}\p{Zp}\s]+", " "), " {2,}", " ").Trim();
}
