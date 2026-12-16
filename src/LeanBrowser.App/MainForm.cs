using CefSharp;
using LeanBrowser.Core;

namespace LeanBrowser.App;

sealed class MainForm : Form
{
    public static event EventHandler<MainForm>? WindowCreated;
    static readonly Color PrivateBack = Color.FromArgb(58, 36, 84), PrivateTab = Color.FromArgb(92, 58, 130), IeTabColor = Color.FromArgb(214, 226, 240);

    readonly bool _isPrivateWindow;
    readonly TabControl _tabs = new() { Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed, Padding = new Point(14, 4), ShowToolTips = true };
    readonly TabPage _plusPage = new("   ") { ToolTipText = "New tab (Ctrl+T)" };
    readonly ToolStripDropDownButton _hiddenBtn = new("Hidden tabs (0)") { Enabled = false, ToolTipText = "Hidden tabs keep running; pick one to show it again" };
    readonly List<TabPage> _hidden = new();
    readonly Panel _hiddenHost = new() { Location = new Point(-30000, -30000), Size = new Size(1280, 800), TabStop = false };
    readonly Font _plusFont = new("Segoe UI", 11f, FontStyle.Bold);
    int _tabChars = 30;
    bool _immersive; FormBorderStyle _preBorder; FormWindowState _preState; Rectangle _preBounds;
    readonly ToolStrip _nav = new() { GripStyle = ToolStripGripStyle.Hidden, Stretch = true };
    readonly ToolStrip _tools = new() { GripStyle = ToolStripGripStyle.Hidden, Stretch = true };
    readonly StatusStrip _statusBar = new();
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _blocked = new();
    readonly ToolStripTextBox _address = new() { AutoSize = false, Width = 600 };
    readonly ToolStripDropDownButton _engine = new() { ToolTipText = "Search engine for the address bar" };
    readonly ToolStripButton _star = new("\u2606") { ToolTipText = "Bookmark this page" };
    readonly ToolStripDropDownButton _bookmarksMenu = new("Bookmarks");
    readonly ToolStripSplitButton _shield = new("Shield: On") { ToolTipText = "Ad and tracker blocking for this site (click to toggle)" };
    readonly ToolStripButton _autoRefresh = new("Auto refresh") { ToolTipText = "Auto Refresh for this tab" };
#if !STANDARD
    readonly ToolStripButton _alerts = new("Alerts: 0") { ToolTipText = "Job Alert emergencies" };
    readonly ToolStripDropDownButton _filters = new("Filters") { ToolTipText = "Presets for the orders screen" };
#endif
    readonly ToolStripDropDownButton _ie = new("IE mode (CCTV)") { ToolTipText = "Open this site in IE mode for the Hikvision plugin" };
    readonly ToolStripDropDownButton _vpn = new("VPN") { ToolTipText = "Switch whole-PC VPN profile" };
    readonly ToolStripDropDownButton _menu = new("\u2630 Menu");
    readonly ToolStripButton _playInPlayer = new("Play in player") { Visible = false, ToolTipText = "Open this YouTube live stream or premiere in mpv (downloaded on first use)" };
    readonly ToolStripDropDownButton _pw = new("Sign in") { ToolTipText = "Passwords: sign in with your Windows account to unlock saved logins" };
    readonly SaveLoginBar _saveBar = new();
    readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 1000 };

    public IEnumerable<CefTab> CefTabs => _tabs.TabPages.Cast<TabPage>().Concat(_hidden).Select(p => p.Tag).OfType<CefTab>();
    int RealCount => _tabs.TabCount - 1; // the last page is always the "+" button
    IBrowserTab? Current => _tabs.SelectedTab?.Tag as IBrowserTab;

    public MainForm(bool isPrivate)
    {
        _isPrivateWindow = isPrivate;
        Text = isPrivate ? "Lean Browser - Private" : "Lean Browser";
        Width = 1320; Height = 900; StartPosition = FormStartPosition.WindowsDefaultLocation; KeyPreview = true;

        _nav.Items.AddRange(new ToolStripItem[]
        {
            Btn("\u2190", "Back (Alt+Left)", () => Current?.GoBack()), Btn("\u2192", "Forward (Alt+Right)", () => Current?.GoForward()),
            Btn("\u21bb", "Reload (F5)", () => Current?.Reload()), Btn("+", "New tab (Ctrl+T)", () => OpenTab(HomeUrl)),
            Btn("\u2715", "Close tab (Ctrl+W)", CloseCurrentTab),
            _address, _engine, _star, _playInPlayer, _pw, _menu,
        });
        _tools.Items.AddRange(new ToolStripItem[] { _hiddenBtn, new ToolStripSeparator(), _bookmarksMenu, new ToolStripSeparator(), _shield, _autoRefresh,
#if !STANDARD
            _alerts, _filters,
#endif
            new ToolStripSeparator(), _ie, _vpn });
        _statusBar.Items.AddRange(new ToolStripItem[] { _status, _blocked });
        _address.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        _address.AutoCompleteSource = AutoCompleteSource.CustomSource;
        _address.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(_address.Text); } };
        _address.Enter += (_, _) => BeginInvoke(new Action(() => _address.SelectAll()));

        _shield.ButtonClick += (_, _) => ToggleShield();
        _shield.DropDownOpening += (_, _) => Diag.Log("menus", "shield menu opened");
        _shield.DropDownOpening += (_, _) => BuildShieldMenu();
        _autoRefresh.Click += (_, _) => { if (Current is CefTab t) ShowAutoRefresh(t); else MessageBox.Show(this, "Auto Refresh works in normal and private tabs, not IE mode.", "Auto Refresh"); };
#if !STANDARD
        _alerts.Click += (_, _) => ShowJobAlerts();
        _filters.DropDownOpening += (_, _) => Diag.Log("menus", "filters menu opened");
        _filters.DropDownOpening += async (_, _) => await BuildFiltersMenu();
#endif
        _ie.DropDownOpening += (_, _) => Diag.Log("menus", "ie menu opened");
        _ie.DropDownOpening += (_, _) => BuildIeMenu();
        _vpn.DropDownOpening += (_, _) => Diag.Log("menus", "vpn menu opened");
        _vpn.DropDownOpening += (_, _) => BuildVpnMenu();
        _hiddenBtn.DropDownOpening += (_, _) => Diag.Log("menus", "hidden menu opened");
        _hiddenBtn.DropDownOpening += (_, _) => BuildHiddenMenu();
        MenuFit.Attach(_nav, this); MenuFit.Attach(_tools, this);
        _pw.DropDownOpening += (_, _) => { Diag.Log("menus", "passwords menu opened"); BuildPasswordsMenu(); };
        PasswordManager.Changed += OnPasswordsChanged;
        FormClosed += (_, _) => PasswordManager.Changed -= OnPasswordsChanged;
        _saveBar.SaveRequested += SaveLogin;
        _saveBar.NeverRequested += h => { PasswordManager.SetNeverSave(h); Diag.Log("passwords", "never save logins for " + h); };
        UpdatePasswordButton();
        try { Icon = AppIcon.Get(); } catch { }
        foreach (var k in AppState.Sites.All.Where(kv => kv.Value.IeMode && SiteRules.NeverIe(kv.Key)).Select(kv => kv.Key).ToList())
        { AppState.Sites.SetIeMode(k, false); AppState.SaveSites(); Diag.Log("settings", "removed a saved IE-mode rule for " + k + " (that site never runs in the IE tab)", DiagLevel.Warn); } // YouTube etc. never run in the IE tab
        _star.Click += (_, _) => ToggleBookmark();
        BuildEngineMenu(); BuildMainMenu(); BuildBookmarksMenu();
        AppState.BookmarksChanged += OnBookmarksChanged;
