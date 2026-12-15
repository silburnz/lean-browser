namespace LeanBrowser.Core;

public sealed record SearchEngine(string Id, string Name, string WebUrl, string ImagesUrl);

/// <summary>Address-bar search engines. Only the user's own query is sent; no suggestion/autocomplete endpoints are ever called.</summary>
public static class SearchEngines
{
    public static readonly SearchEngine[] All =
    {
        new("google", "Google", "https://www.google.com/search?q={q}", "https://www.google.com/search?tbm=isch&q={q}"),
        new("bing", "Bing", "https://www.bing.com/search?q={q}", "https://www.bing.com/images/search?q={q}"),
        new("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q={q}", "https://duckduckgo.com/?q={q}&ia=images&iax=images"),
        new("brave", "Brave Search", "https://search.brave.com/search?q={q}", "https://search.brave.com/images?q={q}"),
        new("startpage", "Startpage", "https://www.startpage.com/sp/search?query={q}", "https://www.startpage.com/sp/search?cat=images&query={q}"),
        new("ecosia", "Ecosia", "https://www.ecosia.org/search?q={q}", "https://www.ecosia.org/images?q={q}"),
        new("yahoo", "Yahoo", "https://search.yahoo.com/search?p={q}", "https://images.search.yahoo.com/search/images?p={q}"),
        new("qwant", "Qwant", "https://www.qwant.com/?q={q}", "https://www.qwant.com/?t=images&q={q}"),
    };

    public static SearchEngine Get(string? id) => All.FirstOrDefault(e => e.Id == id) ?? All[2];

    public static string BuildSearchUrl(string? engineId, string query, bool images)
    {
        var e = Get(engineId);
        return (images ? e.ImagesUrl : e.WebUrl).Replace("{q}", Uri.EscapeDataString(query.Trim()));
    }

    /// <summary>Turns address-bar text into a URL: full URLs and host-like text are opened, anything else is searched.</summary>
    public static string ResolveInput(string text, string? engineId, bool images)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return "";
        if (t.Contains("://") || t.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return t;
        bool hostLike = !t.Contains(' ') && (t.Contains('.') || t.StartsWith("localhost", StringComparison.OrdinalIgnoreCase))
                        && !t.EndsWith(".") && char.IsLetterOrDigit(t[0]);
        if (hostLike) return (IsLanHost(t) ? "http://" : "https://") + t;
        return BuildSearchUrl(engineId, t, images);
    }

    static bool IsLanHost(string t)
    {
        var host = t.Split('/', ':')[0];
        return host.StartsWith("192.168.") || host.StartsWith("10.") || host.StartsWith("172.") || host.StartsWith("localhost") || host.StartsWith("127.");
    }
}

public sealed record ReverseImageEngine(string Id, string Name, string UrlTemplate);

public static class ReverseImageSearch
{
    public static readonly ReverseImageEngine[] All =
    {
        new("lens", "Google Lens", "https://lens.google.com/uploadbyurl?url={u}"),
        new("bing", "Bing Visual Search", "https://www.bing.com/images/search?view=detailv2&iss=sbi&form=SBIVSP&sbisrc=UrlPaste&q=imgurl:{u}"),
        new("yandex", "Yandex Images", "https://yandex.com/images/search?rpt=imageview&url={u}"),
        new("tineye", "TinEye", "https://tineye.com/search?url={u}"),
    };

    /// <summary>Only public http(s) image URLs can be handed over. data:, blob:, file: and LAN images need a manual upload.</summary>
    public static bool CanSearchByUrl(string? imageUrl)
        => Uri.TryCreate(imageUrl ?? "", UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")
           && !u.IsLoopback && !u.Host.StartsWith("192.168.") && !u.Host.StartsWith("10.");

    public static string? Build(string engineId, string imageUrl)
    {
        if (!CanSearchByUrl(imageUrl)) return null;
        var e = All.FirstOrDefault(x => x.Id == engineId) ?? All[0];
        return e.UrlTemplate.Replace("{u}", Uri.EscapeDataString(imageUrl));
    }
}
