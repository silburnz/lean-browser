using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Downloads and caches filter lists (every 24 h) and swaps in a freshly built engine.</summary>
static class AdBlock
{
    public static readonly (string Name, string Url)[] Lists =
    {
        ("easylist", "https://easylist.to/easylist/easylist.txt"),
        ("easyprivacy", "https://easylist.to/easylist/easyprivacy.txt"),
        ("ubo-filters", "https://ublockorigin.github.io/uAssets/filters/filters.txt"),
        ("ubo-privacy", "https://ublockorigin.github.io/uAssets/filters/privacy.txt"),
        ("ubo-badware", "https://ublockorigin.github.io/uAssets/filters/badware.txt"),
        ("ubo-quick-fixes", "https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt"),
        ("ubo-unbreak", "https://ublockorigin.github.io/uAssets/filters/unbreak.txt"),
        ("peter-lowe", "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0&mimetype=plaintext"),
        ("urlhaus", "https://malware-filter.gitlab.io/malware-filter/urlhaus-filter-online.txt"),
    };

    static volatile FilterEngine _engine = new();
    public static FilterEngine Engine => _engine;
    public static string Status { get; private set; } = "Filter lists not loaded yet";
    public static event EventHandler? Updated;

    public static void StartBackgroundUpdate(bool force = false) => Task.Run(() => UpdateAsync(force));

    static async Task UpdateAsync(bool force)
    {
        try
        {
            // Build from cache first so blocking works immediately, then refresh stale lists.
            if (_engine.NetworkRuleCount == 0) Build("cached");
            int fetched = 0, failed = 0;
            foreach (var (name, url) in Lists)
            {
                var path = Path.Combine(AppPaths.Lists, name + ".txt");
                if (!force && File.Exists(path) && (DateTime.Now - File.GetLastWriteTime(path)).TotalHours < 24) continue;
                try
                {
                    var text = await AppState.Http.GetStringAsync(url).ConfigureAwait(false);
                    if (text.Length > 100) { AppPaths.WriteText(path, text); fetched++; }
                }
                catch { failed++; }
            }
            if (fetched > 0 || _engine.NetworkRuleCount == 0) Build(failed > 0 ? $"{failed} list(s) failed to download" : "up to date");
        }
        catch (Exception ex) { Status = "Filter update failed: " + ex.Message; AppState.LogCrash(ex); }
    }

    static void Build(string note)
    {
        var e = new FilterEngine();
        int lists = 0;
        foreach (var (name, _) in Lists)
        {
            var path = Path.Combine(AppPaths.Lists, name + ".txt");
            if (!File.Exists(path)) continue;
            e.Load(AppPaths.ReadText(path)); lists++;
        }
        _engine = e;
        Status = $"{lists} lists, {e.NetworkRuleCount:N0} network + {e.CosmeticRuleCount:N0} cosmetic rules ({note})";
        Updated?.Invoke(null, EventArgs.Empty);
    }
}
