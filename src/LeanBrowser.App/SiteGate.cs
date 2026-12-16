namespace LeanBrowser.App;

/// <summary>Which sites get the Totalmobile scripts (Job Alert, Total Filters): *.totalmobile-cloud.com, *.totalmobile.co.uk,
/// *.totalmobile.com, plus sites Neil adds with "Also run on this site". Auto Refresh itself can run on any page.</summary>
static class SiteGate
{
    static readonly string[] TmDomains = { "totalmobile-cloud.com", "totalmobile.co.uk", "totalmobile.com" };

    public static string HostOf(string url) => Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") ? u.Host.ToLowerInvariant() : "";

    public static bool IsTotalmobileHost(string host)
    {
        host = (host ?? "").ToLowerInvariant();
        foreach (var d in TmDomains) if (host == d || host.EndsWith("." + d, StringComparison.Ordinal)) return true;
        return false;
    }

    public static List<string> AlsoSites() => AppState.Settings.Get("tm.alsoSites", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0).Distinct().ToList();

    /// <summary>url = the frame's URL; page = the top page URL (frames on a Totalmobile page count as Totalmobile).</summary>
    public static bool TotalmobileAllowed(string url, string page)
    {
        var h = HostOf(url); var p = HostOf(page);
        if (h.Length == 0 && p.Length == 0) return false;
        if (IsTotalmobileHost(h) || IsTotalmobileHost(p)) return true;
        var also = AlsoSites();
        return (h.Length > 0 && also.Contains(h)) || (p.Length > 0 && also.Contains(p));
    }

    public static bool IsAlsoSite(string url) => AlsoSites().Contains(HostOf(url));

    public static void SetAlsoSite(string url, bool on)
    {
        var h = HostOf(url); if (h.Length == 0) return;
        var list = AlsoSites();
        if (on && !list.Contains(h)) list.Add(h);
        if (!on) list.Remove(h);
        AppState.Settings.Set("tm.alsoSites", string.Join(",", list)); AppState.SaveSettings();
        Diag.Log("settings", "Job Alert / Total Filters on " + h + ": " + (on ? "also run here" : "no longer run here"));
    }
}
