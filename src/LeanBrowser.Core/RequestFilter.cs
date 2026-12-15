namespace LeanBrowser.Core;

public enum RequestKind { Document, Subdocument, Script, Stylesheet, Image, Media, Font, Xhr, Ping, WebSocket, Other }

/// <summary>
/// Network filter seam. Phase 1 ships <see cref="HostListFilter"/> (||host^ rules only) so the pipeline can be tested;
/// phase 2 swaps in Brave's adblock-rust engine behind this same interface (see ARCHITECTURE.md).
/// </summary>
public interface IRequestFilter
{
    bool ShouldBlock(string url, string sourceUrl, RequestKind kind);
}

/// <summary>Minimal placeholder engine: blocks requests to listed hosts and their subdomains. Not uBO-grade.</summary>
public sealed class HostListFilter : IRequestFilter
{
    readonly HashSet<string> _hosts = new(StringComparer.OrdinalIgnoreCase);
    public int Count => _hosts.Count;

    /// <summary>Accepts EasyList-style "||host^" lines and plain hosts-file lines; ignores everything else.</summary>
    public int Load(string listText)
    {
        int n = 0;
        foreach (var raw in (listText ?? "").Split('\n'))
        {
            var l = raw.Trim();
            if (l.Length == 0 || l[0] == '!' || l[0] == '#' || l.Contains("##") || l.StartsWith("@@")) continue;
            string? host = null;
            if (l.StartsWith("||") && (l.EndsWith("^") || l.EndsWith("^$third-party")) && l.IndexOfAny(new[] { '/', '*' }) < 0)
                host = l.Substring(2, l.IndexOf('^') - 2);
            else if (l.StartsWith("0.0.0.0 ") || l.StartsWith("127.0.0.1 "))
                host = l.Substring(l.IndexOf(' ') + 1).Trim();
            if (host != null && host.Contains('.') && _hosts.Add(host)) n++;
        }
        return n;
    }

    public bool ShouldBlock(string url, string sourceUrl, RequestKind kind)
    {
        if (kind == RequestKind.Document) return false; // never block the page the user typed
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        for (var h = u.Host; h.Length > 0; )
        {
            if (_hosts.Contains(h)) return true;
            int d = h.IndexOf('.'); if (d < 0) break; h = h.Substring(d + 1);
        }
        return false;
    }
}
