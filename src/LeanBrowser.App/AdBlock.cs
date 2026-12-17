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
    const int MaxHostCache = 64;
    static readonly Dictionary<string, (string Script, string Exceptions, int Scriptlets, bool HasScriptlets, long Used)> _hostCache = new();
    static long _hostCacheTick;
    public static int ListsLoaded { get; private set; }
    public static int ListsTotal => Lists.Length;
    public static int ResourceCount { get; private set; }
    public static long RuleLines { get; private set; }
    public static string LastListReport { get; private set; } = "";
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
                    // Some lists are legitimately tiny (brave-lists/brave-unbreak.txt is a 24-byte header), so only reject HTML error pages.
                    if (!text.TrimStart().StartsWith("<")) { AppPaths.WriteText(path, text); fetched++; AdLog.Write($"list {name}: downloaded {text.Length:N0} chars"); }
                    else { failed++; AdLog.Write($"list {name}: FAILED, got an HTML page instead of a filter list ({url})"); }
                }
                catch (Exception ex) { failed++; AdLog.Write($"list {name}: FAILED {ex.GetType().Name}: {ex.Message} ({url})"); }
            }
            if (fetched > 0 || (_rust == null && _fallback == null)) Build(failed > 0 ? $"{failed} list(s) failed to download" : "up to date");
            else Status = Status.Replace("(cached)", "(up to date)");
        }
        catch (Exception ex) { Status = "Filter update failed: " + ex.Message; AdLog.Write("update failed: " + ex); AppState.LogCrash(ex); }
    }

    static string ListPath(string name) => Path.Combine(AppPaths.Lists, name + ".txt");

    static void Build(string note)
    {
        var present = Lists.Where(l => File.Exists(ListPath(l.Name))).ToList();
        if (present.Count == 0) { Status = "Downloading filter lists..."; return; }
        try { BuildRust(present, note); return; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            AdLog.Write("lbadblock.dll could not be used: " + ex.GetType().Name + ": " + ex.Message + " | LoadLibrary: " + ProbeDll());
            AppState.LogCrash(ex);
        }
        BuildFallback(present, note);
    }

    [System.Runtime.InteropServices.DllImport("kernel32", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr LoadLibraryW(string path);

    /// <summary>Loads the DLL by full path to get the real Win32 error code (126 = a dependency is missing, 193 = wrong bitness).</summary>
    static string ProbeDll()
    {
        var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lbadblock.dll");
        if (!File.Exists(path)) return "file not found: " + path;
        var h = LoadLibraryW(path);
        return h != IntPtr.Zero ? "loads fine by path" : "Win32 error " + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + " for " + path;
    }

    static void BuildRust(List<(string Name, string Url)> present, string note)
    {
        if (_rustVersion.Length == 0) { _rustVersion = RustEngine.Version(); AdLog.Write("loaded " + _rustVersion + " from " + AppDomain.CurrentDomain.BaseDirectory); } // throws if the DLL can't load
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
        int dropped = 0;
        int res = File.Exists(ResourcesPath) ? e.UseResources(BotProtection.DropResources(File.ReadAllText(ResourcesPath), out dropped)) : 0;
        if (dropped > 0) AdLog.Write("dropped " + dropped + " Brave-only scriptlet resource(s): " + string.Join(", ", BotProtection.DroppedResources));
        if (res <= 0) AdLog.Write("scriptlet resources NOT loaded (" + (File.Exists(ResourcesPath) ? "parse error" : "missing file") + "): " + ResourcesPath);
        ResourceCount = Math.Max(0, res); ListsLoaded = present.Count;
        RuleLines = present.Sum(l => { try { return (long)File.ReadLines(ListPath(l.Name)).Count(x => x.Length > 0 && x[0] != '!' && x[0] != '['); } catch { return 0L; } });
        var old = _rust; _rust = e; _fallback = null;
        lock (_hostCache) _hostCache.Clear();
        old?.Dispose();
        // Reclaim temporary LOH buffers (filter list text, serialized bytes, resources JSON) right after engine build/load.
        long beforeMb = GC.GetTotalMemory(false) / (1024 * 1024);
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        long afterMb = GC.GetTotalMemory(true) / (1024 * 1024);
        Diag.Log("perf", "adblock build reclaimed managed heap: " + beforeMb + " MB -> " + afterMb + " MB (host cache cap " + MaxHostCache + ")");
        EngineName = "Brave adblock-rust";
        Status = $"Brave engine (adblock-rust): {present.Count}/{Lists.Length} lists, {RuleLines:N0} rules, {(res > 0 ? res + " scriptlet/redirect resources" : "NO scriptlet resources")}, {how} in {sw.ElapsedMilliseconds} ms ({note})";
        var missing = Lists.Where(l => !File.Exists(ListPath(l.Name))).Select(l => l.Name).ToList();
        LastListReport = missing.Count == 0 ? "all lists present" : "missing: " + string.Join(", ", missing);
        AdLog.Write(Status + " | " + LastListReport);
        Updated?.Invoke(null, EventArgs.Empty);
    }

    static void BuildFallback(List<(string Name, string Url)> present, string note)
    {
        var e = new FilterEngine();
        foreach (var (name, _) in present) e.Load(AppPaths.ReadText(ListPath(name)));
        _fallback = e; EngineName = "fallback (built-in)";
        ListsLoaded = present.Count; ResourceCount = 0; RuleLines = e.NetworkRuleCount + e.CosmeticRuleCount;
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

    /// <summary>The page script for this URL's host (scriptlets + cosmetic CSS + procedural filters) with the VIA placeholder
    /// still in it, or null. Use AdblockScript.WithVia before running it.</summary>
    public static string? PageScript(string url) => PageInfo(url)?.Script;

    public sealed class HostInfo { public string Script = ""; public int Scriptlets; public string Exceptions = "[]"; }

    public static HostInfo? PageInfo(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
        var host = u.Host;
        var rust = _rust;
        if (rust != null)
        {
            lock (_hostCache) if (_hostCache.TryGetValue(host, out var c)) { _hostCache[host] = (c.Script, c.Exceptions, c.Scriptlets, c.HasScriptlets, ++_hostCacheTick); return new HostInfo { Script = c.Script, Scriptlets = c.Scriptlets, Exceptions = c.Exceptions }; }
            var j = Json.Obj(rust.CosmeticJson(url));
            if (j == null) { AdLog.Write("cosmetic JSON for " + host + " could not be parsed"); return null; }
            var script = AdblockScript.Compose(Inject.Resource("inject/adblock.js"), host, j, out int n);
            var exc = Json.Serialize(j.TryGetValue("exceptions", out var x) && x != null ? x : Array.Empty<string>());
            lock (_hostCache)
            {
                if (_hostCache.Count >= MaxHostCache)
                {
                    string? oldest = null; long minTick = long.MaxValue;
                    foreach (var kv in _hostCache) if (kv.Value.Used < minTick) { minTick = kv.Value.Used; oldest = kv.Key; }
                    if (oldest != null) _hostCache.Remove(oldest);
                }
                _hostCache[host] = (script, exc, n, n > 0, ++_hostCacheTick);
            }
            return new HostInfo { Script = script, Scriptlets = n, Exceptions = exc };
        }
        var fb = _fallback;
        if (fb != null) { var css = fb.CosmeticCss(url, includeGeneric: true); return css.Length > 0 ? new HostInfo { Script = Inject.CosmeticScript(css) } : null; }
        return null;
    }

    /// <summary>Generic class/id hiding rules for classes and ids the page reported. Returns a JSON array of selectors.</summary>
    public static string HiddenSelectors(string frameUrl, object classes, object ids)
    {
        var rust = _rust; if (rust == null) return "[]";
        string exc = "[]";
        var info = PageInfo(frameUrl); if (info != null) exc = info.Exceptions;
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
