namespace LeanBrowser.Core;

/// <summary>Snapshot of one tab's state used to decide whether it is safe to unload (sleep) in the background to free its
/// Chromium renderer process and RAM.</summary>
public sealed class TabSleepInfo
{
    public string Url { get; set; } = "";
    public bool IsSelected { get; set; }
    public bool IsHidden { get; set; }
    public bool IsPinned { get; set; }
    public bool IsIeMode { get; set; }
    public bool IsPrivate { get; set; }
    public bool IsProtectedSite { get; set; }
    public bool AutoRefreshRunning { get; set; }
    public bool AudioPlaying { get; set; }
    public bool IsLoading { get; set; }
    public bool IsAlreadyDiscarded { get; set; }
    public DateTime LastActive { get; set; }
}

/// <summary>
/// Safe idle-tab discarding policy. Long-idle background web tabs can be unloaded (freeing their renderer process and
/// memory) and reloaded on click. Active, pinned, hidden, protected-site, Auto Refresh, audio-playing, IE, private and
/// internal tabs are NEVER discarded.
/// </summary>
public static class TabSleepPolicy
{
    public const int DefaultIdleMinutes = 30;
    public static readonly int[] Presets = { 0, 15, 30, 60 };

    public static int ClampMinutes(int m) => m <= 0 ? 0 : Math.Min(240, Math.Max(5, m));

    /// <summary>Why a tab cannot be discarded (empty string if eligible for manual sleep).</summary>
    public static string ProtectedReason(TabSleepInfo t)
    {
        if (t.IsAlreadyDiscarded) return "already sleeping";
        if (t.IsSelected) return "active tab";
        if (t.IsHidden) return "hidden tab";
        if (t.IsPinned) return "pinned tab";
        if (t.IsIeMode) return "IE mode tab";
        if (t.IsPrivate) return "private tab";
        if (t.IsProtectedSite) return "protected site";
        if (t.AutoRefreshRunning) return "Auto Refresh is running";
        if (t.AudioPlaying) return "playing audio";
        if (t.IsLoading) return "still loading";
        if (!(t.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            return "internal page";
        return "";
    }

    public static bool CanSleepManually(TabSleepInfo t) => ProtectedReason(t).Length == 0;

    /// <summary>True when this background tab has been idle long enough to sleep automatically.</summary>
    public static bool ShouldAutoSleep(TabSleepInfo t, DateTime now, int idleMinutes, out string reason)
    {
        if (idleMinutes <= 0) { reason = "tab sleeping is off"; return false; }
        var prot = ProtectedReason(t);
        if (prot.Length > 0) { reason = prot; return false; }
        var idle = now - t.LastActive;
        if (idle < TimeSpan.FromMinutes(idleMinutes)) { reason = "idle " + Math.Max(0, (int)idle.TotalMinutes) + " min"; return false; }
        reason = "idle " + (int)idle.TotalMinutes + " min";
        return true;
    }
}
