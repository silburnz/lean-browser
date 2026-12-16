using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Lean Browser Total only. Which sites get the Totalmobile scripts (Job Alert, Total Filters): the built-in Totalmobile
/// domains, the editable "Totalmobile site address" list (default *.clouddialogs.com) and sites added with "Also run on this site".
/// Matching is on the host only, so path or query changes at the back end of the URL don't matter. Auto Refresh can run on any page.</summary>
static class SiteGate
{
    public static string HostOf(string url) => Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") ? u.Host.ToLowerInvariant() : "";

    /// <summary>The "Totalmobile site address" patterns as typed (defaults to *.clouddialogs.com).</summary>
    public static string SitesText
    {
        get => AppState.Settings.Get("tm.sites", TmHosts.DefaultSites);
        set
        {
            var ps = HostPatterns.Parse(value ?? "");
            AppState.Settings.Set("tm.sites", HostPatterns.Format(ps)); AppState.SaveSettings();
            Diag.Log("settings", "Totalmobile site address set to: " + (ps.Count == 0 ? "(none)" : HostPatterns.Format(ps)));
        }
    }
    public static List<HostPatterns.Pattern> Sites() => HostPatterns.Parse(SitesText);

    public static bool IsTotalmobileHost(string host)
    {
        var h = (host ?? "").ToLowerInvariant();
        return h.Length > 0 && (TmHosts.IsBuiltIn(h) || Sites().Any(p => p.Matches(h)));
    }

    public static List<string> AlsoSites() => AppState.Settings.Get("tm.alsoSites", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0).Distinct().ToList();

    /// <summary>url = the frame's URL; page = the top page URL (frames on a Totalmobile page count as Totalmobile).</summary>
    public static bool TotalmobileAllowed(string url, string page)
    {
        var h = HostOf(url); var p = HostOf(page);
        if (h.Length == 0 && p.Length == 0) return false;
        var sites = Sites(); var also = AlsoSites();
        return (h.Length > 0 && TmHosts.Allowed(h, sites, also)) || (p.Length > 0 && TmHosts.Allowed(p, sites, also));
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