#if !STANDARD
        JobAlertService.Changed += OnAlertsChanged;
#endif
        AdBlock.Updated += OnAdblockUpdated;

        if (isPrivate)
        {
            _nav.BackColor = _tools.BackColor = _statusBar.BackColor = PrivateBack;
            foreach (ToolStripItem i in _nav.Items.Cast<ToolStripItem>().Concat(_tools.Items.Cast<ToolStripItem>())) if (i is not ToolStripTextBox) i.ForeColor = Color.White;
            _status.ForeColor = _blocked.ForeColor = Color.White;
        }

        Load += (_, _) => { Theme.Register(this); ApplyThemeChrome(); };
        Theme.Changed += ApplyThemeChrome;
        FormClosed += (_, _) => Theme.Changed -= ApplyThemeChrome;
        _tabs.DrawItem += DrawTab;
        _tabs.TabPages.Add(_plusPage);
        _tabs.SelectedIndexChanged += (_, _) => { if (_immersive) ExitImmersive(); UpdateChrome(); };
        _tabs.Selecting += (_, e) => { if (e.TabPage == _plusPage) e.Cancel = true; };
        _tabs.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left && TabAt(e.Location) == _tabs.TabCount - 1) BeginInvoke(new Action(() => OpenTab(HomeUrl))); };
        _tabs.MouseUp += OnTabMouseUp;
        Resize += (_, _) => { FitAddress(); FitTabs(); _hiddenHost.Size = ClientSize; LayoutImmersive(); };
        _uiTimer.Tick += (_, _) => UpdateLive();
        _playInPlayer.Click += async (_, _) => await PlayInPlayerAsync();
        _uiTimer.Start();

        Controls.Add(_hiddenHost); Controls.Add(_tabs); Controls.Add(_saveBar); Controls.Add(_tools); Controls.Add(_nav); Controls.Add(_statusBar);
        AppState.Windows.Add(this);
        FormClosing += OnClosing;
        FormClosed += (_, _) =>
        {
            AppState.Windows.Remove(this);
            AppState.BookmarksChanged -= OnBookmarksChanged;
#if !STANDARD
            JobAlertService.Changed -= OnAlertsChanged;
#endif
            AdBlock.Updated -= OnAdblockUpdated;
        };
        RefreshAutocomplete();
        FitAddress();
#if !STANDARD
        OnAlertsChanged(null, EventArgs.Empty);
#endif
        WindowCreated?.Invoke(this, this);
    }

    void OnBookmarksChanged(object? s, EventArgs e) { if (!IsDisposed) BeginInvoke(new Action(() => { BuildBookmarksMenu(); UpdateChrome(); RefreshAutocomplete(); })); }
    void OnAdblockUpdated(object? s, EventArgs e)
    {
        if (IsDisposed) return;
        BeginInvoke(new Action(() =>
        {
            // new engine: forget scripts built from the old one; they're re-registered on each tab's next navigation
            foreach (var tp in _tabs.TabPages.Cast<TabPage>()) if (tp.Tag is CefTab ct) _ = ct.ResetAdScriptsAsync();
            UpdateChrome();
        }));
    }
#if !STANDARD
    void OnAlertsChanged(object? s, EventArgs e)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(new Action(() => OnAlertsChanged(s, e))); return; }
        int n = JobAlertService.Tracker.ActiveCount;
        _alerts.Text = "Alerts: " + n;
        _alerts.BackColor = n > 0 ? Color.FromArgb(179, 59, 50) : (_isPrivateWindow ? PrivateBack : SystemColors.Control);
        _alerts.ForeColor = n > 0 || _isPrivateWindow ? Color.White : SystemColors.ControlText;
    }
