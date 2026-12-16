namespace LeanBrowser.Core;

/// <summary>Page zoom maths (percent). Zoom is per tab (Neil, Dec 16 2026): each new tab starts at the global default page zoom,
/// and Ctrl+scroll, Ctrl +/-/0 or the menu change only that tab. Nothing is remembered per site. Same steps as Android 0.2.0.</summary>
public static class Scaling
{
    public const int Min = 50, Max = 300;
    public static readonly int[] Steps = { 50, 67, 75, 80, 90, 100, 110, 125, 150, 175, 200, 250, 300 };

    public static int Clamp(int p) => p < Min ? Min : p > Max ? Max : p;

    /// <summary>Next step up (dir &gt; 0) or down (dir &lt; 0); values between steps snap to the neighbouring step.</summary>
    public static int Step(int cur, int dir)
    {
        var c = Clamp(cur);
        if (dir > 0) { foreach (var s in Steps) if (s > c) return s; return Max; }
        for (int i = Steps.Length - 1; i >= 0; i--) if (Steps[i] < c) return Steps[i];
        return Min;
    }

    /// <summary>Chromium zoom level for a percent: 100% = 0, each level is a factor of 1.2 (CEF's SetZoomLevel).</summary>
    public static double PercentToLevel(int percent) => Math.Log(Clamp(percent) / 100.0) / Math.Log(1.2);

    /// <summary>Percent for a Chromium zoom level, rounded to the nearest whole percent.</summary>
    public static int LevelToPercent(double level) => Clamp((int)Math.Round(100.0 * Math.Pow(1.2, level)));

    /// <summary>Parses a percent typed by the user ("110", "110%", " 90 % "); null when unreadable.</summary>
    public static int? ParsePercent(string? s)
    {
        var t = (s ?? "").Trim().TrimEnd('%').Trim();
        return int.TryParse(t, out var v) && v > 0 ? Clamp(v) : (int?)null;
    }
}

/// <summary>Site key of a URL (host without "www."), used for the new tab page's most-used tiles.</summary>
public static class SiteKey
{
    public static string Of(string url)
    {
        if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return "";
        var h = u.Host.ToLowerInvariant();
        return h.StartsWith("www.") ? h.Substring(4) : h;
    }
}
