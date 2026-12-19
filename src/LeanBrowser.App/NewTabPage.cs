using System.Net;
using System.Text;
using CefSharp;
using CefSharp.WinForms;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>The new tab / Home page (lean://newtab/): search box, customisable Pinned shortcuts, Bookmarks, and Most used
/// (hideable globally or per tile). Built locally on this PC; nothing is fetched or tracked.</summary>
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
            try { html = CrashedPage.IsCrashed(request.Url) ? CrashedPage.Build(request.Url) : Build(); } catch (Exception ex) { html = "<html><body>New tab page error: " + WebUtility.HtmlEncode(ex.Message) + "</body></html>"; }
            return ResourceHandler.FromString(html, Encoding.UTF8, false, "text/html");
        }
    }
    public static readonly ISchemeHandlerFactory HandlerFactory = new Factory();

    public static void Register(CefSettings s) => s.RegisterScheme(new CefCustomScheme { SchemeName = Scheme, DomainName = "", SchemeHandlerFactory = HandlerFactory, IsSecure = true, IsLocal = false, IsStandard = true });

    internal static string Css(Color c) => "rgb(" + c.R + "," + c.G + "," + c.B + ")";
    internal static string H(string s) => WebUtility.HtmlEncode(s ?? "");

    static char IconLetter(string url, string title)
    {
        var site = SiteKey.Of(url);
        var name = title.Length > 0 ? title : site;
        var ch = (site.Length > 0 ? site : name).FirstOrDefault(char.IsLetterOrDigit);
        return char.ToUpperInvariant(ch == default ? '?' : ch);
    }

    static string Tile(string url, string title, string kind)
    {
        var site = SiteKey.Of(url); var name = title.Length > 0 ? title : site;
        return "<a class=\"tile\" href=\"" + H(url) + "\" title=\"" + H(name + "\n" + url) + "\"><span class=\"ico\">" + H(IconLetter(url, title).ToString()) +
               "</span><span class=\"name\">" + H(name.Length > 34 ? name.Substring(0, 33) + "\u2026" : name) + "</span><span class=\"site\">" + H(kind.Length > 0 ? kind : site) + "</span></a>";
    }

    static string PinTile(HomePins.Pin pin, int index, int total)
    {
        var site = SiteKey.Of(pin.Url); var name = pin.Title.Length > 0 ? pin.Title : site;
        var sb = new StringBuilder();
        sb.Append("<div class=\"tile-wrap pin-wrap\" draggable=\"true\" data-idx=\"").Append(index).Append("\">");
        sb.Append("<a class=\"tile\" href=\"").Append(H(pin.Url)).Append("\" title=\"").Append(H(name + "\n" + pin.Url)).Append("\">");
        sb.Append("<span class=\"ico\">").Append(H(IconLetter(pin.Url, pin.Title).ToString())).Append("</span>");
        sb.Append("<span class=\"name\">").Append(H(name.Length > 34 ? name.Substring(0, 33) + "\u2026" : name)).Append("</span>");
        sb.Append("<span class=\"site\">").Append(H(site.Length > 0 ? site : pin.Url)).Append("</span></a>");
        sb.Append("<div class=\"actions\">");
        if (index > 0) sb.Append("<button type=\"button\" class=\"act\" data-act=\"move\" data-from=\"").Append(index).Append("\" data-to=\"").Append(index - 1).Append("\" title=\"Move left\">\u2190</button>");
        if (index < total - 1) sb.Append("<button type=\"button\" class=\"act\" data-act=\"move\" data-from=\"").Append(index).Append("\" data-to=\"").Append(index + 1).Append("\" title=\"Move right\">\u2192</button>");
        sb.Append("<button type=\"button\" class=\"act\" data-act=\"edit\" data-idx=\"").Append(index).Append("\" data-title=\"").Append(H(pin.Title)).Append("\" data-url=\"").Append(H(pin.Url)).Append("\" title=\"Edit pin\">\u270e</button>");
        sb.Append("<button type=\"button\" class=\"act\" data-act=\"remove\" data-idx=\"").Append(index).Append("\" title=\"Unpin\">\u00d7</button>");
        sb.Append("</div></div>");
        return sb.ToString();
    }

    static string MostUsedTile(Visits.Entry v)
    {
        var site = v.Site; var name = v.Title.Length > 0 ? v.Title : site;
        var sb = new StringBuilder();
        sb.Append("<div class=\"tile-wrap\">");
        sb.Append("<a class=\"tile\" href=\"").Append(H(v.Url)).Append("\" title=\"").Append(H(name + "\n" + v.Url)).Append("\">");
        sb.Append("<span class=\"ico\">").Append(H(IconLetter(v.Url, v.Title).ToString())).Append("</span>");
        sb.Append("<span class=\"name\">").Append(H(name.Length > 34 ? name.Substring(0, 33) + "\u2026" : name)).Append("</span>");
        sb.Append("<span class=\"site\">").Append(H(site)).Append("</span></a>");
        sb.Append("<div class=\"actions\"><button type=\"button\" class=\"act\" data-act=\"hide-site\" data-site=\"").Append(H(site)).Append("\" title=\"Hide ").Append(H(site)).Append(" from Most used permanently\">\u00d7</button></div>");
        sb.Append("</div>");
        return sb.ToString();
    }

    public static string Build()
    {
        var p = Theme.Current;
        var pins = AppState.HomePins.Items.ToList();
        var bm = AppState.Bookmarks.Items.ToList();
        bool showMostUsed = AppState.ShowMostUsed;
        var top = showMostUsed
            ? AppState.Visits.Top(40)
                .Where(v => !AppState.MostUsedBlocked.IsBlocked(v.Site) && !bm.Any(b => SiteKey.Of(b.Url) == v.Site) && !pins.Any(x => SiteKey.Of(x.Url) == v.Site))
                .Take(12).ToList()
            : new List<Visits.Entry>();
        var engine = SearchEngines.Get(AppState.SearchEngine);
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>New tab</title><style>");
        sb.Append("html,body{margin:0;background:" + Css(p.Window) + ";color:" + Css(p.Text) + ";font:14px 'Segoe UI',system-ui,sans-serif}");
        sb.Append(".wrap{max-width:980px;margin:0 auto;padding:42px 24px}");
        sb.Append("h1{font-size:22px;font-weight:600;margin:0 0 18px;color:" + Css(p.Header) + "}");
        sb.Append("form#f{display:flex;gap:8px;margin-bottom:28px}");
        sb.Append("input{font:inherit;padding:9px 12px;border-radius:8px;border:1px solid " + Css(p.ButtonBorder) + ";background:" + Css(p.Input) + ";color:" + Css(p.InputText) + ";outline:none}");
        sb.Append("form#f input{flex:1;font-size:16px;padding:10px 14px}");
        sb.Append("input:focus{border-color:" + Css(p.Accent) + "}");
        sb.Append("button{font:inherit;padding:8px 14px;border-radius:8px;border:1px solid " + Css(p.ButtonBorder) + ";background:" + Css(p.Button) + ";color:" + Css(p.Text) + ";cursor:pointer}");
        sb.Append("button:hover{background:" + Css(p.Hover) + "}");
        sb.Append(".sec-head{display:flex;align-items:center;justify-content:space-between;margin:24px 0 10px;gap:8px}");
        sb.Append("h2{font-size:13px;text-transform:uppercase;letter-spacing:.06em;color:" + Css(p.DimText) + ";margin:0;font-weight:600}");
        sb.Append(".sec-btn{font-size:12px;padding:4px 10px;border-radius:6px}");
        sb.Append(".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(160px,1fr));gap:10px}");
        sb.Append(".tile-wrap{position:relative}.tile-wrap.drag-over .tile{border-color:" + Css(p.Accent) + ";border-width:2px}");
        sb.Append(".tile{display:flex;flex-direction:column;gap:4px;padding:12px;border-radius:10px;background:" + Css(p.Panel) + ";border:1px solid " + Css(p.Border) + ";color:inherit;text-decoration:none;min-width:0;box-sizing:border-box}");
        sb.Append(".tile:hover{background:" + Css(p.Hover) + "}");
        sb.Append(".actions{position:absolute;top:6px;right:6px;display:flex;gap:3px;opacity:0;transition:none}");
        sb.Append(".tile-wrap:hover .actions,.tile-wrap:focus-within .actions{opacity:1}");
        sb.Append(".act{padding:1px 5px;font-size:11px;line-height:1.3;border-radius:5px;background:" + Css(p.Window) + ";border:1px solid " + Css(p.ButtonBorder) + ";color:" + Css(p.Text) + "}");
        sb.Append(".ico{width:30px;height:30px;border-radius:8px;background:" + Css(p.Accent) + ";color:" + Css(p.Dark ? p.Window : Color.White) + ";display:flex;align-items:center;justify-content:center;font-weight:700}");
        sb.Append(".name{font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.site{font-size:12px;color:" + Css(p.DimText) + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}");
        sb.Append(".empty{color:" + Css(p.DimText) + ";font-size:13px}.foot{margin-top:36px;font-size:12px;color:" + Css(p.DimText) + "}");
        sb.Append(".modal-bg{display:none;position:fixed;inset:0;background:rgba(0,0,0,.45);align-items:center;justify-content:center;z-index:20}");
        sb.Append(".modal-bg.open{display:flex}.modal{background:" + Css(p.Panel) + ";border:1px solid " + Css(p.Border) + ";border-radius:10px;padding:18px;width:380px;max-width:90vw;display:flex;flex-direction:column;gap:10px}");
        sb.Append(".modal h3{margin:0;font-size:16px;color:" + Css(p.Header) + "}.modal label{font-size:12px;color:" + Css(p.DimText) + "}.modal input{width:100%;box-sizing:border-box}");
        sb.Append(".modal-row{display:flex;justify-content:flex-end;gap:8px;margin-top:4px}");
        sb.Append("</style></head><body><div class=\"wrap\"><h1>Lean Browser</h1>");
        sb.Append("<form id=\"f\"><input id=\"q\" autofocus autocomplete=\"off\" placeholder=\"Search " + H(engine.Name) + " or type an address\"><button>Go</button></form>");

        // --- Dedicated Pinned shortcuts ---
        sb.Append("<div class=\"sec-head\"><h2>Pinned shortcuts</h2><button type=\"button\" class=\"sec-btn\" id=\"addPinBtn\">+ Add pin</button></div>");
        if (pins.Count == 0) sb.Append("<div class=\"empty\">No pinned shortcuts yet. Click \"+ Add pin\" here, or use \"Pin to Home screen\" on any open tab.</div>");
        else { sb.Append("<div class=\"grid\" id=\"pinsGrid\">"); for (int i = 0; i < pins.Count; i++) sb.Append(PinTile(pins[i], i, pins.Count)); sb.Append("</div>"); }

        // --- Bookmarks ---
        sb.Append("<div class=\"sec-head\"><h2>Bookmarks</h2></div>");
        if (bm.Count == 0) sb.Append("<div class=\"empty\">No bookmarks yet. Press Ctrl+D on a page to add one.</div>");
        else { sb.Append("<div class=\"grid\">"); foreach (var b in bm.Take(24)) sb.Append(Tile(b.Url, b.Title, b.Folder)); sb.Append("</div>"); }

        // --- Most used ---
        sb.Append("<div class=\"sec-head\"><h2>Most used</h2><div style=\"display:flex;gap:6px\">");
        if (AppState.MostUsedBlocked.Items.Count > 0 && showMostUsed)
            sb.Append("<button type=\"button\" class=\"sec-btn\" id=\"restoreHiddenSitesBtn\">Restore " + AppState.MostUsedBlocked.Items.Count + " hidden</button>");
        sb.Append("<button type=\"button\" class=\"sec-btn\" id=\"toggleMostUsedBtn\">" + (showMostUsed ? "Hide Most used" : "Show Most used") + "</button></div></div>");
        if (!showMostUsed) sb.Append("<div class=\"empty\">Most used is hidden. Click \"Show Most used\" above to turn it back on.</div>");
        else if (top.Count == 0) sb.Append("<div class=\"empty\">Sites you visit often will appear here.</div>");
        else { sb.Append("<div class=\"grid\">"); foreach (var v in top) sb.Append(MostUsedTile(v)); sb.Append("</div>"); }

        sb.Append("<div class=\"foot\">StandingInRed Studios. Local only — pins, bookmarks and history stay on this PC; nothing is fetched or tracked.</div></div>");

        // --- Inline modal for Add / Edit pin ---
        sb.Append("<div class=\"modal-bg\" id=\"pinModal\"><form class=\"modal\" id=\"pinForm\"><h3 id=\"pinModalTitle\">Add pinned shortcut</h3>");
        sb.Append("<label for=\"pinTitle\">Name</label><input id=\"pinTitle\" placeholder=\"e.g. YouTube\" autocomplete=\"off\">");
        sb.Append("<label for=\"pinUrl\">Address (URL)</label><input id=\"pinUrl\" placeholder=\"https://...\" required autocomplete=\"off\">");
        sb.Append("<div class=\"modal-row\"><button type=\"button\" id=\"pinCancel\">Cancel</button><button type=\"submit\">Save</button></div></form></div>");

        var tmpl = engine.WebUrl.Replace("\\", "\\\\").Replace("'", "\\'");
        sb.Append("<script>(function(){");
        sb.Append("function post(obj){try{if(window.CefSharp&&CefSharp.PostMessage)CefSharp.PostMessage(JSON.stringify(Object.assign({kind:'ntp'},obj)));}catch(e){}}");
        sb.Append("document.getElementById('f').addEventListener('submit',function(e){e.preventDefault();var q=document.getElementById('q').value.trim();if(!q)return;" +
                  "var looksUrl=/^[a-z][a-z0-9+.-]*:\\/\\//i.test(q)||(/^[^\\s]+\\.[a-z]{2,}(\\/.*)?$/i.test(q)&&q.indexOf(' ')<0);" +
                  "location.href=looksUrl?(/^[a-z][a-z0-9+.-]*:\\/\\//i.test(q)?q:'https://'+q):'" + tmpl + "'.replace('{q}',encodeURIComponent(q));});");
        sb.Append("var modal=document.getElementById('pinModal'),mTitle=document.getElementById('pinModalTitle'),inTitle=document.getElementById('pinTitle'),inUrl=document.getElementById('pinUrl'),editIdx=-1;");
        sb.Append("function openModal(idx,t,u){editIdx=idx;mTitle.textContent=idx<0?'Add pinned shortcut':'Edit pinned shortcut';inTitle.value=t||'';inUrl.value=u||'https://';modal.classList.add('open');inTitle.focus();}");
        sb.Append("function closeModal(){modal.classList.remove('open');}");
        sb.Append("document.getElementById('addPinBtn').addEventListener('click',function(){openModal(-1,'','https://');});");
        sb.Append("document.getElementById('pinCancel').addEventListener('click',closeModal);");
        sb.Append("modal.addEventListener('click',function(e){if(e.target===modal)closeModal();});");
        sb.Append("document.getElementById('pinForm').addEventListener('submit',function(e){e.preventDefault();var u=inUrl.value.trim();if(!u||u==='https://')return;var t=inTitle.value.trim();closeModal();if(editIdx<0)post({action:'add-pin',title:t,url:u});else post({action:'edit-pin',index:editIdx,title:t,url:u});});");
        sb.Append("document.getElementById('toggleMostUsedBtn').addEventListener('click',function(){post({action:'toggle-most-used',show:" + (showMostUsed ? "false" : "true") + "});});");
        sb.Append("var rh=document.getElementById('restoreHiddenSitesBtn');if(rh)rh.addEventListener('click',function(){post({action:'clear-most-used-blocklist'});});");
        sb.Append("document.addEventListener('click',function(e){var b=e.target&&e.target.closest&&e.target.closest('button.act');if(!b)return;e.preventDefault();e.stopPropagation();var a=b.getAttribute('data-act');" +
                  "if(a==='move')post({action:'move-pin',from:Number(b.getAttribute('data-from')),to:Number(b.getAttribute('data-to'))});" +
                  "else if(a==='edit')openModal(Number(b.getAttribute('data-idx')),b.getAttribute('data-title'),b.getAttribute('data-url'));" +
                  "else if(a==='remove')post({action:'remove-pin',index:Number(b.getAttribute('data-idx'))});" +
                  "else if(a==='hide-site')post({action:'hide-most-used-site',site:b.getAttribute('data-site')});});");
        sb.Append("var dragFrom=-1,grid=document.getElementById('pinsGrid');if(grid){grid.addEventListener('dragstart',function(e){var w=e.target.closest('.pin-wrap');if(!w)return;dragFrom=Number(w.getAttribute('data-idx'));e.dataTransfer.effectAllowed='move';});" +
                  "grid.addEventListener('dragover',function(e){var w=e.target.closest('.pin-wrap');if(!w||dragFrom<0)return;e.preventDefault();w.classList.add('drag-over');});" +
                  "grid.addEventListener('dragleave',function(e){var w=e.target.closest('.pin-wrap');if(w)w.classList.remove('drag-over');});" +
                  "grid.addEventListener('drop',function(e){var w=e.target.closest('.pin-wrap');if(!w||dragFrom<0)return;e.preventDefault();w.classList.remove('drag-over');var to=Number(w.getAttribute('data-idx'));if(to!==dragFrom)post({action:'move-pin',from:dragFrom,to:to});dragFrom=-1;});}");
        sb.Append("})();</script>");
        sb.Append("</body></html>");
        return sb.ToString();
    }
}

