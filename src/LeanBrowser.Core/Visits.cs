namespace LeanBrowser.Core;

/// <summary>Most-visited sites for the new tab page. Local only (never sent anywhere); the caller never records private tabs.
/// One entry per site (host without www.), capped. File format: site&lt;TAB&gt;count&lt;TAB&gt;lastTicks&lt;TAB&gt;url&lt;TAB&gt;title.</summary>
public sealed class Visits
{
    public sealed record Entry(string Site, string Url, string Title, int Count, long Last);
    readonly Dictionary<string, Entry> _m = new(StringComparer.OrdinalIgnoreCase);
    public int Cap { get; set; } = 60;
    public int Count => _m.Count;

    public void Visit(string url, string title, DateTime when)
    {
        if (!(url ?? "").StartsWith("http://") && !(url ?? "").StartsWith("https://")) return;
        var site = SiteKey.Of(url!); if (site.Length == 0) return;
        _m.TryGetValue(site, out var old);
        // keeps a well-used site's tile on its usual page rather than whatever deep link was opened last
        var keepUrl = old != null && old.Count > 3 && IsDeep(url!);
        var t = Clean(title ?? "");
        _m[site] = new Entry(site, keepUrl ? old!.Url : url!, t.Length > 0 ? t : old?.Title ?? site, (old?.Count ?? 0) + 1, when.Ticks);
        if (_m.Count > Cap)
            foreach (var e in _m.Values.OrderBy(e => e.Count).ThenBy(e => e.Last).Take(_m.Count - Cap).ToList()) _m.Remove(e.Site);
    }

    static bool IsDeep(string url) { var s = url.Substring(url.IndexOf("://", StringComparison.Ordinal) + 3); int i = s.IndexOf('/'); return i >= 0 && s.Length - i - 1 > 40; }
    static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();

    public List<Entry> Top(int n) => _m.Values.OrderByDescending(e => e.Count).ThenByDescending(e => e.Last).Take(n).ToList();
    public void Remove(string site) => _m.Remove(site);
    public void Clear() => _m.Clear();

    public string Serialize() => string.Join("\n", _m.Values.Select(e => e.Site + "\t" + e.Count + "\t" + e.Last + "\t" + e.Url + "\t" + e.Title));
    public static Visits Parse(string text)
    {
        var v = new Visits();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length >= 4 && int.TryParse(p[1], out var n) && long.TryParse(p[2], out var t)) v._m[p[0]] = new Entry(p[0], p[3], p.Length > 4 ? p[4] : p[0], n, t);
        }
        return v;
    }
}

/// <summary>Recently closed tabs (normal tabs only; private tabs are never recorded). Newest first, capped.
/// File format: kind&lt;TAB&gt;url&lt;TAB&gt;title, kind = web or ie.</summary>
public sealed class ClosedTabs
{
    public sealed record Entry(string Url, string Title, bool Ie);
    readonly List<Entry> _items = new();
    public int Cap { get; set; } = 25;
    public IReadOnlyList<Entry> Items => _items;

    public void Push(string url, string title, bool ie, bool isPrivate)
    {
        if (isPrivate || !((url ?? "").StartsWith("http://") || (url ?? "").StartsWith("https://"))) return;
        _items.RemoveAll(e => e.Url == url && e.Ie == ie);
        _items.Insert(0, new Entry(url!, (title ?? "").Replace('\t', ' ').Replace('\n', ' ').Trim(), ie));
        if (_items.Count > Cap) _items.RemoveRange(Cap, _items.Count - Cap);
    }

    public Entry? Pop() { if (_items.Count == 0) return null; var e = _items[0]; _items.RemoveAt(0); return e; }
    public bool Take(Entry e) => _items.Remove(e);
    public void Clear() => _items.Clear();

    public string Serialize() => string.Join("\n", _items.Select(e => (e.Ie ? "ie" : "web") + "\t" + e.Url + "\t" + e.Title));
    public static ClosedTabs Parse(string text)
    {
        var c = new ClosedTabs();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length >= 2 && (p[1].StartsWith("http://") || p[1].StartsWith("https://"))) c._items.Add(new Entry(p[1], p.Length > 2 ? p[2] : "", p[0] == "ie"));
        }
        return c;
    }
}
