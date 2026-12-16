using System.Net;
using System.Text;
using CefSharp;
using CefSharp.WinForms;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>The new tab page (lean://newtab/): a search box and tiles of bookmarked and most-used sites, in the current theme.
/// Built on this PC from local data only (bookmarks.txt, visits.txt); no favicons or anything else are fetched, nothing is tracked.</summary>
static class NewTabPage
{
    public const string Scheme = "lean";
    public const string Url = "lean://newtab/";
    public static bool IsNewTab(string url) => (url ?? "").StartsWith("lean://newtab", StringComparison.OrdinalIgnoreCase);

    sealed class Factory : ISchemeHandlerFactory
    {
        public IResourceHandler Create(IBrowser browser, IFrame frame, string schemeName, IRequest request)
        {
            string html;
            try { html = Build(); } catch (Exception ex) { html = "<html><body>New tab page error: " + WebUtility.HtmlEncode(ex.Message) + "</body></html>"; }
            return ResourceHandler.FromString(html, Encoding.UTF8, false, "text/html");
        }
    }
    public static readonly ISchemeHandlerFactory HandlerFactory = new Factory();

    public static void Register(CefSettings s) => s.RegisterScheme(new CefCustomScheme { SchemeName = Scheme, DomainName = "newtab", SchemeHandlerFactory = HandlerFactory, IsSecure = true, IsLocal = false, IsStandard = true });

    static string Css(Color c) => "rgb(" + c.R + "," + c.G + "," + c.B + ")";
    static string H(string s) => WebUtility.HtmlEncode(s ?? "");

    static string Tile(string url, string title, string kind)
    {
        var site = SiteKey.Of(url); var name = title.Length > 0 ? title : site;
        char letter = (site.Length > 0 ? site : name).FirstOrDefault(char.IsLetterOrDigit);
        return "<a class=\"tile\" href=\"" + H(url) + "\" title=\"" + H(name + "\n" + url) + "\"><span class=\"ico\">" + H(char.ToUpperInvariant(letter == default ? '?' : letter).ToString()) +
               "</span><span class=\"name\">" + H(name.Length > 34 ? name.Substring(0, 33) + "\u2026" : name) + "</span><span class=\"site\">" + H(kind.Length > 0 ? kind : site) + "</span></a>";
    }

    public static string Build()
    {
        var p = Theme.Current;
        var bm = AppState.Bookmarks.Items.ToList();
        var top = AppState.Visits.Top(24).Where(v => !bm.Any(b => SiteKey.Of(b.Url) == v.Site)).Take(12).ToList();
        var engine = SearchEngines.Get(AppState.SearchEngine);
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>New tab</title><style>");
        sb.Append("html,body{margin:0;background:" + Css(p.Window) + ";color:" + Css(p.Text) + ";font:14px 'Segoe UI',system-ui,sans-serif}");
        sb.Append(".wrap{max-width:980px;margin:0 auto;padding:48px 24px}");
        sb.Append("h1{font-size:22px;font-weight:600;margin:0 0 18px;color:" + Css(p.Header) + "}");
        sb.Append("form{display:flex;gap:8px;margin-bottom:34px}");
        sb.Append("input{flex:1;font:inherit;font-size:16px;padding:10px 14px;border-radius:8px;border:1px solid " + Css(p.ButtonBorder) + ";background:" + Css(p.Input) + ";color:" + Css(p.InputText) + ";outline:none}");
        sb.Append("input:focus{border-color:" + Css(p.Accent) + "}");
        sb.Append("button{font:inherit;padding:10px 18px;border-radius:8px;border:1px solid " + Css(p.ButtonBorder) + ";background:" + Css(p.Button) + ";color:" + Css(p.Text) + ";cursor:pointer}");
        sb.Append("h2{font-size:13px;text-transform:uppercase;letter-spacing:.06em;color:" + Css(p.DimText) + ";margin:26px 0 10px;font-weight:600}");
        sb.Append(".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(150px,1fr));gap:10px}");
        sb.Append(".tile{display:flex;flex-direction:column;gap:4px;padding:12px;border-radius:10px;background:" + Css(p.Panel) + ";border:1px solid " + Css(p.Border) + ";color:inherit;text-decoration:none;min-width:0}");
        sb.Append(".tile:hover{background:" + Css(p.Hover) + "}");
        sb.Append(".ico{width:30px;height:30px;border-radius:8px;background:" + Css(p.Accent) + ";color:" + Css(p.Dark ? p.Window : Color.White) + ";display:flex;align-items:center;justify-content:center;font-weight:700}");
        sb.Append(".name{font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.site{font-size:12px;color:" + Css(p.DimText) + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}");
        sb.Append(".empty{color:" + Css(p.DimText) + "}.foot{margin-top:40px;font-size:12px;color:" + Css(p.DimText) + "}");
        sb.Append("</style></head><body><div class=\"wrap\"><h1>Lean Browser</h1>");
        sb.Append("<form id=\"f\"><input id=\"q\" autofocus autocomplete=\"off\" placeholder=\"Search " + H(engine.Name) + " or type an address\"><button>Go</button></form>");
        sb.Append("<h2>Bookmarks</h2>");
        if (bm.Count == 0) sb.Append("<div class=\"empty\">No bookmarks yet. Press Ctrl+D on a page to add one.</div>");
        else { sb.Append("<div class=\"grid\">"); foreach (var b in bm.Take(24)) sb.Append(Tile(b.Url, b.Title, b.Folder)); sb.Append("</div>"); }
        sb.Append("<h2>Most used</h2>");
        if (top.Count == 0) sb.Append("<div class=\"empty\">Sites you visit often will appear here.</div>");
        else { sb.Append("<div class=\"grid\">"); foreach (var v in top) sb.Append(Tile(v.Url, v.Title, "")); sb.Append("</div>"); }
        sb.Append("<div class=\"foot\">StandingInRed Studios. Tiles come from your bookmarks and history on this PC only; nothing is fetched or tracked.</div></div>");
        var tmpl = engine.WebUrl.Replace("\\", "\\\\").Replace("'", "\\'");
        sb.Append("<script>document.getElementById('f').addEventListener('submit',function(e){e.preventDefault();var q=document.getElementById('q').value.trim();if(!q)return;" +
                  "var looksUrl=/^[a-z][a-z0-9+.-]*:\\/\\//i.test(q)||(/^[^\\s]+\\.[a-z]{2,}(\\/.*)?$/i.test(q)&&q.indexOf(' ')<0);" +
                  "location.href=looksUrl?(/^[a-z][a-z0-9+.-]*:\\/\\//i.test(q)?q:'https://'+q):'" + tmpl + "'.replace('{q}',encodeURIComponent(q));});</script>");
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
