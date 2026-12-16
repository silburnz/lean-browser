namespace LeanBrowser.Core;

/// <summary>Host patterns typed by the user: "*.example.com" covers example.com and every subdomain, "host.example.com"
/// covers just that host. Full URLs are accepted and reduced to their host, so paths, queries, ports and #fragments never matter.</summary>
public static class HostPatterns
{
    public readonly record struct Pattern(string Host, bool Wildcard)
    {
        public bool Matches(string h) => h == Host || (Wildcard && h.EndsWith("." + Host, StringComparison.Ordinal));
        public override string ToString() => Wildcard ? "*." + Host : Host;
    }

    /// <summary>Host of a URL or bare host: lower case, no scheme, credentials, port, path, query or fragment.</summary>
    public static string HostOf(string s)
    {
        var t = (s ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0) return "";
        int i = t.IndexOf("://", StringComparison.Ordinal); if (i >= 0) t = t.Substring(i + 3);
        foreach (var c in new[] { '/', '?', '#' }) { int j = t.IndexOf(c); if (j >= 0) t = t.Substring(0, j); }
        int at = t.LastIndexOf('@'); if (at >= 0) t = t.Substring(at + 1);
        int colon = t.IndexOf(':'); if (colon >= 0) t = t.Substring(0, colon);
        return t.Trim('.');
    }

    /// <summary>"*.a.com, b.c.com/path ; junk" -&gt; patterns. Entries without a dot, or with a * anywhere but the front, are dropped.</summary>
    public static List<Pattern> Parse(string s)
    {
        var list = new List<Pattern>();
        foreach (var raw in (s ?? "").Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = raw.Trim().ToLowerInvariant();
            var body = t.Contains("://") ? t.Substring(t.IndexOf("://", StringComparison.Ordinal) + 3) : t;
            bool wild = body.StartsWith("*.");
            var h = HostOf(wild ? body.Substring(2) : body);
            if (h.Length == 0 || !h.Contains('.') || h.Contains('*')) continue;
            var p = new Pattern(h, wild);
            if (!list.Contains(p)) list.Add(p);
        }
        return list;
    }

    public static string Format(IEnumerable<Pattern> ps) => string.Join(", ", ps.Select(p => p.ToString()));

    public static bool AnyMatch(string urlOrHost, IEnumerable<Pattern> ps)
    {
        var h = HostOf(urlOrHost);
        return h.Length > 0 && ps.Any(p => p.Matches(h));
    }
}
