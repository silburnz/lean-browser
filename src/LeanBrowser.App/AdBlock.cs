using CefSharp;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Ad and tracker blocking. Main engine: Brave's adblock-rust (lbadblock.dll) with Brave's default list set,
/// uBO + Brave scriptlet resources and cosmetic filtering. The 0.2 C# engine is kept only as a fallback if the DLL can't load.
/// Lists refresh every 24 h; the built engine is cached (serialized) so start-up doesn't re-parse 180k rules.</summary>
static class AdBlock
{
    /// <summary>Brave's "Brave Default Adblock Filters" + "Brave Default Privacy Filters" + "Brave First Party Adblock Filters"
    /// (brave/adblock-resources list_catalog.json, Dec 2026), minus the Android/iOS-only lists.</summary>
    public static readonly (string Name, string Url)[] Lists =
    {
        ("ubo-filters", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt"),
        ("ubo-2020", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters-2020.txt"),
        ("ubo-2021", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters-2021.txt"),
        ("ubo-2022", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters-2022.txt"),
        ("ubo-2023", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters-2023.txt"),
        ("ubo-2024", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters-2024.txt"),
        ("ubo-2025", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters-2025.txt"),
        ("ubo-2026", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters-2026.txt"),
        ("ubo-general", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters-general.txt"),
        ("ubo-badware", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/badware.txt"),
        ("ubo-resource-abuse", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/resource-abuse.txt"),
        ("ubo-unbreak", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/unbreak.txt"),
        ("ubo-quick-fixes", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/quick-fixes.txt"),
        ("ubo-link-shorteners", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/ubo-link-shorteners.txt"),
        ("ubo-privacy", "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/privacy.txt"),
        ("easylist", "https://easylist.to/easylist/easylist.txt"),
        ("easyprivacy", "https://easylist.to/easylist/easyprivacy.txt"),
        ("urlhaus", "https://malware-filter.gitlab.io/malware-filter/urlhaus-filter-agh-online.txt"),
        ("brave-unbreak-legacy", "https://raw.githubusercontent.com/brave/adblock-lists/master/brave-unbreak.txt"),
        ("brave-specific", "https://raw.githubusercontent.com/brave/adblock-lists/master/brave-lists/brave-specific.txt"),
        ("brave-social", "https://raw.githubusercontent.com/brave/adblock-lists/master/brave-lists/brave-social.txt"),
        ("brave-unbreak", "https://raw.githubusercontent.com/brave/adblock-lists/master/brave-lists/brave-unbreak.txt"),
        ("brave-sugarcoat", "https://raw.githubusercontent.com/brave/adblock-lists/master/brave-lists/brave-sugarcoat.txt"),
        ("brave-firstparty", "https://raw.githubusercontent.com/brave/adblock-lists/master/brave-lists/brave-firstparty.txt"),
        ("brave-firstparty-regional", "https://raw.githubusercontent.com/brave/adblock-lists/master/brave-lists/brave-firstparty-regional.txt"),
        ("peter-lowe", "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0&mimetype=plaintext"),
    };

    static volatile RustEngine? _rust;
    static volatile FilterEngine? _fallback;
    static string _rustVersion = "";
    static readonly Dictionary<string, (string Script, string Exceptions)> _hostCache = new();
    public static string Status { get; private set; } = "Filter lists not loaded yet";
    public static string EngineName { get; private set; } = "none";
    public static event EventHandler? Updated;

    /// <summary>Shipped next to the exe: uBlock Origin scriptlets + redirect resources + Brave's own resources (adblock-rust Resource JSON).</summary>
    static string ResourcesPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "adblock-resources.json");

    public static void StartBackgroundUpdate(bool force = false) => Task.Run(() => UpdateAsync(force));

    static async Task UpdateAsync(bool force)
    {
        try
        {
            if (_rust == null && _fallback == null) Build("cached");
            int fetched = 0, failed = 0;
            foreach (var (name, url) in Lists)
            {
                var path = ListPath(name);
                if (!force && File.Exists(path) && (DateTime.Now - File.GetLastWriteTime(path)).TotalHours < 24) continue;
                try
                {
                    var text = await AppState.Http.GetStringAsync(url).ConfigureAwait(false);
                    if (text.Length > 100 && !text.TrimStart().StartsWith("<")) { AppPaths.WriteText(path, text); fetched++; }
                    else failed++;
                }
                catch { failed++; }
            }
            if (fetched > 0 || (_rust == null && _fallback == null)) Build(failed > 0 ? $"{failed} list(s) failed to download" : "up to date");
            else Status = Status.Replace("(cached)", "(up to date)");
        }
        catch (Exception ex) { Status = "Filter update failed: " + ex.Message; AppState.LogCrash(ex); }
    }

    static string ListPath(string name) => Path.Combine(AppPaths.Lists, name + ".txt");

    static void Build(string note)
    {
        var present = Lists.Where(l => File.Exists(ListPath(l.Name))).ToList();
        if (present.Count == 0) { Status = "Downloading filter lists..."; return; }
        try { BuildRust(present, note); return; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            AppState.LogCrash(ex);
        }
        BuildFallback(present, note);
    }

    static void BuildRust(List<(string Name, string Url)> present, string note)
    {
        if (_rustVersion.Length == 0) _rustVersion = RustEngine.Version(); // throws if the DLL can't load
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // Cache key: DLL version + list file times. A stale or foreign cache simply fails to deserialize and is rebuilt.
        var stamp = _rustVersion + "|" + string.Join("|", present.Select(l => l.Name + "=" + File.GetLastWriteTimeUtc(ListPath(l.Name)).Ticks));
        var cachePath = Path.Combine(AppPaths.Lists, "brave-engine.dat");
        var stampPath = cachePath + ".stamp";
        RustEngine? e = null; string how = "built";
        if (File.Exists(cachePath) && File.Exists(stampPath) && AppPaths.ReadText(stampPath) == stamp)
        {
            try { e = RustEngine.FromSerialized(File.ReadAllBytes(cachePath)); how = "from cache"; } catch { e = null; }
        }
        if (e == null)
        {
            var sb = new System.Text.StringBuilder(8 << 20);
            foreach (var (name, _) in present) sb.Append(AppPaths.ReadText(ListPath(name))).Append('\n');
            e = RustEngine.FromLists(sb.ToString());
            try { File.WriteAllBytes(cachePath, e.Serialize()); AppPaths.WriteText(stampPath, stamp); } catch { }
        }
        int res = File.Exists(ResourcesPath) ? e.UseResources(File.ReadAllText(ResourcesPath)) : 0;
        var old = _rust; _rust = e; _fallback = null;
        lock (_hostCache) _hostCache.Clear();
        old?.Dispose();
        EngineName = "Brave adblock-rust";
        Status = $"Brave engine (adblock-rust): {present.Count}/{Lists.Length} lists, {(res > 0 ? res + " scriptlet/redirect resources" : "NO scriptlet resources")}, {how} in {sw.ElapsedMilliseconds} ms ({note})";
        Updated?.Invoke(null, EventArgs.Empty);
    }

    static void BuildFallback(List<(string Name, string Url)> present, string note)
    {
        var e = new FilterEngine();
        foreach (var (name, _) in present) e.Load(AppPaths.ReadText(ListPath(name)));
        _fallback = e; EngineName = "fallback (built-in)";
        Status = $"FALLBACK engine (lbadblock.dll didn't load): {present.Count} lists, {e.NetworkRuleCount:N0} network + {e.CosmeticRuleCount:N0} cosmetic rules, no scriptlets ({note})";
        Updated?.Invoke(null, EventArgs.Empty);
    }

    // ---------------- per-request / per-page API used by CefTab ----------------

    public readonly struct Verdict
    {
        public readonly bool Block; public readonly string? RedirectDataUrl; public readonly string? RewrittenUrl;
        public Verdict(bool block, string? redirect, string? rewritten) { Block = block; RedirectDataUrl = redirect; RewrittenUrl = rewritten; }
    }

    public static Verdict Check(string url, string pageUrl, ResourceType type)
    {
        var rust = _rust;
        if (rust != null)
        {
            var kind = RustType(type);
            int code = rust.ShouldBlock(url, pageUrl, kind);
            if (code == 0) return default;
            if (code == 1) return new Verdict(true, null, null);
            var j = Json.Obj(rust.CheckJson(url, pageUrl, kind));
            if (j == null) return new Verdict(code == 2, null, null);
            return new Verdict(code == 2, j.TryGetValue("redirect", out var r) ? r as string : null, j.TryGetValue("rewritten", out var w) ? w as string : null);
        }
        var fb = _fallback;
        if (fb != null && fb.ShouldBlock(url, pageUrl, FallbackKind(type))) return new Verdict(true, null, null);
        return default;
    }

    /// <summary>The document-start script for a page on this URL's host (scriptlets + cosmetic CSS + procedural filters), or null.</summary>
    public static string? PageScript(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
        var host = u.Host;
        var rust = _rust;
        if (rust != null)
        {
            lock (_hostCache) if (_hostCache.TryGetValue(host, out var c)) return c.Script;
            var j = Json.Obj(rust.CosmeticJson(url));
            if (j == null) return null;
            var script = BuildScript(host, j);
            var exc = Json.Serialize(j.TryGetValue("exceptions", out var x) ? x : Array.Empty<string>());
            lock (_hostCache) { if (_hostCache.Count > 300) _hostCache.Clear(); _hostCache[host] = (script, exc); }
            return script;
        }
        var fb = _fallback;
        if (fb != null) { var css = fb.CosmeticCss(url, includeGeneric: true); return css.Length > 0 ? Inject.CosmeticScript(css) : null; }
        return null;
    }

    /// <summary>Same composition as tests/youtube-verify.mjs compose(): host guard, config JSON, then the engine's injected_script.</summary>
    public static string BuildScript(string host, Dictionary<string, object> cosmetic)
    {
        object hide = cosmetic.TryGetValue("hide_selectors", out var h) ? h : Array.Empty<string>();
        object proc = cosmetic.TryGetValue("procedural_actions", out var p) ? p : Array.Empty<string>();
        bool generichide = cosmetic.TryGetValue("generichide", out var g) && g is bool b && b;
        var scriptlets = cosmetic.TryGetValue("injected_script", out var s) ? s as string ?? "" : "";
        var cfg = Json.Serialize(new Dictionary<string, object> { ["hide"] = hide, ["proc"] = proc, ["generichide"] = generichide });
        return Inject.Resource("inject/adblock.js")
            .Replace("__LB_HOST__", Json.Serialize(host))
            .Replace("__LB_CONFIG__", cfg)
            .Replace("__LB_SCRIPTLETS__", scriptlets);
    }

    /// <summary>Generic class/id hiding rules for classes and ids the page reported. Returns a JSON array of selectors.</summary>
    public static string HiddenSelectors(string frameUrl, object classes, object ids)
    {
        var rust = _rust; if (rust == null) return "[]";
        string exc = "[]";
        if (Uri.TryCreate(frameUrl, UriKind.Absolute, out var u)) { PageScript(frameUrl); lock (_hostCache) if (_hostCache.TryGetValue(u.Host, out var c)) exc = c.Exceptions; }
        return rust.HiddenJson(Json.Serialize(classes), Json.Serialize(ids), exc);
    }

    static string RustType(ResourceType t) => t switch
    {
        ResourceType.MainFrame => "document",
        ResourceType.SubFrame => "sub_frame",
        ResourceType.Script or ResourceType.Worker or ResourceType.SharedWorker or ResourceType.ServiceWorker => "script",
        ResourceType.Stylesheet => "stylesheet",
        ResourceType.Image or ResourceType.Favicon => "image",
        ResourceType.Media => "media",
        ResourceType.FontResource => "font",
        ResourceType.Xhr => "xmlhttprequest",
        ResourceType.Ping => "ping",
        ResourceType.CspReport => "csp_report",
        ResourceType.Object or ResourceType.PluginResource => "object",
        _ => "other",
    };

    static RequestKind FallbackKind(ResourceType t) => t switch
    {
        ResourceType.MainFrame => RequestKind.Document,
        ResourceType.SubFrame => RequestKind.Subdocument,
        ResourceType.Script or ResourceType.Worker or ResourceType.SharedWorker or ResourceType.ServiceWorker => RequestKind.Script,
        ResourceType.Stylesheet => RequestKind.Stylesheet,
        ResourceType.Image or ResourceType.Favicon => RequestKind.Image,
        ResourceType.Media => RequestKind.Media,
        ResourceType.FontResource => RequestKind.Font,
        ResourceType.Xhr => RequestKind.Xhr,
        ResourceType.Ping or ResourceType.CspReport => RequestKind.Ping,
        _ => RequestKind.Other,
    };
}
