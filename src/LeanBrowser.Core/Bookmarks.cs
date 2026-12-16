namespace LeanBrowser.Core;

public sealed record Bookmark(string Title, string Url, string Folder = "");

/// <summary>Bookmarks with one level of folders (like Lean Browser Android 0.2.0).
/// File format: title&lt;TAB&gt;url[&lt;TAB&gt;folder] per line, plus "#folder&lt;TAB&gt;name" lines so empty folders are kept.
/// Older title&lt;TAB&gt;url files read unchanged.</summary>
public sealed class Bookmarks
{
    readonly List<Bookmark> _items = new();
    readonly List<string> _folders = new();
    public IReadOnlyList<Bookmark> Items => _items;
    public IReadOnlyList<string> Folders => _folders;

    public bool Contains(string url) => _items.Any(b => string.Equals(b.Url, url, StringComparison.OrdinalIgnoreCase));
    public IEnumerable<Bookmark> InFolder(string folder) => _items.Where(b => b.Folder == (folder ?? ""));

    public bool Add(string title, string url, string folder = "")
    {
        if (string.IsNullOrWhiteSpace(url) || Contains(url)) return false;
        folder = Clean(folder ?? "");
        if (folder.Length > 0 && !_folders.Contains(folder)) _folders.Add(folder);
        _items.Add(new Bookmark(Clean(string.IsNullOrWhiteSpace(title) ? url : title), url.Trim(), folder));
        return true;
    }

    public bool Remove(string url) => _items.RemoveAll(b => string.Equals(b.Url, url, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>Edits the bookmark with oldUrl. Returns false if it's gone, the new URL is empty, or another bookmark already has it.</summary>
    public bool Update(string oldUrl, string title, string url, string folder)
    {
        int i = _items.FindIndex(b => string.Equals(b.Url, oldUrl, StringComparison.OrdinalIgnoreCase));
        url = (url ?? "").Trim();
        if (i < 0 || url.Length == 0) return false;
        if (!string.Equals(url, oldUrl, StringComparison.OrdinalIgnoreCase) && Contains(url)) return false;
        folder = Clean(folder ?? "");
        if (folder.Length > 0 && !_folders.Contains(folder)) _folders.Add(folder);
        _items[i] = new Bookmark(Clean(string.IsNullOrWhiteSpace(title) ? url : title), url, folder);
        return true;
    }

    public bool AddFolder(string name)
    {
        var n = Clean(name ?? "");
        if (n.Length == 0 || _folders.Contains(n)) return false;
        _folders.Add(n); return true;
    }

    public bool RenameFolder(string old, string name)
    {
        var n = Clean(name ?? "");
        int i = _folders.IndexOf(old);
        if (i < 0 || n.Length == 0 || (n != old && _folders.Contains(n))) return false;
        _folders[i] = n;
        for (int k = 0; k < _items.Count; k++) if (_items[k].Folder == old) _items[k] = _items[k] with { Folder = n };
        return true;
    }

    /// <summary>Deletes the folder; its bookmarks move to the top level (nothing is lost).</summary>
    public void DeleteFolder(string name)
    {
        _folders.Remove(name);
        for (int k = 0; k < _items.Count; k++) if (_items[k].Folder == name) _items[k] = _items[k] with { Folder = "" };
    }

    static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    public string Serialize() => string.Join("\n", _folders.Select(f => "#folder\t" + f)
        .Concat(_items.Select(b => b.Title + "\t" + b.Url + (b.Folder.Length > 0 ? "\t" + b.Folder : ""))));

    public static Bookmarks Parse(string text)
    {
        var b = new Bookmarks();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length >= 2 && p[0] == "#folder") { b.AddFolder(p[1]); continue; }
            if (p.Length >= 2 && p[1].Trim().Length > 0) b.Add(p[0], p[1], p.Length > 2 ? p[2] : "");
        }
        return b;
    }
}
