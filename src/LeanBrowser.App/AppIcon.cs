namespace LeanBrowser.App;

/// <summary>The app icon (assets/icon/lean-browser.ico, embedded): window/taskbar/Alt+Tab and the Job Alert tray icon.</summary>
static class AppIcon
{
    static byte[]? _bytes;
    static byte[] Bytes()
    {
        if (_bytes != null) return _bytes;
        using var s = typeof(AppIcon).Assembly.GetManifestResourceStream("LeanBrowser.App.lean-browser.ico")!;
        using var ms = new MemoryStream(); s.CopyTo(ms);
        return _bytes = ms.ToArray();
    }
    /// <summary>Multi-size icon for forms (Windows picks 16/20/24 for the title bar and 32/40/48 for Alt+Tab and the taskbar).</summary>
    public static Icon Get() => new(new MemoryStream(Bytes()));
    /// <summary>The hand-tuned small size for the notification area.</summary>
    public static Icon Small() => new(new MemoryStream(Bytes()), SystemInformation.SmallIconSize);
}
