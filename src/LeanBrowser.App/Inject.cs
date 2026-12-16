using System.Reflection;
using System.Text;

namespace LeanBrowser.App;

/// <summary>Builds the page script for normal/private tabs from the embedded, ported extension files.</summary>
static class Inject
{
    static readonly Dictionary<string, string> Cache = new();

    /// <summary>Name of CefSharp's page-side bridge object, random per run (letters only, lower case so its methods are
    /// lower case: postMessage). The default names window.CefSharp / window.cefSharp exist on every page and are a well-known
    /// sign of an embedded browser that bot checks look for, so they are never created.</summary>
    public static readonly string BridgeName = MakeBridgeName();
    static string MakeBridgeName()
    {
        var b = new byte[10]; using (var g = System.Security.Cryptography.RandomNumberGenerator.Create()) g.GetBytes(b);
        var sb = new StringBuilder("x");
        foreach (var x in b) sb.Append((char)('a' + x % 26));
        return sb.ToString();
    }
    /// <summary>Rewrites the CefSharp.PostMessage calls in our scripts to the per-run bridge name.</summary>
    public static string Bridge(string js) => js.Replace("window.CefSharp", "window." + BridgeName).Replace("CefSharp.PostMessage", BridgeName + ".postMessage");

    public static string Resource(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var s)) return s;
            var asm = Assembly.GetExecutingAssembly();
            var full = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + name.Replace('/', '.'), StringComparison.Ordinal))
                       ?? throw new InvalidOperationException("Missing resource " + name);
            using var st = asm.GetManifestResourceStream(full)!;
            using var rd = new StreamReader(st, Encoding.UTF8);
            return Cache[name] = Bridge(rd.ReadToEnd());
        }
    }

    /// <summary>Wraps an isolated-world content script so its top-level let/const don't leak and "chrome" is the shim.</summary>
    static string Isolated(string code) => "(function(chrome){\n" + code + "\n}).call(window, window.__lb.chrome);\n";

    /// <summary>Auto Refresh (generic, any page, idle until switched on for the tab) and, only when <paramref name="totalmobile"/>
    /// is true, Job Alert and Total Filters.</summary>
    public static string PageBundle(string storeJson, bool ordersExtras = true)
    {
        var sb = new StringBuilder();
        sb.Append("(function(){ if (!/^https?:$/.test(location.protocol) || window.__lbTm) return; window.__lbTm = true;\n");
        sb.Append(Resource("inject/shim.js").Replace("__LB_STORE__", storeJson)).Append('\n');
        // Auto Refresh 1.1.1
#if STANDARD
        foreach (var f in new[] { "ar/diagnostics.js", "ar/locate-refresh.js" }) sb.Append(Isolated(Resource("inject/" + f)));
#else
        foreach (var f in new[] { "ar/diagnostics.js", "ar/locate-refresh.js", "ar/book-appt.js", "ar/filter-snapshot.js" }) sb.Append(Isolated(Resource("inject/" + f)));
#endif
        sb.Append(Isolated(Resource("inject/ar/content.js")));
        sb.Append(Resource("inject/ar/page-hook.js")).Append('\n');
        var css = Resource("inject/ar/content.css");
#if !STANDARD
        if (ordersExtras)
        {
            // Job Alert 1.2.0 (runs at document_idle in Chrome; its own code waits for DOMContentLoaded)
            sb.Append(Isolated(Resource("inject/ja/detect.js")));
            sb.Append(Isolated(Resource("inject/ja/content.js")));
            // Total Filters 0.1.2
            foreach (var f in new[] { "tf/parse.js", "tf/presets.js", "tf/safety.js", "tf/apply.js", "tf/recorder.js" }) sb.Append(Isolated(Resource("inject/" + f)));
            sb.Append(Resource("inject/tf/page-hook.js")).Append('\n');
            sb.Append("function __lbTf(){ try {\n").Append(Isolated(Resource("inject/tf/content.js"))).Append("} catch(e){} }\n");
            sb.Append("if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', __lbTf); else __lbTf();\n");
            css += "\n" + Resource("inject/ja/content.css") + "\n" + Resource("inject/tf/content.css");
        }
#endif
        sb.Append("window.__lb.addStyle(").Append(Js(css)).Append(", '__lb_tm_css');\n");
        sb.Append("})();");
        return sb.ToString();
    }

    public static string CosmeticScript(string css) =>
        "(function(){ var css=" + Js(css) + "; function add(){ var r=document.head||document.documentElement; if(!r){ setTimeout(add,10); return; } " +
        "var s=document.createElement('style'); s.id='__lb_cosmetic'; s.textContent=css; r.appendChild(s);} add(); })();";

    public static string Js(string s)
    {
        var sb = new StringBuilder(s.Length + 16).Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': break;
                case '\t': sb.Append("\\t"); break;
                case '<': sb.Append("\\u003c"); break;
                case '\u2028': sb.Append("\\u2028"); break;
                case '\u2029': sb.Append("\\u2029"); break;
                default: if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c); break;
            }
        }
        return sb.Append('"').ToString();
    }
}