#endif

    public static string HomeUrl
    {
        get
        {
            var u = new Uri(SearchEngines.Get(AppState.SearchEngine).WebUrl.Replace("{q}", ""));
            return u.Scheme + "://" + u.Host + "/";
        }
    }

    public static MainForm OpenNewWindow(string url, bool isPrivate)
    {
        var f = new MainForm(isPrivate);
        f.OpenTab(url);
        f.Show();
        return f;
    }

    static ToolStripButton Btn(string text, string tip, Action a) { var b = new ToolStripButton(text) { ToolTipText = tip }; b.Click += (_, _) => a(); return b; }

    // ----- tabs -----

    static string DiagUrl(string url, bool priv) => priv ? "(private tab)" : url;

    public void OpenTab(string url, bool? isPrivate = null, bool? forceIe = null, int at = -1)
    {
        bool priv = isPrivate ?? _isPrivateWindow;
        bool ie = !priv && (forceIe ?? AppState.Sites.IsIeMode(url)) && !SiteRules.NeverIe(url);
        IBrowserTab tab;
        if (ie)
        {
            var it = new IeTab();
            it.WantsChromium += u => BeginInvoke(new Action(() => OpenTab(u, isPrivate: false, forceIe: false)));
            it.FullscreenChanged += on => BeginInvoke(new Action(() => { if (on && Current == it) EnterImmersive(it); else if (!on) ExitImmersive(); }));
            tab = it; tab.Navigate(url);
        }
        else
        {
            var c = new CefTab(this, url, priv);
            c.AutoRefresh.Changed += (_, _) => { if (c == Current) UpdateLive(); };
            tab = c;
        }
        var page = new TabPage(priv ? "Private" : "New tab") { Tag = tab };
        page.Controls.Add(tab.View);
        tab.StateChanged += (_, _) => { if (IsDisposed) return; SetLabel(page); if (tab == Current) UpdateChrome(); };
        if (!_tabs.IsHandleCreated) { var _ = _tabs.Handle; } // TabPages.Insert is silently ignored before the handle exists
        int idx = at >= 0 && at < _tabs.TabCount ? at : _tabs.TabCount - 1;
        Diag.Log("tabs", "opened " + (priv ? "private " : "") + (ie ? "IE-mode " : "") + "tab " + DiagUrl(url, priv));
        _tabs.TabPages.Insert(idx, page);
        _tabs.SelectedTab = page;
        FitTabs();
        UpdateChrome();
    }

    static string TabLabel(IBrowserTab t) => (t.IsPrivate ? "\U0001F576 " : t.IsIeMode ? "[IE] " : "") + t.Title;

    /// <summary>Tabs shrink to share the strip (down to a few characters each); past that the strip's own arrows scroll.</summary>
    void FitTabs()
    {
        int n = Math.Max(1, RealCount);
        int per = Math.Max(60, (_tabs.ClientSize.Width - 50) / n);
        _tabChars = Math.Max(4, Math.Min(30, (per - 48) / 7));
        foreach (TabPage p in _tabs.TabPages) SetLabel(p);
    }

    void SetLabel(TabPage page)
    {
        if (page.Tag is not IBrowserTab t) return;
        var full = TabLabel(t);
        var text = Short2(full, _tabChars) + "      "; // trailing room for the close button
        if (page.Text != text) page.Text = text;
        var tip = full + "\n" + t.Url;
        if (page.ToolTipText != tip) page.ToolTipText = tip;
    }

    int TabAt(Point p) { for (int i = 0; i < _tabs.TabCount; i++) if (_tabs.GetTabRect(i).Contains(p)) return i; return -1; }
    static Rectangle CloseRect(Rectangle tab) => new(tab.Right - 20, tab.Top + (tab.Height - 16) / 2, 16, 16);

    void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _tabs.TabCount) return;
        var page = _tabs.TabPages[e.Index];
        if (page == _plusPage)
        {
            using (var pb = new SolidBrush(_isPrivateWindow ? PrivateBack : Theme.Current.TabStrip)) e.Graphics.FillRectangle(pb, e.Bounds);
            TextRenderer.DrawText(e.Graphics, "+", _plusFont, e.Bounds, _isPrivateWindow ? Color.White : Theme.Current.TabText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        var tab = page.Tag as IBrowserTab;
        bool sel = e.Index == _tabs.SelectedIndex;
        Color back = tab?.IsPrivate == true ? PrivateTab : tab?.IsIeMode == true && !Theme.Current.Dark ? IeTabColor : sel ? Theme.Current.TabActive : Theme.Current.TabInactive;
        Color fore = tab?.IsPrivate == true ? Color.White : sel ? Theme.Current.TabActiveText : Theme.Current.TabText;
        using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
        if (sel) using (var p = new Pen(tab?.IsPrivate == true ? Color.White : Theme.Current.Border, 2)) e.Graphics.DrawLine(p, e.Bounds.Left + 2, e.Bounds.Bottom - 2, e.Bounds.Right - 2, e.Bounds.Bottom - 2);
        var textRect = new Rectangle(e.Bounds.Left, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 22), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, page.Text.TrimEnd(), Font, textRect, fore, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.LeftAndRightPadding | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, "\u00d7", Font, CloseRect(e.Bounds), fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    public bool IsForegroundTab(CefTab t) => ActiveForm == this && WindowState != FormWindowState.Minimized && Current == t;

    void CloseCurrentTab() { if (_tabs.SelectedTab != null) CloseTab(_tabs.SelectedTab); }

    void CloseTab(TabPage tp)
    {
        if (tp == _plusPage) return;
        var t = tp.Tag as IBrowserTab;
        if (t != null) Diag.Log("tabs", "closed " + (t.IsIeMode ? "IE-mode " : "") + (_hidden.Contains(tp) ? "hidden " : "") + "tab " + DiagUrl(t.Url, t.IsPrivate));
        if (_hidden.Remove(tp)) { t?.Close(); tp.Dispose(); UpdateHiddenButton(); return; }
        SelectNeighbour(tp);
        _tabs.TabPages.Remove(tp);
        t?.Close();
        tp.Dispose();
        if (RealCount == 0) { if (_hidden.Count > 0) ShowHidden(_hidden[0]); else { Close(); return; } }
        FitTabs();
    }

    /// <summary>Before removing the selected tab, select the one to its left (or right) so the "+" page never gets selected.</summary>
    void SelectNeighbour(TabPage tp)
    {
        if (_tabs.SelectedTab != tp) return;
        int i = _tabs.TabPages.IndexOf(tp);
        TabPage? next = i > 0 ? _tabs.TabPages[i - 1] : (i + 1 < RealCount ? _tabs.TabPages[i + 1] : null);
        if (next != null) _tabs.SelectedTab = next;
    }

    void OnClosing(object? s, FormClosingEventArgs e)
    {
        // Session restore covers normal tabs of the last normal window only; private tabs are never saved.
        if (!_isPrivateWindow && AppState.Windows.Count(w => !w._isPrivateWindow) == 1)
        {
            var lines = _tabs.TabPages.Cast<TabPage>().Select(p => (p, hid: false)).Concat(_hidden.Select(p => (p, hid: true)))
                .Select(x => (t: x.p.Tag as IBrowserTab, x.hid)).Where(x => x.t != null && !x.t.IsPrivate && x.t.Url.StartsWith("http"))
                .Select(x => (x.t!.IsIeMode ? "ie\t" : "web\t") + x.t.Url + (x.hid ? "\thidden" : ""));
            AppPaths.WriteText(AppPaths.Session, string.Join("\n", lines));
        }
        foreach (var tp in _tabs.TabPages.Cast<TabPage>().Concat(_hidden).ToList()) { (tp.Tag as IBrowserTab)?.Close(); }
    }

    public void RestoreSessionOrHome()
    {
        var toHide = new List<TabPage>();
        if (!_isPrivateWindow)
            foreach (var line in AppPaths.ReadText(AppPaths.Session).Split('\n'))
            {
                var p = line.TrimEnd('\r').Split('\t');
                if (p.Length < 2 || !p[1].StartsWith("http")) continue;
                OpenTab(p[1], forceIe: p[0] == "ie");
                if (p.Length > 2 && p[2] == "hidden" && _tabs.SelectedTab != null) toHide.Add(_tabs.SelectedTab);
            }
        foreach (var tp in toHide) HideTab(tp);
        if (RealCount == 0) OpenTab(HomeUrl);
    }

    // ----- navigation -----

    void Go(string text)
    {
        var url = SearchEngines.ResolveInput(text, AppState.SearchEngine, AppState.ImagesMode);
        if (url.Length == 0) return;
        bool wantIe = !_isPrivateWindow && AppState.Sites.IsIeMode(url);
        if (Current == null || Current.IsIeMode != wantIe || (Current.IsPrivate != _isPrivateWindow && !Current.IsPrivate)) OpenTab(url);
        else Current.Navigate(url);
        Current?.View.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.T: OpenTab(HomeUrl); return true;
            case Keys.Control | Keys.Shift | Keys.N: OpenNewWindow(HomeUrl, true); return true;
            case Keys.Control | Keys.N: OpenNewWindow(HomeUrl, false); return true;
            case Keys.Control | Keys.W: CloseCurrentTab(); return true;
            case Keys.Control | Keys.L: case Keys.F6: _address.Focus(); _address.SelectAll(); return true;
            case Keys.F5: Current?.Reload(); return true;
            case Keys.Alt | Keys.Left: Current?.GoBack(); return true;
            case Keys.Alt | Keys.Right: Current?.GoForward(); return true;
            case Keys.Control | Keys.D: ToggleBookmark(); return true;
            case Keys.Control | Keys.Tab: if (RealCount > 1) _tabs.SelectedIndex = (_tabs.SelectedIndex + 1) % RealCount; return true;
            case Keys.Control | Keys.Shift | Keys.Tab: if (RealCount > 1) _tabs.SelectedIndex = (_tabs.SelectedIndex + RealCount - 1) % RealCount; return true;
            case Keys.Escape when _immersive: (Current as IeTab)?.Fullscreen?.RequestExit(); ExitImmersive(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ----- chrome updates -----

    void UpdateChrome()
    {
        var c = Current;
        if (c == null) return;
        if (!_address.Focused) _address.Text = c.Url;
        _star.Text = AppState.Bookmarks.Contains(c.Url) ? "\u2605" : "\u2606";
        bool cef = c is CefTab;
        _shield.Enabled = cef; _autoRefresh.Enabled = cef;
#if !STANDARD
        _filters.Enabled = cef;
#endif
        _shield.Text = !cef ? "Shield: n/a" : AppState.Sites.IsBlockingEnabled(c.Url) ? "Shield: On" : "Shield: Off";
        _ie.Enabled = !_isPrivateWindow && !c.IsPrivate;
        _ie.ToolTipText = _ie.Enabled ? "Open this site in IE mode for the Hikvision plugin" : "IE mode isn't available for private tabs (MSHTML shares the normal Windows cookie store).";
        Text = c.Title + (_isPrivateWindow ? " - Lean Browser (Private)" : " - Lean Browser");
        UpdateLive();
    }

    void ApplyThemeChrome()
    {
        if (IsDisposed) return;
        var p = Theme.Current;
        BackColor = p.Window;
        _tabs.BackColor = p.TabStrip;
        if (!_isPrivateWindow)
        {
            _nav.BackColor = _tools.BackColor = _statusBar.BackColor = p.Panel;
            foreach (ToolStripItem i in _nav.Items.Cast<ToolStripItem>().Concat(_tools.Items.Cast<ToolStripItem>())) if (i is not ToolStripTextBox) i.ForeColor = p.Text;
            _status.ForeColor = _blocked.ForeColor = p.Text;
        }
        foreach (ToolStripItem i in _nav.Items.Cast<ToolStripItem>().Concat(_tools.Items.Cast<ToolStripItem>())) if (i is ToolStripDropDownItem dd) Theme.ApplyDropDown(dd.DropDown);
        _address.BackColor = p.Input; _address.ForeColor = p.InputText;
        _tabs.Invalidate(); Invalidate(true);
    }

    async Task PlayInPlayerAsync()
    {
        if (Current is not CefTab t || !t.LiveOffer) return;
        var url = t.LiveUrl.Length > 0 ? t.LiveUrl : t.Url; var title = t.LiveTitle;
        Diag.Log("menus", "Play in player clicked");
        try
        {
            if (!ExternalPlayer.Installed)
            {
                var size = "about 60 MB";
                if (MessageBox.Show(this, "Playing in mpv needs the portable mpv player and yt-dlp (" + size + ", one-time download).\n\nThey are downloaded from their official GitHub releases into the Lean Browser data folder and checked against the published SHA-256 before use.\n\nDownload now?", "Play in player", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                _status.Text = "Downloading the player...";
                await ExternalPlayer.EnsureInstalled(msg => { try { BeginInvoke(new Action(() => _status.Text = msg)); } catch { } });
            }
            ExternalPlayer.Play(url, title);
            _status.Text = "Opened in mpv.";
        }
        catch (Exception ex)
        {
            Diag.Log("player", "Play in player failed: " + ex.Message, DiagLevel.Error);
            MessageBox.Show(this, "Couldn't play this in mpv.\n\n" + ex.Message + "\n\nCheck the internet connection and try again. Details are in Diagnostics.", "Play in player", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void UpdateLive()
    {
        PasswordManager.Tick();
        var liveNow = Current is CefTab lt && lt.LiveOffer;
        if (_playInPlayer.Visible != liveNow) { _playInPlayer.Visible = liveNow; FitAddress(); }
        if (Current is CefTab t)
        {
            var a = t.AutoRefresh;
            _autoRefresh.Text = a.Running ? $"\u21bb {(int)a.Remaining.TotalMinutes}:{a.Remaining.Seconds:00}" + (a.Problem ? " !" : "") : "Auto refresh";
            _blocked.Text = AppState.Sites.IsBlockingEnabled(t.Url) ? $"Blocked on this page: {t.BlockedCount}" : "Shield off for this site";
            _status.Text = a.Running ? "Auto refresh: " + a.Status : (t.IsPrivate ? "Private tab: no history, cookies or storage are kept after the last private tab closes." : AdBlock.Status);
        }
        foreach (TabPage tp in _tabs.TabPages) if (tp.Tag is IeTab ie) ie.Poll(); // MSHTML title changes don't always raise events
        if (Current is IeTab) { _autoRefresh.Text = "Auto refresh"; _blocked.Text = ""; _status.Text = "IE mode (MSHTML) for the CCTV viewer. No ad blocking or other features run here."; }
    }

    void FitAddress()
    {
        int used = 0;
        foreach (ToolStripItem i in _nav.Items) if (i != _address) used += i.Width + i.Margin.Horizontal;
        _address.Width = Math.Max(200, _nav.ClientSize.Width - used - 30);
    }

    void RefreshAutocomplete()
    {
        var src = new AutoCompleteStringCollection();
        src.AddRange(AppState.Bookmarks.Items.Select(b => b.Url).Concat(AppState.History.Items.Take(2000).Select(h => h.Url)).Distinct().ToArray());
        _address.AutoCompleteCustomSource = src;
    }

    // ----- menus -----

    void BuildEngineMenu()
    {
        _engine.DropDownItems.Clear();
        foreach (var e in SearchEngines.All)
        {
            var id = e.Id;
            var item = new ToolStripMenuItem(e.Name) { Checked = AppState.SearchEngine == id };
            item.Click += (_, _) => { AppState.SearchEngine = id; Diag.Log("settings", "search engine set to " + id); BuildEngineMenu(); };
            _engine.DropDownItems.Add(item);
        }
        _engine.DropDownItems.Add(new ToolStripSeparator());
        var img = new ToolStripMenuItem("Images mode (searches go to image search)") { Checked = AppState.ImagesMode };
        img.Click += (_, _) => { AppState.ImagesMode = !AppState.ImagesMode; BuildEngineMenu(); };
        _engine.DropDownItems.Add(img);
        _engine.DropDownItems.Add(new ToolStripMenuItem("No search suggestions are fetched from any engine.") { Enabled = false });
        _engine.Text = SearchEngines.Get(AppState.SearchEngine).Name + (AppState.ImagesMode ? " Images" : "");
    }

    // ----- passwords -----

    void OnPasswordsChanged() { if (!IsDisposed) BeginInvoke(new Action(() => { UpdatePasswordButton(); foreach (var t in CefTabs) t.RefreshPasswordState(); if (!PasswordManager.Session.Unlocked) _saveBar.HideBar(); })); }

    void UpdatePasswordButton()
    {
        var text = PasswordManager.Session.Unlocked ? "Signed in" : "Sign in";
        if (_pw.Text != text) _pw.Text = text;
    }

    void BuildPasswordsMenu()
    {
        _pw.DropDownItems.Clear();
        if (!PasswordManager.Session.Unlocked)
        {
            Add(_pw, "Sign in with your Windows account...", () => PasswordManager.SignIn(this, "Sign in to unlock your saved logins"));
            _pw.DropDownItems.Add(new ToolStripMenuItem("Saved logins stay locked until you sign in.") { Enabled = false });
        }
        else
        {
            Add(_pw, "Saved logins...", () => { using var f = new PasswordsForm(); f.ShowDialog(this); });
            Add(_pw, "Sign out (lock saved logins)", PasswordManager.SignOut);
        }
        var pm = _pw;
        Add(pm, "Auto-lock settings...", () => { if (!PasswordManager.Session.Unlocked && !PasswordManager.SignIn(this, "Sign in to change password settings")) return; using var f = new PasswordsForm(); f.ShowDialog(this); });
    }

    /// <summary>Save offer from a submitted login form. Saving needs the vault unlocked, so it asks to sign in first if needed.
    /// Nothing is ever saved without clicking Save.</summary>
    internal void OfferSaveLogin(string host, string user, string pass, bool update)
    {
        if (_isPrivateWindow) return;
        _saveBar.Offer(host, user, pass, update);
    }

    void SaveLogin(string host, string user, string pass)
    {
        if (!PasswordManager.Session.Unlocked && !PasswordManager.SignIn(this, "Sign in to save this login")) { Diag.Log("passwords", "save for " + host + " cancelled: not signed in", DiagLevel.Warn); return; }
        var what = VaultCore.Upsert(PasswordManager.Session.Entries, host, user, pass);
        PasswordManager.SaveVault();
        Diag.Log("passwords", "login " + what + " for " + host, DiagLevel.Ok);
        foreach (var t in CefTabs) t.RefreshPasswordState();
    }

    /// <summary>Key button in a login field: pick which saved login to fill (a menu inside the window). Never submits.</summary>
    internal void PickLogin(CefTab tab, IFrame frame, string key)
    {
        if (tab.IsPrivate) return;
        if (!PasswordManager.Session.Unlocked)
        {
            if (!PasswordManager.SignIn(this, "Sign in to fill a saved login")) return;
            tab.RefreshPasswordState();
        }
        var matches = VaultCore.Matches(PasswordManager.Session.Entries, "https://" + key + "/");
        var m = new ContextMenuStrip();
        if (matches.Count == 0) m.Items.Add(new ToolStripMenuItem("No saved login for " + key) { Enabled = false });
        foreach (var e in matches)
        {
            var entry = e;
            var it = new ToolStripMenuItem(entry.Username.Length > 0 ? entry.Username : "(no username)");
            it.Click += (_, _) => BeginInvoke(new Action(() => { if (PasswordManager.Session.Unlocked) tab.FillLogin(frame, entry); }));
            m.Items.Add(it);
        }
        m.Items.Add(new ToolStripSeparator());
        var mgr = new ToolStripMenuItem("Saved logins..."); mgr.Click += (_, _) => BeginInvoke(new Action(() => { if (PasswordManager.Session.Unlocked) { using var f = new PasswordsForm(); f.ShowDialog(this); } }));
        m.Items.Add(mgr);
        m.Closed += (_, _) => BeginInvoke(new Action(m.Dispose));
        MenuFit.ShowAt(m, this, Cursor.Position);
    }

    static DiagnosticsForm? _diagForm;
    internal static void ShowDiagnostics()
    {
        Diag.Log("menus", "Diagnostics window opened");
        if (_diagForm == null || _diagForm.IsDisposed) { _diagForm = new DiagnosticsForm(); _diagForm.Show(); }
        else { if (_diagForm.WindowState == FormWindowState.Minimized) _diagForm.WindowState = FormWindowState.Normal; _diagForm.Activate(); }
    }

    void BuildMainMenu()
    {
        _menu.DropDownItems.Clear();
        Add(_menu, "New tab (Ctrl+T)", () => OpenTab(HomeUrl));
        if (!_isPrivateWindow) Add(_menu, "New private tab", () => OpenTab(HomeUrl, isPrivate: true));
        Add(_menu, "New window (Ctrl+N)", () => OpenNewWindow(HomeUrl, false));
        Add(_menu, "New private window (Ctrl+Shift+N)", () => OpenNewWindow(HomeUrl, true));
        _menu.DropDownItems.Add(new ToolStripSeparator());
        Add(_menu, "Clear history", () => { AppState.History.Clear(); AppState.SaveHistory(); RefreshAutocomplete(); });
#if !STANDARD
        var tm = new ToolStripMenuItem("Totalmobile features (Auto Refresh, Job Alert, Total Filters)") { Checked = AppState.PageScriptsEnabled };
        tm.Click += (_, _) => { AppState.PageScriptsEnabled = !AppState.PageScriptsEnabled; Diag.Log("settings", "Totalmobile features " + (AppState.PageScriptsEnabled ? "on" : "off")); BuildMainMenu(); MessageBox.Show(this, "Takes effect on the next page load.", "Lean Browser"); };
        _menu.DropDownItems.Add(tm);
        if (Current is CefTab alsoTab && SiteGate.HostOf(alsoTab.Url) is string alsoHost && alsoHost.Length > 0 && !SiteGate.IsTotalmobileHost(alsoHost))
        {
            var also = new ToolStripMenuItem("Also run Job Alert and Total Filters on " + alsoHost) { Checked = SiteGate.IsAlsoSite(alsoTab.Url) };
            also.Click += (_, _) => { SiteGate.SetAlsoSite(alsoTab.Url, !SiteGate.IsAlsoSite(alsoTab.Url)); BuildMainMenu(); MessageBox.Show(this, "Takes effect on the next page load.", "Lean Browser"); };
            _menu.DropDownItems.Add(also);
        }
#else
        var tm = new ToolStripMenuItem("Page scripts (Auto Refresh)") { Checked = AppState.PageScriptsEnabled };
        tm.Click += (_, _) => { AppState.PageScriptsEnabled = !AppState.PageScriptsEnabled; Diag.Log("settings", "Auto Refresh scripts " + (AppState.PageScriptsEnabled ? "on" : "off")); BuildMainMenu(); MessageBox.Show(this, "Takes effect on the next page load.", "Lean Browser"); };
        _menu.DropDownItems.Add(tm);
#endif
        var ryd = new ToolStripMenuItem("Show YouTube dislikes (Return YouTube Dislike)") { Checked = AppState.ShowDislikes };
        ryd.Click += (_, _) => { AppState.ShowDislikes = !AppState.ShowDislikes; Diag.Log("settings", "YouTube dislikes " + (AppState.ShowDislikes ? "on" : "off")); BuildMainMenu(); foreach (var c in CefTabs) c.SetDislikes(AppState.ShowDislikes); };
        _menu.DropDownItems.Add(ryd);
        var themeMenu = new ToolStripMenuItem("Theme");
        foreach (var (key, label) in new[] { ("system", "System (follow Windows light/dark)"), ("light", "Light"), ("dark", "Dark"), ("ledger", "Ledger") })
        {
            var ti = new ToolStripMenuItem(label) { Checked = Theme.Choice == key };
            ti.Click += (_, _) => { Diag.Log("menus", "Theme > " + label); Theme.Choice = key; BuildMainMenu(); };
            themeMenu.DropDownItems.Add(ti);
        }
        _menu.DropDownItems.Add(themeMenu);
        Add(_menu, "Diagnostics...", ShowDiagnostics);
        Add(_menu, "Open data folder", () => ProcessGroup.OpenOutsideJob("explorer.exe", AppPaths.Root));
        Add(_menu, "About", () => MessageBox.Show(this, "Lean Browser 0.4.0 by StandingInRed Studios.\nEngine: Chromium " + CefSharp.Cef.ChromiumVersion + " (CEF " + CefSharp.Cef.CefVersion + ") via CefSharp.\nNo telemetry, no crash reporter, no Google sign-in or sync.\nAd blocking: " + AdBlock.Status, "About"));
    }

    static void Add(ToolStripDropDownItem m, string text, Action a)
    {
        var i = new ToolStripMenuItem(text);
        i.Click += (_, _) => { Diag.Log("menus", (m.Text.Length > 0 ? m.Text.Replace("&", "") + " > " : "") + text.Replace("&", "")); a(); };
        m.DropDownItems.Add(i);
    }

    void BuildBookmarksMenu()
    {
        _bookmarksMenu.DropDownItems.Clear();
        Add(_bookmarksMenu, "Bookmark this page (Ctrl+D)", ToggleBookmark);
        _bookmarksMenu.DropDownItems.Add(new ToolStripSeparator());
        if (AppState.Bookmarks.Items.Count == 0) _bookmarksMenu.DropDownItems.Add(new ToolStripMenuItem("(none yet)") { Enabled = false });
        foreach (var b in AppState.Bookmarks.Items)
        {
            var u = b.Url;
            var item = new ToolStripMenuItem(Short(b.Title)) { ToolTipText = u };
            item.Click += (_, _) => Go(u);
            var del = new ToolStripMenuItem("Delete"); del.Click += (_, _) => { AppState.Bookmarks.Remove(u); AppState.SaveBookmarks(); };
            var newTab = new ToolStripMenuItem("Open in new tab"); newTab.Click += (_, _) => OpenTab(u);
            item.DropDownItems.AddRange(new ToolStripItem[] { newTab, del });
            _bookmarksMenu.DropDownItems.Add(item);
        }
    }

    void ToggleBookmark()
    {
        var c = Current; if (c == null || !c.Url.StartsWith("http")) return;
        if (!AppState.Bookmarks.Add(c.Title, c.Url)) AppState.Bookmarks.Remove(c.Url);
        AppState.SaveBookmarks(); // allowed from private tabs too: it's an explicit action, nothing else is recorded
    }

    void ToggleShield()
    {
        if (Current is not CefTab t) return;
        AppState.Sites.ToggleBlocking(t.Url); AppState.SaveSites(); UpdateChrome();
        Diag.Log("settings", "Shield " + (AppState.Sites.IsBlockingEnabled(t.Url) ? "on" : "off") + " for " + SiteRules.KeyFor(t.Url));
        // drop the tab's document-start ad-block scripts first, so a page with the Shield off really loads without them
        t.ResetAdScriptsAsync().ContinueWith(_ => t.UI(t.Reload));
    }

    void BuildShieldMenu()
    {
        _shield.DropDownItems.Clear();
        void Info(string text) => _shield.DropDownItems.Add(new ToolStripMenuItem(text) { Enabled = false });
        Info(AdBlock.Status);
        Info($"Engine: {AdBlock.EngineName}, {AdBlock.RuleLines:N0} rule lines, lists {AdBlock.ListsLoaded}/{AdBlock.ListsTotal}, {AdBlock.ResourceCount} scriptlet/redirect resources");
        if (AdBlock.LastListReport.Length > 0) Info("Lists: " + Short2(AdBlock.LastListReport, 110));
        if (Current is CefTab ct)
        {
            _shield.DropDownItems.Add(new ToolStripSeparator());
            Info($"This page: {ct.BlockedCount} request(s) blocked");
            Info(ct.AbVia.Length == 0 ? "This page: page script not confirmed running (yet)" : $"This page: {ct.AbScriptlets} scriptlet(s) injected via {ct.AbVia}, {ct.AbHide} hide rule(s), {ct.AbProc} procedural rule(s), {ct.AbFrames} frame report(s)");
            if (ct.AbHtml.Length > 0) Info("HTML injection: " + Short2(ct.AbHtml, 100));
            if (ct.AbDevTools.Length > 0) Info("DevTools hook: " + Short2(ct.AbDevTools, 100));
            if (ct.AbError.Length > 0) Info("Scriptlet error: " + Short2(ct.AbError, 100));
            if (ct.YtAds >= 0) Info(ct.YtAds == 0 ? "YouTube player: no ad data left in this video's player response" : $"YouTube player: {ct.YtAds} ad entr(ies) still in the player response");
        }
        _shield.DropDownItems.Add(new ToolStripSeparator());
        Add(_shield, "Open adblock.log", () => { try { ProcessGroup.OpenOutsideJob("notepad.exe", AdLog.AdblockPath); } catch { } });
        Add(_shield, "Update filter lists now", () => AdBlock.StartBackgroundUpdate(force: true));
        if (Current is CefTab t) Add(_shield, (AppState.Sites.IsBlockingEnabled(t.Url) ? "Turn blocking off for " : "Turn blocking on for ") + SiteRules.KeyFor(t.Url), ToggleShield);
    }

    void ShowAutoRefresh(CefTab t)
    {
        if (!t.AutoRefresh.Running) t.AutoRefresh.LoadSiteOptions(looksLikeOrdersScreen: t.Url.IndexOf(string.Concat("total", "mobile"), StringComparison.OrdinalIgnoreCase) >= 0 || t.Url.IndexOf(".aspx", StringComparison.OrdinalIgnoreCase) >= 0);
        new AutoRefreshForm(t).Show(this);
    }

#if !STANDARD
    public void ShowJobAlerts()
    {
        if (InvokeRequired) { BeginInvoke(new Action(ShowJobAlerts)); return; }
        Activate();
        using var f = new JobAlertForm();
        f.ShowDialog(this);
    }

    async Task BuildFiltersMenu()
    {
        _filters.DropDownItems.Clear();
        if (Current is not CefTab t) return;
        var loading = new ToolStripMenuItem("Looking for the filter bar...") { Enabled = false };
        _filters.DropDownItems.Add(loading);
        var presets = new List<Dictionary<string, object>>();
        var builtin = (await t.EvalInAllFrames("window.TFPresets ? JSON.stringify(TFPresets.builtinPresets()) : null")).FirstOrDefault();
        if (builtin != null && Json.Any(builtin) is object[] arr) presets.AddRange(arr.OfType<Dictionary<string, object>>());
        if (Json.Any(AppState.Settings.Get("tf.user", "[]")) is object[] user) presets.AddRange(user.OfType<Dictionary<string, object>>());
        _filters.DropDownItems.Clear();
        if (presets.Count == 0) { Diag.Log("filters", "Filters menu: no presets (the Totalmobile orders screen isn't open in this tab)"); _filters.DropDownItems.Add(new ToolStripMenuItem("Open the Totalmobile orders screen first") { Enabled = false }); }
        foreach (var p in presets)
        {
            var preset = p;
            var name = p.TryGetValue("name", out var n) ? n?.ToString() ?? "Preset" : "Preset";
            Add(_filters, name, async () =>
            {
                _status.Text = "Applying " + name + "...";
                var res = await t.DispatchAsync(new Dictionary<string, object> { ["type"] = "tf:apply", ["preset"] = preset });
                var best = res.Select(Json.Obj).FirstOrDefault(d => d != null && !d.ContainsKey("error")) ?? res.Select(Json.Obj).FirstOrDefault();
                _status.Text = best == null ? "Total Filters: no filter bar found in this tab." : "Total Filters: " + Short2(Json.Serialize(best), 200);
                Diag.Log("filters", "preset \"" + name + "\": " + _status.Text, best == null ? DiagLevel.Warn : DiagLevel.Ok);
            });
        }
        _filters.DropDownItems.Add(new ToolStripSeparator());
        Add(_filters, "Save current filters as a preset...", async () =>
        {
            var bar = (await t.DispatchAsync(new { type = "tf:getFilterBar" })).Select(Json.Obj).FirstOrDefault(d => d != null && d.TryGetValue("parsed", out var pp) && pp != null);
            if (bar == null || bar["parsed"] is not Dictionary<string, object> parsed || !parsed.TryGetValue("fields", out var fields)) { MessageBox.Show(this, "Couldn't read the filter bar on this page.", "Total Filters"); return; }
            var name = Prompt.Ask(this, "Total Filters", "Name for this preset:", "My filters");
            if (string.IsNullOrWhiteSpace(name)) return;
            var list = (Json.Any(AppState.Settings.Get("tf.user", "[]")) as object[] ?? new object[0]).ToList();
            list.Add(new Dictionary<string, object> { ["id"] = "user-" + DateTime.Now.Ticks, ["name"] = name!, ["fields"] = fields });
            AppState.Settings.Set("tf.user", Json.Serialize(list)); AppState.SaveSettings();
            Diag.Log("filters", "saved a filter preset");
        });
        Add(_filters, "Delete saved presets...", () =>
        {
            if (MessageBox.Show(this, "Delete all your saved presets? Built-in presets stay.", "Total Filters", MessageBoxButtons.YesNo) == DialogResult.Yes)
            { AppState.Settings.Set("tf.user", "[]"); AppState.SaveSettings(); Diag.Log("filters", "deleted saved filter presets"); }
        });
        _filters.DropDownItems.Add(new ToolStripMenuItem("Only clicks filter controls, never booking/allocation/release.") { Enabled = false });
    }
#endif

    void BuildIeMenu()
    {
        _ie.DropDownItems.Clear();
        var c = Current; if (c == null) return;
        if (_isPrivateWindow || c.IsPrivate) { _ie.DropDownItems.Add(new ToolStripMenuItem("Not available in private tabs") { Enabled = false }); return; }
        var url = c.Url;
        if (!c.IsIeMode)
        {
            Add(_ie, "Open this site in IE mode (and remember it)", () =>
            {
                bool replace = true;
                if (!url.StartsWith("http") || SiteRules.NeverIe(url))
                {
                    // never convert YouTube/search pages; ask for the camera address and open it in its own IE tab instead
                    var a = Prompt.Ask(this, "IE mode", "IE mode is only for the CCTV viewer. Camera/NVR address:", "http://");
                    if (string.IsNullOrWhiteSpace(a) || a == "http://") return;
                    if (!a.Contains("://")) a = "http://" + a;
                    if (SiteRules.NeverIe(a)) { MessageBox.Show(this, "That site can't run in IE mode.", "IE mode"); return; }
                    url = a; replace = false;
                }
                AppState.Sites.SetIeMode(url, true); AppState.SaveSites();
                Diag.Log("settings", "IE mode remembered for " + SiteRules.KeyFor(url));
                var ask = MessageBox.Show(this, "Also add " + SiteRules.KeyFor(url) + " to Trusted Sites and allow ActiveX in that zone (your Windows account only)? The Hikvision plugin needs this.",
                    "IE mode", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (ask == DialogResult.Yes) MessageBox.Show(this, IeSetup.SetupSite(url), "IE mode");
                if (replace) ReplaceCurrent(url, ie: true); else OpenTab(url, forceIe: true);
            });
        }
        else
        {
            Add(_ie, "Set up Trusted Sites + ActiveX for this site", () => MessageBox.Show(this, IeSetup.SetupSite(url), "IE mode"));
            Add(_ie, "Plugin won't load? Open in Edge (IE mode fallback)", () => MessageBox.Show(this, IeSetup.OpenInEdge(url), "IE mode"));
            Add(_ie, "Stop using IE mode for this site", () => { AppState.Sites.SetIeMode(url, false); AppState.SaveSites(); Diag.Log("settings", "IE mode forgotten for " + SiteRules.KeyFor(url)); ReplaceCurrent(url, ie: false); });
        }
        _ie.DropDownItems.Add(new ToolStripSeparator());
        foreach (var kv in AppState.Sites.All.Where(k => k.Value.IeMode))
        {
            var host = kv.Key;
            Add(_ie, "Open " + host, () => OpenTab("http://" + host + "/", forceIe: true));
        }
    }

    void ReplaceCurrent(string url, bool ie) { if (_tabs.SelectedTab is TabPage tp && tp.Tag is IBrowserTab) ReplaceTab(tp, url, ie); else OpenTab(url, forceIe: ie); }

    /// <summary>Reloads a tab's page in the other engine, in the same strip position.</summary>
    void ReplaceTab(TabPage old, string url, bool ie)
    {
        int idx = _tabs.TabPages.IndexOf(old);
        Diag.Log("tabs", "switched tab to " + (ie ? "IE mode " : "normal mode ") + url);
        OpenTab(url, forceIe: ie, at: idx);
        _tabs.TabPages.Remove(old); (old.Tag as IBrowserTab)?.Close(); old.Dispose();
        FitTabs();
    }

    void SwitchEngine(TabPage tp, bool toIe)
    {
        if (tp.Tag is not IBrowserTab t) return;
        var url = t.Url;
        if (!url.StartsWith("http")) { MessageBox.Show(this, "This tab has no web address to reload.", "Lean Browser"); return; }
        if (toIe && SiteRules.NeverIe(url)) { MessageBox.Show(this, SiteRules.KeyFor(url) + " can't run in IE mode (it would get no ad blocking). IE mode is for the CCTV viewer.", "IE mode"); return; }
        ReplaceTab(tp, url, toIe);
    }

    // ----- tab strip: close buttons, right-click menu, hidden tabs -----

    void OnTabMouseUp(object? s, MouseEventArgs e)
    {
        int i = TabAt(e.Location);
        if (i < 0 || _tabs.TabPages[i] == _plusPage) return;
        var page = _tabs.TabPages[i];
        if (e.Button == MouseButtons.Middle) CloseTab(page);
        else if (e.Button == MouseButtons.Left && CloseRect(_tabs.GetTabRect(i)).Contains(e.Location)) CloseTab(page);
        else if (e.Button == MouseButtons.Right) ShowTabMenu(page, _tabs.PointToScreen(e.Location));
    }

    void ShowTabMenu(TabPage tp, Point screen)
    {
        if (tp.Tag is not IBrowserTab t) return;
        Diag.Log("menus", "tab right-click menu opened");
        var m = new ContextMenuStrip();
        void A(string text, Action a, bool enabled = true) { var i = new ToolStripMenuItem(text) { Enabled = enabled }; i.Click += (_, _) => BeginInvoke(a); m.Items.Add(i); }
        A("Reload", () => t.Reload());
        A("Duplicate", () => { Diag.Log("tabs", "duplicated tab " + DiagUrl(t.Url, t.IsPrivate)); OpenTab(t.Url, isPrivate: t.IsPrivate, forceIe: t.IsIeMode, at: _tabs.TabPages.IndexOf(tp) + 1); }, t.Url.StartsWith("http"));
        A("Hide tab (keeps running)", () => HideTab(tp));
        if (t.IsIeMode) A("Switch to normal mode", () => SwitchEngine(tp, false));
        else if (t.IsPrivate || _isPrivateWindow) A("Switch to IE mode (not in private tabs)", () => { }, false);
        else if (SiteRules.NeverIe(t.Url)) A("Switch to IE mode (not for this site)", () => { }, false);
        else A("Switch to IE mode", () => SwitchEngine(tp, true));
        m.Items.Add(new ToolStripSeparator());
        A("Close tab", () => CloseTab(tp));
        A("Close other tabs", () => { foreach (var p in _tabs.TabPages.Cast<TabPage>().Where(p => p != tp && p != _plusPage).ToList()) CloseTab(p); }, RealCount > 1);
        m.Closed += (_, _) => BeginInvoke(new Action(m.Dispose));
        MenuFit.ShowAt(m, this, screen);
    }

    /// <summary>Hidden tabs leave the strip but keep running: the browser control moves to an off-screen host panel,
    /// so Auto Refresh, Job Alert and a CCTV feed carry on.</summary>
    void HideTab(TabPage tp)
    {
        if (tp == _plusPage || tp.Tag is not IBrowserTab t || _hidden.Contains(tp)) return;
        if (RealCount <= 1) OpenTab(HomeUrl); // always keep one visible tab
        SelectNeighbour(tp);
        _tabs.TabPages.Remove(tp);
        _hiddenHost.Controls.Add(t.View);
        _hidden.Add(tp);
        if (t is CefTab hiddenCef) hiddenCef.SetHidden(true); // tell Chromium the page is hidden so it throttles timers/rendering
        Diag.Log("tabs", "hid tab (keeps running) " + DiagUrl(t.Url, t.IsPrivate) + "; hidden now " + _hidden.Count);
        UpdateHiddenButton(); FitTabs();
    }

    void ShowHidden(TabPage tp)
    {
        if (!_hidden.Remove(tp) || tp.Tag is not IBrowserTab t) return;
        tp.Controls.Add(t.View);
        if (t is CefTab shownCef) shownCef.SetHidden(false);
        _tabs.TabPages.Insert(_tabs.TabCount - 1, tp);
        _tabs.SelectedTab = tp;
        Diag.Log("tabs", "showed hidden tab " + DiagUrl(t.Url, t.IsPrivate) + "; hidden now " + _hidden.Count);
        SetLabel(tp); UpdateHiddenButton(); FitTabs();
    }

    void UpdateHiddenButton()
    {
        var text = "Hidden tabs (" + _hidden.Count + ")";
        if (_hiddenBtn.Text != text) _hiddenBtn.Text = text;
        _hiddenBtn.Enabled = _hidden.Count > 0;
    }

    void BuildHiddenMenu()
    {
        _hiddenBtn.DropDownItems.Clear();
        foreach (var tp in _hidden.ToList())
        {
            if (tp.Tag is not IBrowserTab t) continue;
            var page = tp;
            var item = new ToolStripMenuItem((t.IsIeMode ? "[IE] " : t.IsPrivate ? "[Private] " : "") + Short2(t.Title, 50) + "   —   " + Short2(t.Url, 60)) { ToolTipText = t.Url };
            item.Click += (_, _) => BeginInvoke(new Action(() => ShowHidden(page)));
            _hiddenBtn.DropDownItems.Add(item);
        }
        if (_hidden.Count > 0) { _hiddenBtn.DropDownItems.Add(new ToolStripSeparator()); Add(_hiddenBtn, "Show all", () => { foreach (var tp in _hidden.ToList()) ShowHidden(tp); }); }
    }

    // ----- IE plugin fullscreen: the window goes immersive (no toolbars, tab headers off-screen, covers the monitor) -----

    void EnterImmersive(IeTab it)
    {
        if (_immersive) return;
        _immersive = true;
        _preBorder = FormBorderStyle; _preState = WindowState; _preBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _nav.Visible = _tools.Visible = _statusBar.Visible = false;
        var scr = Screen.FromControl(this).Bounds;
        FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal; Bounds = scr;
        _tabs.Dock = DockStyle.None;
        LayoutImmersive();
        BeginInvoke(new Action(() => it.Fullscreen?.Fit("immersive")));
    }

    void LayoutImmersive()
    {
        if (!_immersive) return;
        var cs = ClientSize;
        _tabs.Bounds = new Rectangle(0, 0, cs.Width, cs.Height);
        var dr = _tabs.DisplayRectangle;
        _tabs.Bounds = new Rectangle(-dr.Left, -dr.Top, cs.Width + dr.Left + (cs.Width - dr.Right), cs.Height + dr.Top + (cs.Height - dr.Bottom));
    }

    void ExitImmersive()
    {
        if (!_immersive) return;
        _immersive = false;
        _tabs.Dock = DockStyle.Fill;
        _nav.Visible = _tools.Visible = _statusBar.Visible = true;
        FormBorderStyle = _preBorder; Bounds = _preBounds; WindowState = _preState;
    }

    void BuildVpnMenu()
    {
        _vpn.DropDownItems.Clear();
        foreach (var p in VpnService.Profiles)
        {
            var prof = p;
            var item = new ToolStripMenuItem(p.Name) { Checked = VpnService.Active == p };
            item.Click += async (_, _) => { _status.Text = "VPN: switching to " + prof.Name + "..."; var log = await VpnService.Switch(prof); _status.Text = "VPN: " + log.Replace("\n", " | "); _vpn.Text = "VPN: " + prof.Name; };
            _vpn.DropDownItems.Add(item);
        }
        if (VpnService.Profiles.Count > 0) _vpn.DropDownItems.Add(new ToolStripSeparator());
        Add(_vpn, "Disconnect", async () => { var log = await VpnService.Switch(null); _status.Text = "VPN: " + log.Replace("\n", " | "); _vpn.Text = "VPN"; });
        Add(_vpn, "Manage VPN profiles...", () => { using var f = new VpnForm(); f.ShowDialog(this); _vpn.Text = VpnService.Active != null ? "VPN: " + VpnService.Active.Name : "VPN"; });
    }

    static string Short(string s) => s.Length > 30 ? s.Substring(0, 29) + "\u2026" : s;
    static string Short2(string s, int n) => s.Length > n ? s.Substring(0, n) + "\u2026" : s;
}

static class Prompt
{
    public static string? Ask(IWin32Window owner, string title, string label, string value)
    {
        using var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, StartPosition = FormStartPosition.CenterParent, Padding = new Padding(10) };
        f.Load += (_, _) => Theme.Register(f);
        var box = new TextBox { Text = value, Width = 300 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
        var row = new FlowLayoutPanel { AutoSize = true }; row.Controls.AddRange(new Control[] { ok, cancel });
        flow.Controls.AddRange(new Control[] { new Label { Text = label, AutoSize = true }, box, row });
        f.Controls.Add(flow); f.AcceptButton = ok; f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }
}
