namespace LeanBrowser.App;

static class AppPaths
{
    public static string Root
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LeanBrowser");
            Directory.CreateDirectory(d);
            return d;
        }
    }
    public static string Cef => Path.Combine(Root, "Cef");
    public static string Lists { get { var d = Path.Combine(Root, "lists"); Directory.CreateDirectory(d); return d; } }
    public static string SiteRules => Path.Combine(Root, "sites.txt");
    public static string Bookmarks => Path.Combine(Root, "bookmarks.txt");
    public static string History => Path.Combine(Root, "history.txt");
    public static string Settings => Path.Combine(Root, "settings.txt");
    public static string Session => Path.Combine(Root, "session.txt");
    public static string Visits => Path.Combine(Root, "visits.txt");
    public static string ClosedTabs => Path.Combine(Root, "closed-tabs.txt");
    public static string Pinned => Path.Combine(Root, "pinned.txt");
    public static string HomePins => Path.Combine(Root, "home-pins.txt");
    public static string MostUsedBlocked => Path.Combine(Root, "most-used-blocked.txt");
    public static string Downloads => Path.Combine(Root, "downloads.txt");
    public static string Vpn => Path.Combine(Root, "vpn.txt");
    public static string CrashLog => Path.Combine(Root, "crash.log");
    public static string ReadText(string p) { try { return File.Exists(p) ? File.ReadAllText(p) : ""; } catch { return ""; } }
    public static void WriteText(string p, string text)
    {
        try { var tmp = p + ".tmp"; File.WriteAllText(tmp, text); if (File.Exists(p)) File.Delete(p); File.Move(tmp, p); } catch { /* best effort */ }
    }
}
