using System.Text.RegularExpressions;

namespace Cue.Core;

public static partial class Privacy
{
    const string Hidden = "[hidden]";

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_-]{12,}|\b[sr]k_(?:live|test)_[A-Za-z0-9]{8,}|\bgh[pousr]_[A-Za-z0-9]{12,}|\bgithub_pat_\w{12,}|\bxox[baprs]-[A-Za-z0-9-]{8,}|\bglpat-[\w-]{8,}|\bAIza[\w-]{12,}|\b(?:AKIA|ASIA)[A-Z0-9]{10,}|\bhf_[A-Za-z0-9]{12,}|\bnpm_[A-Za-z0-9]{12,}|\bwhsec_[A-Za-z0-9+/=]{8,}|\beyJ[A-Za-z0-9_-]{10,}[\w.-]*|\$2[aby]\$\d\d\$[./A-Za-z0-9]{12,}|\$argon2\w{1,2}\$\S{12,}")]
    private static partial Regex Keys();
    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z ]*PRIVATE KEY-----|$)")]
    private static partial Regex KeyBlock();
    [GeneratedRegex(@"(?i)(\b[a-z][a-z0-9+.-]*://[^/\s:@'""]*:)[^/\s@'""]+(?=@)")]
    private static partial Regex Login();
    [GeneratedRegex(@"(?i)((?:password|passwd|passphrase|passcode|mot de passe|mdp|pwd|secret|token|api[_ -]?key|cl[ée] api|access[_ -]?key|account[_ -]?key|private[_ -]?key|sharedaccesskey|credentials?|authorization|bearer|cookie|session[_ -]?id)\w*[""']?\s*(?:[:=]|\b(?:is|est)\b\s*:?|(?<=bearer)\s)\s*[""'`]?(?:(?:bearer|basic)\s+)?)[^\s""'`,;}]{4,}")]
    private static partial Regex Label();
    [GeneratedRegex(@"(?i)(\b(?:code|otp|pin|2fa)\b[^\n\d]{0,30})\b\d{3}[ -]?\d{1,5}\b")]
    private static partial Regex OneTime();
    [GeneratedRegex(@"\b\d(?:[ -]?\d){12,18}\b")]
    private static partial Regex Card();
    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b")]
    private static partial Regex Iban();
    [GeneratedRegex(@"(?i)\b(?:incognito|inprivate|private browsing|private window|navigation priv[ée]e|fen[êe]tre priv[ée]e)\b")]
    private static partial Regex PrivateWindow();
    [GeneratedRegex(@"(?i)^(?:.*[_-])?(?:token|key|apikey|sig|signature|code|password|pwd|pass|secret|session|sessionid|sid|auth|authorization|jwt|ticket|otp|state|nonce|credential|sv|se)$")]
    private static partial Regex SecretParam();
    [GeneratedRegex(@"(?i)^(?:utm_\w+|fbclid|gclid|mc_[ce]id|igshid)$")]
    private static partial Regex Tracking();

    static readonly string[] Money = [
        "paypal.com", "revolut.com", "n26.com", "wise.com", "qonto.com", "stripe.com", "klarna.com", "americanexpress.com", "coinbase.com",
        "chase.com", "wellsfargo.com", "hsbc.com", "hsbc.fr", "credit-agricole.fr", "bnpparibas", "bnpparibas.net", "societegenerale.fr",
        "boursobank.com", "boursorama.com", "creditmutuel.fr", "cic.fr", "caisse-epargne.fr", "banquepopulaire.fr", "labanquepostale.fr", "lcl.fr",
        "fortuneo.fr", "hellobank.fr", "monabanq.com", "impots.gouv.fr", "ameli.fr", "franceconnect.gouv.fr", "urssaf.fr", "pay.google.com", "wallet.google.com"];

    public static bool HostIs(string host, string domain) =>
        host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

    public static bool IsPrivateWindow(string label) => PrivateWindow().IsMatch(label);

    public static string Scrub(string text)
    {
        text = KeyBlock().Replace(text, Hidden);
        text = Login().Replace(text, "$1" + Hidden);
        text = Keys().Replace(text, Hidden);
        text = Label().Replace(text, "$1" + Hidden);
        text = OneTime().Replace(text, "$1" + Hidden);
        text = Iban().Replace(text, Hidden);
        return Card().Replace(text, m => Luhn(m.Value) ? Hidden : m.Value);
    }

    static bool Luhn(string s)
    {
        int sum = 0; bool twice = false;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            if (!char.IsAsciiDigit(s[i])) continue;
            int d = s[i] - '0';
            if (twice && (d *= 2) > 9) d -= 9;
            sum += d; twice = !twice;
        }
        return sum % 10 == 0;
    }

    public static string? CleanUrl(string raw, Settings settings)
    {
        if (raw.Length > 4096 || raw.Any(char.IsControl) || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var u)) return null;
        if (u.Scheme is not ("http" or "https") || u.Host.Length == 0) return null;
        if (Money.Any(d => HostIs(u.Host, d)) || settings.ExcludedHosts.Any(d => HostIs(u.Host, d.Trim()))) return null;
        var route = Uri.UnescapeDataString(u.AbsolutePath + "/" + u.Fragment).ToLowerInvariant();
        var parts = route.Split(['/', '?', '#', ';'], StringSplitOptions.RemoveEmptyEntries).Select(p => p.Replace("-", "").Replace("_", "")).ToArray();
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] is "resetpassword" or "passwordreset" or "forgotpassword" or "accountrecovery" or "motdepasseoublie" or "checkout" && i < 3) return null;
            if (i > 0 && (parts[i - 1], parts[i]) is ("password", "reset" or "forgot" or "recover") or ("account", "recovery" or "recover")) return null;
        }
        var query = string.Join('&', u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(kv =>
        {
            var name = Uri.UnescapeDataString(kv.Split('=')[0]);
            return !SecretParam().IsMatch(name) && !Tracking().IsMatch(name);
        }));
        var fragment = u.Fragment.StartsWith("#/") && !u.Fragment.Contains('=') ? u.Fragment : "";
        var clean = $"{u.Scheme}://{u.Authority}{u.AbsolutePath}{(query.Length > 0 ? "?" + query : "")}{fragment}";
        return Scrub(clean) == clean ? clean : null;
    }
}
