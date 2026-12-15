namespace LeanBrowser.Core;

public sealed record Bookmark(string Title, string Url);

/// <summary>Flat bookmark list. File format: title<TAB>url per line.</summary>
public sealed class Bookmarks
{
    readonly List<Bookmark> _items = new();
    public IReadOnlyList<Bookmark> Items => _items;

    public bool Contains(string url) => _items.Any(b => string.Equals(b.Url, url, StringComparison.OrdinalIgnoreCase));

    public bool Add(string title, string url)
    {
        if (string.IsNullOrWhiteSpace(url) || Contains(url)) return false;
        _items.Add(new Bookmark(Clean(string.IsNullOrWhiteSpace(title) ? url : title), url.Trim()));
        return true;
    }

    public bool Remove(string url) => _items.RemoveAll(b => string.Equals(b.Url, url, StringComparison.OrdinalIgnoreCase)) > 0;

    static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    public string Serialize() => string.Join("\n", _items.Select(b => b.Title + "\t" + b.Url));

    public static Bookmarks Parse(string text)
    {
        var b = new Bookmarks();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length >= 2 && p[1].Trim().Length > 0) b.Add(p[0], p[1]);
        }
        return b;
    }
}