/// <summary>"This tab crashed" page (lean://crashed/?u=...&amp;r=...), shown instead of a blank white page when a tab's renderer
/// stops (e.g. out of memory). Reload is a plain link back to the page, so it works with no script bridge. Themed, static
/// (no animation).</summary>
static class CrashedPage
{
    public const string Prefix = "lean://crashed/";
    public static bool IsCrashed(string? url) => (url ?? "").StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
    public static string For(string url, string reason, bool autoTried) => Prefix + "?u=" + Uri.EscapeDataString(url) + "&r=" + Uri.EscapeDataString(reason) + (autoTried ? "&a=1" : "");

    public static string Query(string url, string key)
    {
        int q = url.IndexOf('?'); if (q < 0) return "";
        foreach (var part in url.Substring(q + 1).Split('&'))
        {
            int eq = part.IndexOf('='); if (eq < 0) continue;
            if (part.Substring(0, eq) == key) try { return Uri.UnescapeDataString(part.Substring(eq + 1)); } catch { return ""; }
        }
        return "";
    }

    public static string OriginalUrl(string crashUrl) => Query(crashUrl, "u");

    public static string Build(string crashUrl)
    {
        var p = Theme.Current;
        var u = OriginalUrl(crashUrl);
        if (!(u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || NewTabPage.IsNewTab(u))) u = NewTabPage.Url;
        var reason = Query(crashUrl, "r");
        bool auto = Query(crashUrl, "a") == "1";
        string C(Color c) => NewTabPage.Css(c); string H(string s) => NewTabPage.H(s);
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>This tab crashed</title><style>");
        sb.Append("html,body{margin:0;background:" + C(p.Window) + ";color:" + C(p.Text) + ";font:14px 'Segoe UI',system-ui,sans-serif}");
        sb.Append(".wrap{max-width:640px;margin:0 auto;padding:72px 24px}h1{font-size:22px;font-weight:600;margin:0 0 12px;color:" + C(p.Header) + "}");
        sb.Append("p{line-height:1.5;margin:0 0 12px}.dim{color:" + C(p.DimText) + ";font-size:12px;word-break:break-all}");
        sb.Append("a.btn{display:inline-block;margin:10px 0 18px;padding:10px 22px;border-radius:8px;border:1px solid " + C(p.ButtonBorder) + ";background:" + C(p.Button) + ";color:" + C(p.Text) + ";text-decoration:none;font-weight:600}");
        sb.Append("a.btn:hover{background:" + C(p.Hover) + "}</style></head><body><div class=\"wrap\">");
        sb.Append("<h1>This tab crashed</h1>");
        sb.Append("<p>" + H(reason.Length > 0 ? "Reason: " + reason + "." : "The page stopped working.") + "</p>");
        if (auto) sb.Append("<p>Lean Browser already reloaded it once by itself, and it crashed again soon after, so it has stopped here instead of trying again.</p>");
        sb.Append("<a class=\"btn\" id=\"reload\" href=\"" + H(u) + "\">Reload</a>");
        sb.Append("<p class=\"dim\">" + H(u) + "</p>");
        sb.Append("<p class=\"dim\">Details are in Menu &gt; Diagnostics (area: crash).</p></div></body></html>");
        return sb.ToString();
    }
}
