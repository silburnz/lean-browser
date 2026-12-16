namespace LeanBrowser.Core;

/// <summary>Lean Browser Total only (compiled out of the standard edition). Job Alert and Total Filters run only on Totalmobile
/// hosts: built in *.totalmobile-cloud.com, *.totalmobile.co.uk, *.totalmobile.com, plus the editable "Totalmobile site address"
/// list (default *.clouddialogs.com, where connect-28b.clouddialogs.com lives) and sites added with "Also run on this site".
/// Host-only matching: the path, query and #fragment never matter. Same rules as Lean Browser Android 0.2.0.</summary>
public static class TmHosts
{
    public static readonly string[] Domains = { "totalmobile-cloud.com", "totalmobile.co.uk", "totalmobile.com" };
    public const string DefaultSites = "*.clouddialogs.com";
    public const string DefaultUrl = "https://connect-28b.clouddialogs.com/shmobile/leeds-repairs/CombinedDashboard.aspx#/orders";

    public static bool IsBuiltIn(string host)
    {
        var h = HostPatterns.HostOf(host);
        return h.Length > 0 && Domains.Any(d => h == d || h.EndsWith("." + d, StringComparison.Ordinal));
    }

    /// <summary>url: a URL or host. sites: the "Totalmobile site address" patterns. also: hosts added with "Also run on this site".</summary>
    public static bool Allowed(string url, IEnumerable<HostPatterns.Pattern> sites, IEnumerable<string> also)
    {
        var h = HostPatterns.HostOf(url);
        if (h.Length == 0) return false;
        if (IsBuiltIn(h) || sites.Any(p => p.Matches(h))) return true;
        return also.Any(a => { var x = HostPatterns.HostOf(a); return x.Length > 0 && (h == x || h.EndsWith("." + x, StringComparison.Ordinal)); });
    }
}
