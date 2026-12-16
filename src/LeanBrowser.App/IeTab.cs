using System.Diagnostics;
using Microsoft.Win32;

namespace LeanBrowser.App;

/// <summary>
/// IE mode, only for the Hikvision CCTV viewer: the Windows WebBrowser control (MSHTML) in this 32-bit process, so the
/// 32-bit WebComponents ActiveX plugin can load. Deliberately bare: no ad blocking, no injected scripts, no private
/// mode, no search, no history. Normal-tab features never touch it.
/// </summary>
sealed class IeTab : IBrowserTab
{
    readonly WebBrowser _web = new() { Dock = DockStyle.Fill, ScriptErrorsSuppressed = true, IsWebBrowserContextMenuEnabled = true };
    public event EventHandler? StateChanged;

    /// <summary>Raised when the IE page tries to go to a site that must not run in IE mode (YouTube etc.): the form opens it in a Chromium tab.</summary>
    public event Action<string>? WantsChromium;
    public IeFullscreen? Fullscreen { get; private set; }
    public event Action<bool>? FullscreenChanged;
    string _lastTitle = "";

    public IeTab()
    {
        _web.DocumentTitleChanged += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        _web.Navigated += (_, e) => { Diag.Log("ie", "navigated to " + (e.Url?.ToString() ?? "")); StateChanged?.Invoke(this, EventArgs.Empty); };
        _web.DocumentCompleted += (_, e) => { Diag.Log("ie", "page loaded: " + (e.Url?.ToString() ?? "") + " (title: " + Title + ")"); StateChanged?.Invoke(this, EventArgs.Empty); };
        _web.Navigating += (_, e) =>
        {
            var u = e.Url?.ToString() ?? "";
            if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase) && LeanBrowser.Core.SiteRules.NeverIe(u)) { e.Cancel = true; Diag.Log("ie", "blocked a site that never runs in IE mode, opening it in a normal tab: " + u, DiagLevel.Warn); WantsChromium?.Invoke(u); }
        };
        _web.HandleCreated += (_, _) =>
        {
            if (Fullscreen != null) return;
            Fullscreen = new IeFullscreen(_web);
            Fullscreen.Entered += () => FullscreenChanged?.Invoke(true);
            Fullscreen.Exited += () => FullscreenChanged?.Invoke(false);
        };
        _web.NewWindow += (s, e) => { /* keep CCTV popups inside IE mode: let MSHTML open its own window */ };
    }

    public Control View => _web;
    public string Url => _web.Url?.ToString() ?? "";
    public string Title
    {
        get
        {
            // MSHTML doesn't always raise DocumentTitleChanged (frames, plugin pages), so read the live title each time
            string t = "";
            try { t = _web.Document?.Title ?? ""; } catch { }
            if (string.IsNullOrWhiteSpace(t)) try { t = _web.DocumentTitle; } catch { }
            return string.IsNullOrWhiteSpace(t) ? Url : t;
        }
    }
    /// <summary>Polled by the form's 1 s timer: raises StateChanged when the title/URL changed without an event.</summary>
    string _lastUrl = "";
    public void Poll()
    {
        var now = Title + "|" + Url;
        if (now != _lastTitle) { _lastTitle = now; StateChanged?.Invoke(this, EventArgs.Empty); }
        // MSHTML doesn't reliably raise Navigated/DocumentCompleted for frames and plugin pages, so log page changes seen here
        if (Url.Length > 0 && Url != _lastUrl) { _lastUrl = Url; Diag.Log("ie", "showing " + Url + " (title: " + Title + ")"); }
    }
    public bool IsIeMode => true;
    public bool IsPrivate => false;
    public void Navigate(string url) { if (LeanBrowser.Core.SiteRules.NeverIe(url)) { Diag.Log("ie", "refused to open in IE mode, using a normal tab: " + url, DiagLevel.Warn); WantsChromium?.Invoke(url); return; } _web.Navigate(url); }
    public void GoBack() { if (_web.CanGoBack) _web.GoBack(); }
    public void GoForward() { if (_web.CanGoForward) _web.GoForward(); }
    public void Reload() => _web.Refresh(WebBrowserRefreshOption.Completely);
    public void Close() { Diag.Log("ie", "IE tab closed"); Fullscreen?.Dispose(); _web.Dispose(); }
}

