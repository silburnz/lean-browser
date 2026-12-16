namespace LeanBrowser.Core;

public enum RefreshMode { ClickSearch, ClickRefresh, ClickPicked, Reload }

/// <summary>Auto Refresh settings for one tab (also remembered per site).</summary>
public sealed class AutoRefreshOptions
{
    public int IntervalSec = 30;
    public RefreshMode Mode = RefreshMode.ClickSearch;
    public int JitterPct;               // +/- percent
    public bool OnlyWhenBackground;
    public bool FallbackReload;         // off by default: a reload can pick up filters from another window
    public string PickedButtonJson = ""; // descriptor from locate-refresh.js describeElement()
    public string PickedLabel = "";

    public static readonly (string Label, int Sec)[] Presets = { ("5 seconds", 5), ("10 seconds", 10), ("30 seconds", 30), ("1 minute", 60), ("5 minutes", 300), ("15 minutes", 900) };

    public static string ModeJs(RefreshMode m) => m switch
    {
        RefreshMode.ClickSearch => "click-search", RefreshMode.ClickRefresh => "click-refresh",
        RefreshMode.ClickPicked => "click-picked", _ => "reload",
    };

    /// <summary>Next delay with jitter applied, never under 1 s.</summary>
    public TimeSpan NextDelay(Random rng)
    {
        double s = Math.Max(1, IntervalSec);
        int j = Math.Min(50, Math.Max(0, JitterPct));
        if (j > 0) s *= 1 + (rng.NextDouble() * 2 - 1) * j / 100.0;
        return TimeSpan.FromSeconds(Math.Max(1, s));
    }

    public void SaveFor(KeyValueStore s, string site)
    {
        var k = "ar." + site + ".";
        s.Set(k + "sec", IntervalSec); s.Set(k + "mode", (int)Mode); s.Set(k + "jit", JitterPct); s.Set(k + "bg", OnlyWhenBackground);
        s.Set(k + "fb", FallbackReload); s.Set(k + "pick", PickedButtonJson); s.Set(k + "pickLabel", PickedLabel);
    }

    public static AutoRefreshOptions LoadFor(KeyValueStore s, string site, bool looksLikeOrdersScreen)
    {
        var k = "ar." + site + ".";
        var o = new AutoRefreshOptions
        {
            IntervalSec = Math.Max(1, s.GetInt(k + "sec", 30)),
            Mode = (RefreshMode)Math.Min(3, Math.Max(0, s.GetInt(k + "mode", looksLikeOrdersScreen ? 0 : 3))),
            JitterPct = s.GetInt(k + "jit", 0), OnlyWhenBackground = s.GetBool(k + "bg", false), FallbackReload = s.GetBool(k + "fb", false),
            PickedButtonJson = s.Get(k + "pick", ""), PickedLabel = s.Get(k + "pickLabel", ""),
        };
        if (o.Mode == RefreshMode.ClickPicked && o.PickedButtonJson.Length == 0) o.Mode = RefreshMode.ClickSearch;
        return o;
    }
}
