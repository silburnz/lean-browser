using System.Net;
using System.Net.Http;
using CefSharp;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Process-wide state shared by every window.</summary>
static class AppState
{
    public static KeyValueStore Settings = KeyValueStore.Parse(AppPaths.ReadText(AppPaths.Settings));
    public static SiteRules Sites = SiteRules.Parse(AppPaths.ReadText(AppPaths.SiteRules));
    public static Bookmarks Bookmarks = Bookmarks.Parse(AppPaths.ReadText(AppPaths.Bookmarks));
    public static History History = History.Parse(AppPaths.ReadText(AppPaths.History));
    public static Visits Visits = Visits.Parse(AppPaths.ReadText(AppPaths.Visits));
    public static ClosedTabs Closed = ClosedTabs.Parse(AppPaths.ReadText(AppPaths.ClosedTabs));
    public static HomePins HomePins = HomePins.Parse(AppPaths.ReadText(AppPaths.HomePins));
    public static MostUsedBlocklist MostUsedBlocked = MostUsedBlocklist.Parse(AppPaths.ReadText(AppPaths.MostUsedBlocked));
    public static event EventHandler? ZoomChanged;
    public static readonly List<MainForm> Windows = new();
    public static readonly HttpClient Http;
    public static event EventHandler? BookmarksChanged;

    static AppState()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("LeanBrowser/0.2");
    }

    public static void SaveSettings() => AppPaths.WriteText(AppPaths.Settings, Settings.Serialize());
    public static void SaveSites() => AppPaths.WriteText(AppPaths.SiteRules, Sites.Serialize());
    public static void SaveBookmarks() { AppPaths.WriteText(AppPaths.Bookmarks, Bookmarks.Serialize()); BookmarksChanged?.Invoke(null, EventArgs.Empty); }
    static DateTime _lastHistorySave;
    public static void AddHistory(string url, string title)
    {
        History.Add(url, title, DateTime.Now);
        if ((DateTime.Now - _lastHistorySave).TotalSeconds > 10) { SaveHistory(); }
    }
    /// <summary>One visit per finished page load (normal tabs only), for the new tab page's most-used tiles. Stays on this PC.</summary>
    public static void AddVisit(string url, string title) { Visits.Visit(url, title, DateTime.Now); if ((DateTime.Now - _lastVisitSave).TotalSeconds > 10) SaveVisits(); }
    static DateTime _lastVisitSave;
    public static void SaveVisits() { _lastVisitSave = DateTime.Now; AppPaths.WriteText(AppPaths.Visits, Visits.Serialize()); }
    public static void SaveClosed() => AppPaths.WriteText(AppPaths.ClosedTabs, Closed.Serialize());
    public static void SaveHomePins() => AppPaths.WriteText(AppPaths.HomePins, HomePins.Serialize());
    public static void SaveMostUsedBlocked() => AppPaths.WriteText(AppPaths.MostUsedBlocked, MostUsedBlocked.Serialize());
    public static void SaveHistory() { _lastHistorySave = DateTime.Now; AppPaths.WriteText(AppPaths.History, History.Serialize()); }

    public static string SearchEngine { get => Settings.Get("search.engine", "duckduckgo"); set { Settings.Set("search.engine", value); SaveSettings(); } }
    public static bool ImagesMode { get => Settings.GetBool("search.images", false); set { Settings.Set("search.images", value); SaveSettings(); } }
    public static string ReverseImageEngine { get => Settings.Get("search.reverse", "lens"); set { Settings.Set("search.reverse", value); SaveSettings(); } }
    public static bool ApptLinkNewWindow { get => Settings.GetBool("ar.apptLinkNewWindow", true); set { Settings.Set("ar.apptLinkNewWindow", value); SaveSettings(); } }
    public static bool ShowDislikes { get => Settings.GetBool("ryd.enabled", true); set { Settings.Set("ryd.enabled", value); SaveSettings(); } }
    /// <summary>Global default page zoom (percent): every new tab starts at it. Zoom changes after that are per tab and not remembered.</summary>
    public static int DefaultZoom { get => Scaling.Clamp(Settings.GetInt("zoom.default", 100)); set { Settings.Set("zoom.default", Scaling.Clamp(value).ToString()); SaveSettings(); ZoomChanged?.Invoke(null, EventArgs.Empty); } }
    public static bool RestoreSession { get => Settings.GetBool("session.restore", true); set { Settings.Set("session.restore", value); SaveSettings(); } }
    public static bool ShowNewTabPage { get => Settings.GetBool("ntp.enabled", true); set { Settings.Set("ntp.enabled", value); SaveSettings(); } }
    public static bool ShowMostUsed { get => Settings.GetBool("ntp.showMostUsed", true); set { Settings.Set("ntp.showMostUsed", value); SaveSettings(); } }
    public static bool BookmarksBar { get => Settings.GetBool("bm.bar", true); set { Settings.Set("bm.bar", value); SaveSettings(); } }
    public static bool PageScriptsEnabled { get => Settings.GetBool("tm.enabled", true); set { Settings.Set("tm.enabled", value); SaveSettings(); } }
    /// <summary>Minutes an idle background tab waits before sleeping (freeing its renderer RAM). 0 = off.</summary>
    public static int TabSleepMinutes { get => TabSleepPolicy.ClampMinutes(Settings.GetInt("perf.tabSleepMinutes", TabSleepPolicy.DefaultIdleMinutes)); set { Settings.Set("perf.tabSleepMinutes", TabSleepPolicy.ClampMinutes(value).ToString()); SaveSettings(); } }
    /// <summary>Chromium renderer process cap (0 = Chromium default). Takes effect on next start.</summary>
    public static int RendererLimit { get => Math.Max(0, Math.Min(32, Settings.GetInt("perf.rendererLimit", 8))); set { Settings.Set("perf.rendererLimit", Math.Max(0, Math.Min(32, value)).ToString()); SaveSettings(); } }

    /// <summary>Runs an action on every tab of every window (UI thread).</summary>
    public static IEnumerable<CefTab> AllCefTabs() => Windows.SelectMany(w => w.CefTabs);

    public static void LogCrash(Exception ex)
    {
        try { File.AppendAllText(AppPaths.CrashLog, DateTime.Now.ToString("u") + " " + ex + Environment.NewLine); } catch { }
        Diag.Log("crash", ex.GetType().Name + ": " + ex.Message + " | " + (ex.StackTrace ?? "").Split('\n').FirstOrDefault()?.Trim(), DiagLevel.Error);
    }
}

/// <summary>
/// One shared in-memory RequestContext for private tabs (no cache path = nothing written to disk). It is created when
/// the first private tab opens and disposed when the last one closes, so cookies, storage and cache vanish with it.
/// </summary>
static class PrivateSession
{
    static RequestContext? _ctx;
    static int _refs;

    public static IRequestContext Acquire()
    {
        if (_ctx == null)
        {
            _ctx = new RequestContext(new RequestContextSettings { CachePath = "", PersistSessionCookies = false });
            CefSetup.ApplyPrivacyPreferences(_ctx);
            _ctx.RegisterSchemeHandlerFactory(NewTabPage.Scheme, "", NewTabPage.HandlerFactory); // new tab page in private tabs too
        }
        _refs++;
        return _ctx;
    }

    public static void Release()
    {
        if (_refs > 0) _refs--;
        if (_refs == 0 && _ctx != null)
        {
            var c = _ctx; _ctx = null;
            try { c.Dispose(); } catch { /* already gone */ }
        }
    }

    public static bool Active => _ctx != null;
}