/// <summary>Per-user (HKCU) IE zone setup for the CCTV site: Trusted Sites + ActiveX allowed in that zone only.</summary>
static class IeSetup
{
    const string Inet = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings\";
    const int Trusted = 2;

    /// <summary>Adds the URL's host to Trusted Sites (IP ranges for IP addresses, Domains for names).</summary>
    public static string AddToTrustedSites(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "Not a valid address.";
        var host = u.Host;
        if (System.Net.IPAddress.TryParse(host, out _))
        {
            using var ranges = Registry.CurrentUser.CreateSubKey(Inet + @"ZoneMap\Ranges")!;
            string? keyName = ranges.GetSubKeyNames().FirstOrDefault(n =>
            {
                using var k = ranges.OpenSubKey(n);
                return string.Equals(k?.GetValue(":Range") as string, host, StringComparison.OrdinalIgnoreCase);
            });
            if (keyName == null)
            {
                int i = 100; while (ranges.GetSubKeyNames().Contains("Range" + i)) i++;
                keyName = "Range" + i;
            }
            using var r = ranges.CreateSubKey(keyName)!;
            r.SetValue(":Range", host, RegistryValueKind.String);
            r.SetValue("*", Trusted, RegistryValueKind.DWord);
        }
        else
        {
            using var d = Registry.CurrentUser.CreateSubKey(Inet + @"ZoneMap\Domains\" + host)!;
            d.SetValue("*", Trusted, RegistryValueKind.DWord);
        }
        return host + " is now in Trusted Sites (for your Windows account only).";
    }

    /// <summary>
    /// Allows ActiveX in the Trusted Sites zone only (what Hikvision's own IE instructions ask for). Values: 0 = enable, 1 = prompt, 3 = disable.
    /// </summary>
    public static void AllowActiveXInTrustedZone()
    {
        using var z = Registry.CurrentUser.CreateSubKey(Inet + @"Zones\" + Trusted)!;
        void Set(string name, int v) => z.SetValue(name, v, RegistryValueKind.DWord);
        Set("1001", 1); // download signed ActiveX: prompt
        Set("1004", 1); // download unsigned ActiveX: prompt (Hikvision's plugin is normally installed with WebComponents.exe instead)
        Set("1200", 0); // run ActiveX controls and plug-ins
        Set("1201", 0); // initialize and script ActiveX controls not marked as safe
        Set("1405", 0); // script ActiveX controls marked safe for scripting
        Set("2201", 0); // automatic prompting for ActiveX controls
        Set("120B", 3); // "only allow approved domains to use ActiveX without prompt": off
        Set("2000", 0); // binary and script behaviours
        Set("1400", 0); // active scripting
    }

    public static string SetupSite(string url)
    {
        try { var msg = AddToTrustedSites(url); AllowActiveXInTrustedZone(); return msg + " ActiveX is allowed in Trusted Sites."; }
        catch (Exception ex) { return "Couldn't change the IE zone settings: " + ex.Message; }
    }

    /// <summary>Fallback: open the page in Microsoft Edge so its own IE mode can be used.</summary>
    public static string OpenInEdge(string url)
    {
        foreach (var p in new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" })
        {
            if (!File.Exists(p)) continue;
            Process.Start(new ProcessStartInfo(p, "\"" + url + "\"") { UseShellExecute = false });
            return "Opened in Edge. If the camera page needs IE mode there: Settings > Default browser > \"Allow sites to be reloaded in Internet Explorer mode\" = Allow, restart Edge, then use \"Reload in Internet Explorer mode\" on the page.";
        }
        Process.Start(new ProcessStartInfo("microsoft-edge:" + url) { UseShellExecute = true });
        return "Asked Windows to open the page in Edge.";
    }
}
