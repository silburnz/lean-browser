namespace LeanBrowser.Core;

/// <summary>Per-site settings: ad blocking on/off and "open in IE mode". Keyed by host without a leading "www.".</summary>
public sealed class SiteRules
{
    readonly Dictionary<string, SiteRule> _rules = new(StringComparer.OrdinalIgnoreCase);

    public static string KeyFor(string urlOrHost)
    {
        var s = (urlOrHost ?? "").Trim();
        if (s.Length == 0) return "";
        if (Uri.TryCreate(s, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host)) s = u.Host;
        else { int i = s.IndexOfAny(new[] { '/', ':' }); if (i >= 0) s = s.Substring(0, i); }
        s = s.ToLowerInvariant();
        return s.StartsWith("www.") ? s.Substring(4) : s;
    }

    public SiteRule Get(string urlOrHost)
    {
        var key = KeyFor(urlOrHost);
        // Exact host first, then parent domains (sub.example.com -> example.com).
        for (var k = key; k.Length > 0; )
        {
            if (_rules.TryGetValue(k, out var r)) return r;
            int dot = k.IndexOf('.');
            if (dot < 0) break;
            k = k.Substring(dot + 1);
        }
        return SiteRule.Default;
    }

    public bool IsBlockingEnabled(string url) => Get(url).AdblockEnabled;
    public bool IsIeMode(string url) => Get(url).IeMode && !NeverIe(url);

    /// <summary>Big public sites that must never open in the IE tab (no ad blocking there, and MSHTML can't run them).
    /// IE mode is for the Hikvision CCTV viewer only.</summary>
    public static bool NeverIe(string urlOrHost)
    {
        var k = KeyFor(urlOrHost);
        foreach (var d in NeverIeDomains) if (k == d || k.EndsWith("." + d)) return true;
        return false;
    }
    static readonly string[] NeverIeDomains = { "youtube.com", "youtu.be", "youtube-nocookie.com", "googlevideo.com", "ytimg.com", "google.com", "google.co.uk", "bing.com", "duckduckgo.com", "facebook.com", "twitch.tv"
#if STANDARD
    };
#else
        ,"totalmobile-cloud.com" };
#endif

    public void SetBlocking(string urlOrHost, bool enabled) => Update(urlOrHost, r => r with { AdblockEnabled = enabled });
    public void SetIeMode(string urlOrHost, bool ie) { if (ie && NeverIe(urlOrHost)) return; Update(urlOrHost, r => r with { IeMode = ie }); }

    /// <summary>Flip ad blocking for this site (the toolbar shield). Returns the new state.</summary>
    public bool ToggleBlocking(string url) { var now = !IsBlockingEnabled(url); SetBlocking(url, now); return now; }

    void Update(string urlOrHost, Func<SiteRule, SiteRule> f)
    {
        var key = KeyFor(urlOrHost);
        if (key.Length == 0) return;
        _rules.TryGetValue(key, out var cur);
        var next = f(cur ?? SiteRule.Default);
        if (next == SiteRule.Default) _rules.Remove(key); else _rules[key] = next;
    }

    public IReadOnlyDictionary<string, SiteRule> All => _rules;

    // File format, one site per line: host<TAB>adblock=0|1<TAB>ie=0|1
    public string Serialize() => string.Join("\n", _rules.OrderBy(p => p.Key)
        .Select(p => p.Key + "\tadblock=" + (p.Value.AdblockEnabled ? 1 : 0) + "\tie=" + (p.Value.IeMode ? 1 : 0)));

    public static SiteRules Parse(string text)
    {
        var s = new SiteRules();
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var parts = raw.Trim().Split('\t');
            if (parts.Length == 0 || parts[0].Length == 0 || parts[0].StartsWith("#")) continue;
            var r = SiteRule.Default;
            foreach (var p in parts.Skip(1))
            {
                if (p == "adblock=0") r = r with { AdblockEnabled = false };
                else if (p == "adblock=1") r = r with { AdblockEnabled = true };
                else if (p == "ie=1") r = r with { IeMode = true };
                else if (p == "ie=0") r = r with { IeMode = false };
            }
            if (r != SiteRule.Default) s._rules[KeyFor(parts[0])] = r;
        }
        return s;
    }
}

public sealed record SiteRule(bool AdblockEnabled, bool IeMode)
{
    public static readonly SiteRule Default = new(true, false);
}
