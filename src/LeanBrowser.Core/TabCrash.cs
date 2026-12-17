namespace LeanBrowser.Core;

/// <summary>
/// A tab whose page renderer crashed (e.g. out of memory on YouTube): show "This tab crashed" with Reload, and reload by
/// itself once. If it crashes again within <see cref="Window"/> of that automatic reload, stay on the crashed page so a
/// crash loop can't spin; once the page has run longer than that, the next crash gets one automatic reload again.
/// </summary>
public sealed class TabCrashPolicy
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(2);
    DateTime? _lastAuto;
    public int Crashes { get; private set; }
    public int AutoReloads { get; private set; }

    /// <summary>Records a crash; true when this one should reload automatically.</summary>
    public bool OnCrash(DateTime now)
    {
        Crashes++;
        if (_lastAuto.HasValue && now - _lastAuto.Value < Window) return false;
        _lastAuto = now; AutoReloads++;
        return true;
    }

    /// <summary>The user pressed Reload on the crashed page: the next crash may auto-reload again.</summary>
    public void OnManualReload() => _lastAuto = null;

    /// <summary>Plain-English reason for the diagnostics log and the crashed page.</summary>
    public static string Describe(string status, int code)
    {
        // Chromium result codes seen on Windows: -536870904 (0xE0000008) = out of memory; -1073741819 (0xC0000005) = access violation
        if (code == -536870904 || status.IndexOf("OutOfMemory", StringComparison.OrdinalIgnoreCase) >= 0) return "the page ran out of memory";
        if (status.IndexOf("Killed", StringComparison.OrdinalIgnoreCase) >= 0) return "the page's process was ended";
        if (code == -1073741819) return "the page's process crashed (access violation)";
        return "the page's process stopped (" + status + ", code " + code + ")";
    }
}

/// <summary>Where a link opened from a page goes (CEF WindowOpenDisposition names): middle-click and Ctrl+click give
/// NewBackgroundTab, Ctrl+Shift+click NewForegroundTab, target=_blank and window.open NewForegroundTab/NewPopup.</summary>
public enum LinkOpen { Cancel, CurrentTab, BackgroundTab, ForegroundTab, Popup, NewWindow }

public static class LinkOpenRules
{
    public static LinkOpen For(string disposition, bool userGesture, string targetUrl)
    {
        if (!userGesture || string.IsNullOrEmpty(targetUrl)) return LinkOpen.Cancel;
        return disposition switch
        {
            "CurrentTab" => LinkOpen.CurrentTab,
            "NewBackgroundTab" => LinkOpen.BackgroundTab,
            "NewForegroundTab" => LinkOpen.ForegroundTab,
            "NewPopup" => LinkOpen.Popup,
            "NewWindow" => LinkOpen.NewWindow,
            _ => LinkOpen.ForegroundTab,
        };
    }

    /// <summary>Index for a new tab opened from the tab at <paramref name="openerIndex"/>: right after the opener and after
    /// any tabs already opened from it in a row (like Chrome), but never in front of pinned tabs.</summary>
    public static int InsertIndex(int openerIndex, int openedFromOpenerSoFar, int pinnedCount, int tabCount)
    {
        int i = openerIndex + 1 + Math.Max(0, openedFromOpenerSoFar);
        return Math.Max(pinnedCount, Math.Min(i, tabCount));
    }
}
