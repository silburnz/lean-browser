using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LeanBrowser.Core;
using Microsoft.Win32;

namespace LeanBrowser.App;

/// <summary>
/// IE mode, only for the Hikvision CCTV viewer. From 0.6.0 Lean Browser is 64-bit, but the Hikvision WebComponents ActiveX
/// plugin is 32-bit, so the WebBrowser control (MSHTML) runs in a separate 32-bit helper, LeanBrowser.IeHost.exe. This tab
/// starts the helper (it joins Lean Browser's job object, so it closes with the browser), shows the helper's window inside
/// the tab (SetParent) and drives it over the helper's stdin/stdout. Deliberately bare, as before: no ad blocking, no
/// injected scripts, no private mode. If the helper stops, the tab says so and Reload starts it again.
/// </summary>
sealed class IeTab : IBrowserTab
{
    [DllImport("user32", SetLastError = true)] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong32(IntPtr h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong32(IntPtr h, int i, int v);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr64(IntPtr h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr64(IntPtr h, int i, IntPtr v);
    [DllImport("user32")] static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hgt, bool repaint);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32")] static extern bool IsWindow(IntPtr h);
    const int GWL_STYLE = -16; const long WS_CHILD = 0x40000000, WS_POPUP = 0x80000000, WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_CLIPCHILDREN = 0x02000000, WS_CLIPSIBLINGS = 0x04000000, WS_VISIBLE = 0x10000000;

    public const string HelperExe = "LeanBrowser.IeHost.exe";
    public static string HelperPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, HelperExe);

