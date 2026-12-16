namespace LeanBrowser.Core;

/// <summary>
/// Sites with strict bot protection (Kasada, Cloudflare Turnstile) and the challenge/captcha services themselves.
/// On a strict site Lean Browser keeps the page untouched: no scriptlets, no cosmetic script, no HTML rewriting and no
/// helper scripts, because injected JavaScript and patched browser APIs look like automation to those checks
/// (Kick answers a failed check with "too many attempts"). Challenge requests are never blocked anywhere.
/// StandingInRed Studios.
/// </summary>
public static class BotProtection
{
    /// <summary>Hosts (and their subdomains) that get the untouched-page treatment.</summary>
    public static readonly string[] StrictSites = { "kick.com" };

    /// <summary>Challenge, captcha and anti-bot hosts (and their subdomains).</summary>
    public static readonly string[] ChallengeHosts =
    {
        "challenges.cloudflare.com", "hcaptcha.com", "recaptcha.net", "arkoselabs.com", "funcaptcha.com", "kasada.io",
    };

    /// <summary>URL path markers of challenge endpoints served from the site's own host.</summary>
    public static readonly string[] ChallengePaths =
    {
        "/cdn-cgi/challenge-platform/", "/149e9513-01fa-4fb0-aad4-566afd725d1b/", "/recaptcha/", "/turnstile/",
    };

    /// <summary>Path markers that only count on these hosts (Google's reCAPTCHA lives under a shared host).</summary>
    static readonly string[] SharedChallengeHosts = { "google.com", "gstatic.com", "recaptcha.net" };

    /// <summary>Brave-only scriptlet resources dropped from the engine: they patch navigator APIs for Brave's own UI
    /// (e.g. brave-fix rewrites NavigatorUAData), which is pointless in Lean Browser and trips fingerprint checks.</summary>
    public static readonly string[] DroppedResources = { "brave-fix.js" };

    static bool Under(string host, string domain) => host == domain || host.EndsWith("." + domain, System.StringComparison.Ordinal);

    public static bool IsStrictSite(string? url)
    {
        var h = HostPatterns.HostOf(url ?? "");
        if (h.Length == 0) return false;
        foreach (var d in StrictSites) if (Under(h, d)) return true;
        return false;
    }

    public static string StrictSiteOf(string? url)
    {
        var h = HostPatterns.HostOf(url ?? "");
        foreach (var d in StrictSites) if (h.Length > 0 && Under(h, d)) return d;
        return "";
    }

    public static bool IsChallengeUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return false;
        var u = url!;
        if (!(u.StartsWith("http://") || u.StartsWith("https://") || u.StartsWith("wss://") || u.StartsWith("ws://"))) return false;
        var h = HostPatterns.HostOf(u);
        if (h.Length == 0) return false;
        foreach (var d in ChallengeHosts) if (Under(h, d)) return true;
        int s = u.IndexOf('/', u.IndexOf("//", System.StringComparison.Ordinal) + 2);
        if (s < 0) return false;
        int q = u.IndexOfAny(new[] { '?', '#' }, s);
        var path = (q < 0 ? u.Substring(s) : u.Substring(s, q - s)).ToLowerInvariant();
        if (path.Contains("/cdn-cgi/challenge-platform/") || path.Contains("/149e9513-01fa-4fb0-aad4-566afd725d1b/")) return true;
        if (path.StartsWith("/recaptcha/") || path.StartsWith("/turnstile/"))
            foreach (var d in SharedChallengeHosts) if (Under(h, d)) return true;
        return false;
    }

    /// <summary>Removes <see cref="DroppedResources"/> entries from an adblock-rust resources JSON array (no JSON library needed:
    /// each entry is a top-level object; entries are matched by their "name" value).</summary>
    public static string DropResources(string json, out int dropped)
    {
        dropped = 0;
        if (string.IsNullOrEmpty(json)) return json;
        var sb = new System.Text.StringBuilder(json.Length);
        int i = 0, n = json.Length;
        // copy up to the opening bracket
        while (i < n && json[i] != '[') sb.Append(json[i++]);
        if (i >= n) return json;
        sb.Append('['); i++;
        bool first = true;
        while (i < n)
        {
            while (i < n && (char.IsWhiteSpace(json[i]) || json[i] == ',')) i++;
            if (i >= n || json[i] == ']') break;
            int start = i, depth = 0; bool str = false;
            for (; i < n; i++)
            {
                char c = json[i];
                if (str) { if (c == '\\') i++; else if (c == '"') str = false; continue; }
                if (c == '"') str = true;
                else if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') { depth--; if (depth == 0) { i++; break; } }
            }
            var item = json.Substring(start, i - start);
            bool drop = false;
            foreach (var name in DroppedResources)
                if (item.Contains("\"name\":\"" + name + "\"") || item.Contains("\"name\": \"" + name + "\"")) drop = true;
            if (drop) { dropped++; continue; }
            if (!first) sb.Append(',');
            sb.Append(item); first = false;
        }
        sb.Append(']');
        return sb.ToString();
    }
}
