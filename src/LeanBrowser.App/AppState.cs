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
    public static void SaveHistory() { _lastHistorySave = DateTime.Now; AppPaths.WriteText(AppPaths.History, History.Serialize()); }

    public static string SearchEngine { get => Settings.Get("search.engine", "duckduckgo"); set { Settings.Set("search.engine", value); SaveSettings(); } }
    public static bool ImagesMode { get => Settings.GetBool("search.images", false); set { Settings.Set("search.images", value); SaveSettings(); } }
    public static string ReverseImageEngine { get => Settings.Get("search.reverse", "lens"); set { Settings.Set("search.reverse", value); SaveSettings(); } }
    public static bool BookApptNewWindow { get => Settings.GetBool("ar.bookApptNewWindow", true); set { Settings.Set("ar.bookApptNewWindow", value); SaveSettings(); } }
    public static bool ShowDislikes { get => Settings.GetBool("ryd.enabled", true); set { Settings.Set("ryd.enabled", value); SaveSettings(); } }
    public static bool TotalmobileFeatures { get => Settings.GetBool("tm.enabled", true); set { Settings.Set("tm.enabled", value); SaveSettings(); } }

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