    readonly Panel _panel = new() { Dock = DockStyle.Fill, BackColor = Color.White };
    readonly Label _msg = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "Starting IE mode...", ForeColor = Color.DimGray, BackColor = Color.White };
    readonly Button _restart = new() { Text = "Reload", AutoSize = true, Visible = false, Anchor = AnchorStyles.None };
    Process? _proc;
    StreamWriter? _in;
    IntPtr _hwnd;
    string _url = "", _title = "", _pending = "";
    bool _closing, _canBack, _canFwd;
    DateTime _started;

    public event EventHandler? StateChanged;
    /// <summary>Raised when the IE page tries to go to a site that must not run in IE mode (YouTube etc.): the form opens it in a Chromium tab.</summary>
    public event Action<string>? WantsChromium;
    public event Action<bool>? FullscreenChanged;
    /// <summary>A tab shortcut typed while the IE page had the keyboard (Esc, Ctrl+T, Ctrl+W...).</summary>
    public event Action<Keys>? KeyForwarded;
    public bool FullscreenActive { get; private set; }
    public int HelperPid { get; private set; }

    public IeTab()
    {
        _panel.Controls.Add(_restart);
        _panel.Controls.Add(_msg);
        _restart.Click += (_, _) => { Diag.Log("ie", "IE helper: Reload pressed after it stopped"); Reload(); };
        _panel.Resize += (_, _) => { Fit(); CenterRestart(); };
        _panel.HandleCreated += (_, _) => { if (_hwnd != IntPtr.Zero && IsWindow(_hwnd)) Embed("panel handle recreated"); else Start(); };
        // The form recreates its handle when it changes border style (IE plugin fullscreen). Save the helper window from being
        // destroyed with the old handle: take it out first (hidden), then put it back in HandleCreated.
        _panel.HandleDestroyed += (_, _) => { if (_hwnd != IntPtr.Zero && !_closing) { ShowWindow(_hwnd, 0); SetParent(_hwnd, IntPtr.Zero); } };
    }

    void CenterRestart() { _restart.Left = Math.Max(0, (_panel.ClientSize.Width - _restart.Width) / 2); _restart.Top = Math.Max(0, _panel.ClientSize.Height / 2 + 30); }

    void UI(Action a) { try { if (_panel.IsDisposed) return; if (_panel.InvokeRequired) _panel.BeginInvoke(a); else a(); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { } }

    void ShowMessage(string text, bool restart)
    {
        _msg.Text = text; _msg.Visible = true; _restart.Visible = restart; CenterRestart();
        if (restart) _restart.BringToFront();
    }

    void Start()
    {
        if (_closing || _proc != null) return;
        if (!File.Exists(HelperPath))
        {
            Diag.Log("ie", "IE helper missing: " + HelperExe + " isn't next to LeanBrowser.exe", DiagLevel.Error);
            ShowMessage("IE mode can't start: " + HelperExe + " is missing. Reinstall Lean Browser.", false);
            return;
        }
        try
        {
            ShowMessage("Starting IE mode...", false);
            var psi = new ProcessStartInfo(HelperPath, "--browser-pid " + Process.GetCurrentProcess().Id)
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true, StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory };
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) { var l = e.Data; UI(() => OnLine(l)); } };
            p.Exited += (_, _) => UI(() => OnExited(p));
            _started = DateTime.Now;
            p.Start();
            _proc = p; HelperPid = p.Id;
            _in = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };
            p.BeginOutputReadLine();
            Diag.Log("ie", "IE helper started (32-bit " + HelperExe + ", pid " + p.Id + "; " + ProcessGroup.Adopt(p) + ")", DiagLevel.Ok);
        }
        catch (Exception ex)
        {
            _proc = null;
            Diag.Log("ie", "IE helper failed to start: " + ex.GetType().Name + ": " + ex.Message, DiagLevel.Error);
            ShowMessage("IE mode couldn't start: " + ex.Message, true);
        }
    }

    void Send(string cmd, params string[] args)
    {
        try { _in?.WriteLine(IeProtocol.Encode(cmd, args)); }
        catch (Exception ex) { Diag.Log("ie", "IE helper didn't take '" + cmd + "': " + ex.Message, DiagLevel.Warn); }
    }

    void OnLine(string line)
    {
        var (cmd, a) = IeProtocol.Decode(line);
        string A(int i) => i < a.Length ? a[i] : "";
        switch (cmd)
        {
            case "hwnd":
                if (long.TryParse(A(0), out var h)) { _hwnd = new IntPtr(h); Embed("helper ready after " + (int)(DateTime.Now - _started).TotalMilliseconds + " ms"); }
                break;
            case "state":
                _title = A(0); _url = A(1).Length > 0 ? A(1) : _url; _canBack = A(2) == "1"; _canFwd = A(3) == "1";
                StateChanged?.Invoke(this, EventArgs.Empty);
                break;
            case "navigated": Diag.Log("ie", "navigated to " + A(0)); break;
            case "loaded": Diag.Log("ie", "page loaded: " + A(0) + " (title: " + A(1) + ")"); break;
            case "never":
                Diag.Log("ie", "blocked a site that never runs in IE mode, opening it in a normal tab: " + A(0), DiagLevel.Warn);
                WantsChromium?.Invoke(A(0));
                break;
            case "fs": FullscreenActive = A(0) == "1"; FullscreenChanged?.Invoke(FullscreenActive); break;
            case "key": if (int.TryParse(A(0), out var k)) KeyForwarded?.Invoke((Keys)k); break;
            case "log": AdLog.Ie(A(0)); break;
        }
    }

    void Embed(string why)
    {
        if (_hwnd == IntPtr.Zero || _panel.IsDisposed || !_panel.IsHandleCreated) return;
        long style = IntPtr.Size == 8 ? GetWindowLongPtr64(_hwnd, GWL_STYLE).ToInt64() : GetWindowLong32(_hwnd, GWL_STYLE);
        style = (style & ~(WS_POPUP | WS_CAPTION | WS_THICKFRAME)) | WS_CHILD | WS_CLIPCHILDREN | WS_CLIPSIBLINGS | WS_VISIBLE;
        if (IntPtr.Size == 8) SetWindowLongPtr64(_hwnd, GWL_STYLE, new IntPtr(style)); else SetWindowLong32(_hwnd, GWL_STYLE, unchecked((int)style));
        var prev = SetParent(_hwnd, _panel.Handle);
        int err = Marshal.GetLastWin32Error();
        _msg.Visible = false; _restart.Visible = false;
        Fit(); ShowWindow(_hwnd, 5 /*SW_SHOW*/);
        Diag.Log("ie", "IE helper window shown in the tab (" + why + (prev == IntPtr.Zero && err != 0 ? ", SetParent error " + err : "") + ")", prev == IntPtr.Zero && err != 0 ? DiagLevel.Error : DiagLevel.Ok);
        if (_pending.Length > 0) { var u = _pending; _pending = ""; Send("nav", u); }
    }

    void Fit()
    {
        if (_hwnd == IntPtr.Zero || _panel.IsDisposed) return;
        MoveWindow(_hwnd, 0, 0, Math.Max(1, _panel.ClientSize.Width), Math.Max(1, _panel.ClientSize.Height), true);
    }

    void OnExited(Process p)
    {
        if (p != _proc) return;
        int code = -1; try { code = p.ExitCode; } catch { }
        _proc = null; _in = null; _hwnd = IntPtr.Zero; HelperPid = 0;
        if (FullscreenActive) { FullscreenActive = false; FullscreenChanged?.Invoke(false); }
        if (_closing) return;
        Diag.Log("ie", "IE helper stopped unexpectedly (exit code " + code + " after " + (int)(DateTime.Now - _started).TotalSeconds + " s)", DiagLevel.Error);
        ShowMessage("IE mode stopped (its 32-bit helper closed). Press Reload to start it again.", true);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public Control View => _panel;
    public string Url => _url;
    public string Title => _title.Length > 0 ? _title : _url;
    public bool CanGoBack => _canBack;
    public bool CanGoForward => _canFwd;
    public bool HelperRunning => _proc != null;
    public bool IsIeMode => true;
    public bool IsPrivate => false;

    public void Navigate(string url)
    {
        if (SiteRules.NeverIe(url)) { Diag.Log("ie", "refused to open in IE mode, using a normal tab: " + url, DiagLevel.Warn); WantsChromium?.Invoke(url); return; }
        _url = url;
        if (_hwnd != IntPtr.Zero) Send("nav", url);
        else { _pending = url; if (_proc == null && _panel.IsHandleCreated) Start(); }
    }
    public void GoBack() => Send("back");
    public void GoForward() => Send("fwd");
    public void Reload()
    {
        if (_proc == null) { _pending = _url; Start(); return; }
        Send("reload");
    }
    public void RequestFullscreenExit() => Send("fsexit");
    public void FitFullscreen(string why) { Fit(); Send("fsfit", why); }
    public void FocusPage() { if (_hwnd != IntPtr.Zero) Send("focus"); }

    public void Close()
    {
        _closing = true;
        Diag.Log("ie", "IE tab closed");
        var p = _proc;
        if (p != null)
        {
            Send("quit");
            try { if (!p.WaitForExit(1500)) { p.Kill(); Diag.Log("ie", "IE helper didn't close in 1.5 s, ended it", DiagLevel.Warn); } } catch { }
        }
        _proc = null; _hwnd = IntPtr.Zero;
        _panel.Dispose();
    }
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
            ProcessGroup.StartOutsideJob(p, "\"" + url + "\"");
            return "Opened in Edge. If the camera page needs IE mode there: Settings > Default browser > \"Allow sites to be reloaded in Internet Explorer mode\" = Allow, restart Edge, then use \"Reload in Internet Explorer mode\" on the page.";
        }
        Process.Start(new ProcessStartInfo("microsoft-edge:" + url) { UseShellExecute = true });
        return "Asked Windows to open the page in Edge.";
    }
}
