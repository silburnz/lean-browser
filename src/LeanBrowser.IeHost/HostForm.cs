using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>
/// The helper's only window: a borderless form holding the WebBrowser control (MSHTML). It starts off-screen; the browser
/// makes it a child of the IE tab's panel (SetParent) and sizes it. Same behaviour as the in-process IE tab of 0.5.x:
/// no ad blocking, no injected scripts; sites that must never run in IE mode go back to a normal tab.
/// </summary>
sealed class HostForm : Form
{
    readonly WebBrowser _web = new() { Dock = DockStyle.Fill, ScriptErrorsSuppressed = true, IsWebBrowserContextMenuEnabled = true };
    readonly System.Windows.Forms.Timer _poll = new() { Interval = 1000 };
    IeFullscreen? _fs;
    string _lastState = "", _lastUrl = "";
    bool _quitting;

    public HostForm()
    {
        Text = "Lean Browser IE mode";
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000); Size = new Size(800, 600); BackColor = Color.White;
        Controls.Add(_web);
        _web.DocumentTitleChanged += (_, _) => SendState();
        _web.Navigated += (_, e) => { HostProgram.Send("navigated", e.Url?.ToString() ?? ""); SendState(); };
        _web.DocumentCompleted += (_, e) => { HostProgram.Send("loaded", e.Url?.ToString() ?? "", Title); SendState(); };
        _web.Navigating += (_, e) =>
        {
            var u = e.Url?.ToString() ?? "";
            if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase) && SiteRules.NeverIe(u)) { e.Cancel = true; HostProgram.Send("never", u); }
        };
        _web.HandleCreated += (_, _) =>
        {
            if (_fs != null) return;
            _fs = new IeFullscreen(_web);
            _fs.Entered += () => HostProgram.Send("fs", "1");
            _fs.Exited += () => HostProgram.Send("fs", "0");
        };
        _poll.Tick += (_, _) => SendState();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        HostProgram.Send("hwnd", Handle.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture), System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
        AdLog.Ie("helper started: 32-bit IE mode host, pid " + System.Diagnostics.Process.GetCurrentProcess().Id + ", IE engine " + IeVersion());
        _poll.Start();
    }

    static string IeVersion()
    {
        try { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Internet Explorer"); return (k?.GetValue("svcVersion") ?? k?.GetValue("Version") ?? "?").ToString(); }
        catch { return "?"; }
    }

    string Title
    {
        get
        {
            string t = "";
            try { t = _web.Document?.Title ?? ""; } catch { }
            if (string.IsNullOrWhiteSpace(t)) try { t = _web.DocumentTitle; } catch { }
            return t ?? "";
        }
    }
    string Url { get { try { return _web.Url?.ToString() ?? ""; } catch { return ""; } } }

    void SendState()
    {
        if (_quitting) return;
        var url = Url; var title = Title;
        var s = title + "\n" + url + "\n" + _web.CanGoBack + _web.CanGoForward;
        if (s != _lastState) { _lastState = s; HostProgram.Send("state", title, url, _web.CanGoBack ? "1" : "0", _web.CanGoForward ? "1" : "0"); }
        // MSHTML doesn't reliably raise Navigated/DocumentCompleted for frames and plugin pages, so log page changes seen here
        if (url.Length > 0 && url != _lastUrl) { _lastUrl = url; AdLog.Ie("showing " + url + " (title: " + title + ")"); }
    }

    /// <summary>A command line from the browser.</summary>
    public void OnCommand(string line)
    {
        var (cmd, a) = IeProtocol.Decode(line);
        string A0() => a.Length > 0 ? a[0] : "";
        try
        {
            switch (cmd)
            {
                case "nav":
                    var u = A0();
                    if (SiteRules.NeverIe(u)) { HostProgram.Send("never", u); return; }
                    _web.Navigate(u); break;
                case "back": if (_web.CanGoBack) _web.GoBack(); break;
                case "fwd": if (_web.CanGoForward) _web.GoForward(); break;
                case "reload": _web.Refresh(WebBrowserRefreshOption.Completely); break;
                case "fsexit": _fs?.RequestExit(); break;
                case "fsfit": _fs?.Fit(A0().Length > 0 ? A0() : "browser"); break;
                case "focus": _web.Focus(); break;
                case "quit": Quit("asked by the browser"); break;
                case "ping": HostProgram.Send("pong", A0()); break;
            }
        }
        catch (Exception ex) { AdLog.Ie("helper ERROR handling " + cmd + ": " + ex.Message); }
    }

    public void Quit(string why)
    {
        if (_quitting) return;
        _quitting = true;
        AdLog.Ie("helper closing: " + why);
        _poll.Stop();
        try { _fs?.Dispose(); } catch { }
        Close();
    }

    /// <summary>Tab shortcuts typed while the IE page has the keyboard go back to the browser window.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _fs != null && _fs.Active) _fs.RequestExit();
        if (keyData == Keys.F5) { _web.Refresh(WebBrowserRefreshOption.Completely); return true; }
        if (IeProtocol.ForwardKey((int)keyData)) { HostProgram.Send("key", ((int)keyData).ToString(System.Globalization.CultureInfo.InvariantCulture)); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
