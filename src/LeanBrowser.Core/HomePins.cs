namespace LeanBrowser.Core;

/// <summary>Dedicated pinned shortcuts for the Home / New Tab screen (separate from Bookmarks and Most used).
/// Stored as url&lt;TAB&gt;title, one per line. StandingInRed Studios.</summary>
public sealed class HomePins
{
    public sealed record Pin(string Title, string Url);
    readonly List<Pin> _items = new();
    public IReadOnlyList<Pin> Items => _items;

    public static string NormalizeUrl(string? raw)
    {
        var u = (raw ?? "").Trim();
        if (u.Length == 0) return "";
        if (!u.Contains("://")) u = "https://" + u;
        return u;
    }

    public bool ContainsUrl(string url)
    {
        var n = NormalizeUrl(url);
        return _items.Any(p => string.Equals(p.Url, n, StringComparison.OrdinalIgnoreCase));
    }

    public bool Add(string title, string url)
    {
        var u = NormalizeUrl(url);
        if (u.Length == 0 || ContainsUrl(u)) return false;
        var t = Clean(string.IsNullOrWhiteSpace(title) ? SiteKey.Of(u) is var sk && sk.Length > 0 ? sk : u : title);
        _items.Add(new Pin(t, u));
        return true;
    }

    public bool Update(int index, string title, string url)
    {
        if (index < 0 || index >= _items.Count) return false;
        var u = NormalizeUrl(url);
        if (u.Length == 0) return false;
        for (int i = 0; i < _items.Count; i++)
            if (i != index && string.Equals(_items[i].Url, u, StringComparison.OrdinalIgnoreCase)) return false;
        var t = Clean(string.IsNullOrWhiteSpace(title) ? SiteKey.Of(u) is var sk && sk.Length > 0 ? sk : u : title);
        _items[index] = new Pin(t, u);
        return true;
    }

    public bool Remove(int index)
    {
        if (index < 0 || index >= _items.Count) return false;
        _items.RemoveAt(index);
        return true;
    }

    public bool RemoveByUrl(string url)
    {
        var n = NormalizeUrl(url);
        return _items.RemoveAll(p => string.Equals(p.Url, n, StringComparison.OrdinalIgnoreCase)) > 0;
    }

    public bool Move(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _items.Count || toIndex < 0 || toIndex >= _items.Count || fromIndex == toIndex) return false;
        var item = _items[fromIndex];
        _items.RemoveAt(fromIndex);
        _items.Insert(toIndex, item);
        return true;
    }

    public void Clear() => _items.Clear();

    static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();

    public string Serialize() => string.Join("\n", _items.Select(p => p.Url + "\t" + p.Title));

    public static HomePins Parse(string text)
    {
        var h = new HomePins();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length >= 1 && p[0].Trim().Length > 0)
                h.Add(p.Length > 1 ? p[1] : "", p[0]);
        }
        return h;
    }
}

/// <summary>Permanent blocklist of site keys hidden from the Home screen's "Most used" section.</summary>
public sealed class MostUsedBlocklist
{
    readonly HashSet<string> _blocked = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<string> Items => _blocked;

    static string Norm(string siteOrUrl)
    {
        var s = (siteOrUrl ?? "").Trim().ToLowerInvariant();
        if (s.Contains("://")) s = SiteKey.Of(s);
        if (s.StartsWith("www.", StringComparison.Ordinal)) s = s.Substring(4);
        return s;
    }

    public bool Add(string siteOrUrl) { var k = Norm(siteOrUrl); return k.Length > 0 && _blocked.Add(k); }
    public bool Remove(string siteOrUrl) { var k = Norm(siteOrUrl); return k.Length > 0 && _blocked.Remove(k); }
    public bool IsBlocked(string siteOrUrl) { var k = Norm(siteOrUrl); return k.Length > 0 && _blocked.Contains(k); }
    public void Clear() => _blocked.Clear();

    public string Serialize() => string.Join("\n", _blocked.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
    public static MostUsedBlocklist Parse(string text)
    {
        var b = new MostUsedBlocklist();
        foreach (var line in (text ?? "").Split('\n')) b.Add(line.TrimEnd('\r'));
        return b;
    }
}
