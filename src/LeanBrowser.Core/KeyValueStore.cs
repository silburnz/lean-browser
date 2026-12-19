namespace LeanBrowser.Core;

/// <summary>Tiny settings file: key=value per line (values escaped for \n and \\).</summary>
public sealed class KeyValueStore
{
    readonly Dictionary<string, string> _v = new(StringComparer.Ordinal);
    public string Get(string k, string def = "") => _v.TryGetValue(k, out var s) ? s : def;
    public bool GetBool(string k, bool def) => _v.TryGetValue(k, out var s) ? s == "1" || s == "true" : def;
    public int GetInt(string k, int def) => _v.TryGetValue(k, out var s) && int.TryParse(s, out var i) ? i : def;
    public long GetLong(string k, long def) => _v.TryGetValue(k, out var s) && long.TryParse(s, out var i) ? i : def;
    public void Set(string k, string v) => _v[k] = v ?? "";
    public void Set(string k, bool v) => _v[k] = v ? "1" : "0";
    public void Set(string k, long v) => _v[k] = v.ToString();
    public void Remove(string k) => _v.Remove(k);
    public IEnumerable<string> Keys => _v.Keys;

    public string Serialize() => string.Join("\n", _v.OrderBy(p => p.Key).Select(p => p.Key + "=" + Esc(p.Value)));
    public static KeyValueStore Parse(string text)
    {
        var s = new KeyValueStore();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var l = line.TrimEnd('\r'); int eq = l.IndexOf('=');
            if (eq > 0) s._v[l.Substring(0, eq)] = Unesc(l.Substring(eq + 1));
        }
        return s;
    }
    static string Esc(string v) => v.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "");
    static string Unesc(string v)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] == '\\' && i + 1 < v.Length) { i++; sb.Append(v[i] == 'n' ? '\n' : v[i]); }
            else sb.Append(v[i]);
        }
        return sb.ToString();
    }
}

/// <summary>Normal-tab history (private tabs never write here). Newest first, capped.</summary>
public sealed class History
{
    public sealed record Entry(string Url, string Title, long Ticks);
    readonly List<Entry> _items = new();
    public int Cap { get; set; } = 5000;
    public IReadOnlyList<Entry> Items => _items;

    public void Add(string url, string title, DateTime when)
    {
        if (string.IsNullOrWhiteSpace(url) || !(url.StartsWith("http://") || url.StartsWith("https://"))) return;
        _items.RemoveAll(e => e.Url == url);
        _items.Insert(0, new Entry(url, Clean(title), when.Ticks));
        if (_items.Count > Cap) _items.RemoveRange(Cap, _items.Count - Cap);
    }

    public bool RemoveUrl(string url) => _items.RemoveAll(e => string.Equals(e.Url, url, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>Removes every history entry belonging to the given domain or URL's site key (host without www.).</summary>
    public int RemoveDomain(string domainOrUrl)
    {
        var target = SiteKey.Of(domainOrUrl ?? "");
        if (target.Length == 0) target = (domainOrUrl ?? "").Trim().ToLowerInvariant();
        if (target.StartsWith("www.", StringComparison.Ordinal)) target = target.Substring(4);
        if (target.Length == 0) return 0;
        return _items.RemoveAll(e => string.Equals(SiteKey.Of(e.Url), target, StringComparison.OrdinalIgnoreCase));
    }

    public void Clear() => _items.Clear();
    static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();
    public string Serialize() => string.Join("\n", _items.Select(e => e.Ticks + "\t" + e.Url + "\t" + e.Title));
    public static History Parse(string text)
    {
        var h = new History();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length >= 2 && long.TryParse(p[0], out var t)) h._items.Add(new Entry(p[1], p.Length > 2 ? p[2] : "", t));
        }
        return h;
    }
}
