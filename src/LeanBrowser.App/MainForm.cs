using CefSharp;
using LeanBrowser.Core;

namespace LeanBrowser.App;

sealed class MainForm : Form
{
    public static event EventHandler<MainForm>? WindowCreated;
    static readonly Color PrivateBack = Color.FromArgb(58, 36, 84);

    readonly bool _isPrivateWindow;
    // 0.5.0 header, top to bottom: tab strip, one toolbar (navigation, address, page tools, menu), bookmarks bar, find bar.
    readonly TabStrip _strip = new();
    readonly Panel _content = new() { Dock = DockStyle.Fill };
    readonly Panel _pageArea = new() { Dock = DockStyle.Fill }; // find bar and save-login bar sit right above the page
    readonly FindBar _find = new();
    readonly List<BrowserPage> _hidden = new();
    readonly Panel _hiddenHost = new() { Location = new Point(-30000, -30000), Size = new Size(1280, 800), TabStop = false };
    bool _immersive; FormBorderStyle _preBorder; FormWindowState _preState; Rectangle _preBounds;
    readonly ToolStrip _nav = new() { GripStyle = ToolStripGripStyle.Hidden, Stretch = true, Padding = new Padding(4, 2, 4, 2) };
    readonly ToolStrip _bmBar = new() { GripStyle = ToolStripGripStyle.Hidden, Stretch = true, Padding = new Padding(4, 0, 4, 1) };
    readonly StatusStrip _statusBar = new();
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _blocked = new();
    readonly ToolStripTextBox _address = new() { AutoSize = false, Width = 600 };
    readonly ToolStripDropDownButton _engine = new() { ToolTipText = "Search engine for the address bar" };
    readonly ToolStripButton _star = new("\u2606") { ToolTipText = "Bookmark this page (Ctrl+D)" };
    readonly ToolStripButton _zoomBtn = new("100%") { Visible = false, ToolTipText = "Page zoom for this tab. Click to reset to the default (Ctrl+0)" };
    readonly ToolStripDropDownButton _bookmarksMenu = new("Bookmarks") { ToolTipText = "All bookmarks and folders (right-click a bookmark for more)" };
    readonly ToolStripSplitButton _shield = new("Shield: On") { ToolTipText = "Ad and tracker blocking for this site (click to toggle)" };
    readonly ToolStripButton _autoRefresh = new("Auto refresh") { ToolTipText = "Auto Refresh for this tab" };
#if !STANDARD
    readonly ToolStripButton _alerts = new("Job alerts") { Visible = false, ToolTipText = "Job Alert: emergency jobs found on the Totalmobile orders screen. Click to see them." };
    readonly ToolStripDropDownButton _filters = new("Filters") { Visible = false, ToolTipText = "Total Filters presets for the orders screen" };
#endif
    readonly ToolStripDropDownButton _ie = new("IE mode") { ToolTipText = "Open this site in IE mode for the Hikvision plugin" };
    readonly ToolStripDropDownButton _vpn = new("VPN") { ToolTipText = "Switch whole-PC VPN profile" };
    readonly ToolStripButton _mediaBtn = new("Audio") { ToolTipText = "Tab audio, playback speed (up to 5\u00d7) & A\u2013B video loop" };
    readonly ToolStripDropDownButton _downloadsBtn = new("\u2193") { ToolTipText = "Recent downloads (Ctrl+J)" };
    readonly DownloadsPanel _downloadsPanel = new();
    readonly Dictionary<BrowserPage, Action> _pageDetach = new();
    readonly ToolStripDropDownButton _menu = new("\u2630 Menu");
    readonly ToolStripButton _playInPlayer = new("Play in player") { Visible = false, ToolTipText = "Open this stream or video in mpv (downloaded on first use)" };
    readonly ToolStripDropDownButton _pw = new("Sign in") { ToolTipText = "Passwords: sign in with your Windows account to unlock saved logins" };
    readonly SaveLoginBar _saveBar = new();
    readonly PlayerBar _playerBar = new();
    DateTime _lastSleepSweep = DateTime.Now;
    readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 1000 };

    IEnumerable<BrowserPage> AllPages => _strip.Pages.Concat(_hidden);
    public IEnumerable<CefTab> CefTabs => AllPages.Select(p => p.Tag).OfType<CefTab>();
    int RealCount => _strip.Pages.Count;
    BrowserPage? SelectedPage => _strip.Selected;
    IBrowserTab? Current => _strip.Selected?.Tag as IBrowserTab;

    public MainForm(bool isPrivate)
    {
        _isPrivateWindow = isPrivate;
        Text = (isPrivate ? "Lean Browser - Private " : "Lean Browser ") + Diag.VersionLabel;
        Width = 1320; Height = 900; StartPosition = FormStartPosition.WindowsDefaultLocation; KeyPreview = true;
        _strip.PrivateWindow = isPrivate;

        _nav.Items.AddRange(new ToolStripItem[]
        {
            Btn("\u2190", "Back (Alt+Left)", () => Current?.GoBack()), Btn("\u2192", "Forward (Alt+Right)", () => Current?.GoForward()),
            Btn("\u21bb", "Reload (F5)", () => Current?.Reload()),
            _address, _zoomBtn, _engine, _star, _mediaBtn, _playInPlayer, new ToolStripSeparator(), _shield, _autoRefresh,
#if !STANDARD
            _alerts, _filters,
#endif
            _ie, _vpn, new ToolStripSeparator(), _downloadsBtn, _pw, _menu,
        });
        _statusBar.Items.AddRange(new ToolStripItem[] { _status, _blocked });
        _address.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        _address.AutoCompleteSource = AutoCompleteSource.CustomSource;
        _address.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(_address.Text); } };
        _address.Enter += (_, _) => BeginInvoke(new Action(() => _address.SelectAll()));
        _zoomBtn.Click += (_, _) => ZoomCurrent(0, "zoom button");
        _mediaBtn.Click += (_, _) => { if (Current is CefTab ct && _strip.Selected is BrowserPage bp) ShowVolume(ct, bp); else MessageBox.Show(this, "Audio, speed and A\u2013B loop work in normal (Chromium) tabs, not IE mode.", "Audio, speed & A\u2013B loop"); };
        var dlHost = new ToolStripControlHost(_downloadsPanel) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = _downloadsPanel.Size };
        _downloadsBtn.DropDown.Padding = Padding.Empty;
        _downloadsBtn.DropDownItems.Add(dlHost);
        _downloadsBtn.DropDownOpening += (_, _) => { Diag.Log("downloads", "downloads panel opened"); _downloadsPanel.RefreshList(); };
        DownloadManager.Changed += OnDownloadsChanged;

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
        _menu.DropDownOpening += (_, _) => { Diag.Log("menus", "main menu opened"); BuildMainMenu(); };
        _bookmarksMenu.DropDownOpening += (_, _) => Diag.Log("menus", "bookmarks menu opened");
        _pw.DropDownOpening += (_, _) => { Diag.Log("menus", "passwords menu opened"); BuildPasswordsMenu(); };
        PasswordManager.Changed += OnPasswordsChanged;
        FormClosed += (_, _) => PasswordManager.Changed -= OnPasswordsChanged;
        _saveBar.SaveRequested += SaveLogin;
        _saveBar.NeverRequested += h => { PasswordManager.SetNeverSave(h); Diag.Log("passwords", "never save logins for " + h); };
        UpdatePasswordButton();
        Activated += (_, _) => UpdatePasswordButton(); // catches up if an update was missed while the window was inactive
        try { Icon = AppIcon.Get(); } catch { }
        foreach (var k in AppState.Sites.All.Where(kv => kv.Value.IeMode && SiteRules.NeverIe(kv.Key)).Select(kv => kv.Key).ToList())
        { AppState.Sites.SetIeMode(k, false); AppState.SaveSites(); Diag.Log("settings", "removed a saved IE-mode rule for " + k + " (that site never runs in the IE tab)", DiagLevel.Warn); } // YouTube etc. never run in the IE tab
        _star.Click += (_, _) => ToggleBookmark();
        BuildEngineMenu(); BuildMainMenu(); BuildBookmarksMenu();
        MenuFit.Attach(_nav, this); MenuFit.Hook(_nav.OverflowButton, this, submenu: false); MenuFit.Hook(_bmBar.OverflowButton, this, submenu: false);
        AppState.BookmarksChanged += OnBookmarksChanged;
#if !STANDARD
        JobAlertService.Changed += OnAlertsChanged;
#endif
        AdBlock.Updated += OnAdblockUpdated;

        // tab strip
        _strip.Look = LookOf;
        _strip.SelectRequested += SelectPage;
        _strip.CloseRequested += CloseTab;
        _strip.DuplicateRequested += p => DuplicateTab(p, select: false, how: "middle-click on tab");
        _strip.NewTabRequested += () => OpenTab(NewTabUrl);
        _strip.MenuRequested += ShowTabMenu;
        _strip.HiddenMenuRequested += pt => ShowListMenu(pt, hiddenOnly: true);
        _strip.MoreMenuRequested += pt => ShowListMenu(pt, hiddenOnly: false);
        _strip.ReorderRequested += ReorderTab;
        _strip.TearOffRequested += TearOffTab;

        // find bar
        _find.Search += (text, fwd, mc, next) => { if (Current is CefTab ct) ct.Find(text, fwd, mc, next); else _find.ShowUnavailable("Not in IE mode"); };
        _find.CloseRequested += CloseFind;

        Load += (_, _) => { Theme.Register(this); ApplyThemeChrome(); };
        Theme.Changed += ApplyThemeChrome;
        FormClosed += (_, _) => Theme.Changed -= ApplyThemeChrome;
        Resize += (_, _) => { FitAddress(); _strip.Invalidate(); _hiddenHost.Size = _content.ClientSize; LayoutImmersive(); };
        _uiTimer.Tick += (_, _) => UpdateLive();
        _playInPlayer.Click += async (_, _) => await PlayInPlayerAsync();
        _playerBar.PlayRequested += async () => await PlayInPlayerAsync();
        _playerBar.DismissRequested += () =>
        {
            if (Current is CefTab pt) { pt.PlayerBarDismissedUrl = pt.Url; Diag.Log("player", "Play in player bar dismissed on " + (pt.IsPrivate ? "a private tab" : HostPatterns.HostOf(pt.Url))); }
            _playerBar.Visible = false;
        };
        _uiTimer.Start();

        _bmBar.Visible = AppState.BookmarksBar;
        // docking: the last control added sits at the very top
        _pageArea.Controls.Add(_content); _pageArea.Controls.Add(_playerBar); _pageArea.Controls.Add(_saveBar); _pageArea.Controls.Add(_find);
        Controls.Add(_hiddenHost); Controls.Add(_pageArea); Controls.Add(_bmBar); Controls.Add(_nav); Controls.Add(_strip); Controls.Add(_statusBar);
        // explicit docking order, top to bottom: tab strip, toolbar, bookmarks bar, then the page area (find bar, save bar, page)
        Controls.SetChildIndex(_pageArea, 0); Controls.SetChildIndex(_statusBar, 1); Controls.SetChildIndex(_bmBar, 2); Controls.SetChildIndex(_nav, 3); Controls.SetChildIndex(_strip, 4);
        _pageArea.Controls.SetChildIndex(_content, 0); _pageArea.Controls.SetChildIndex(_playerBar, 1); _pageArea.Controls.SetChildIndex(_saveBar, 2); _pageArea.Controls.SetChildIndex(_find, 3);
        AppState.Windows.Add(this);
        Diag.TabAudioSummary ??= AudioSummaryAll;
        FormClosing += OnClosing;
        FormClosed += (_, _) =>
        {
            AppState.Windows.Remove(this);
            AppState.BookmarksChanged -= OnBookmarksChanged;
#if !STANDARD
            JobAlertService.Changed -= OnAlertsChanged;
#endif
            AdBlock.Updated -= OnAdblockUpdated;
            DownloadManager.Changed -= OnDownloadsChanged;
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
            foreach (var ct in CefTabs) _ = ct.ResetAdScriptsAsync();
            UpdateChrome();
        }));
    }
#if !STANDARD
    /// <summary>Job Alert button: only on Totalmobile pages (see SiteGate), themed like the other buttons, red only while
    /// there are emergencies waiting. No flashing.</summary>
    void OnAlertsChanged(object? s, EventArgs e)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(new Action(() => OnAlertsChanged(s, e))); return; }
        int n = JobAlertService.Tracker.ActiveCount;
        _alerts.Text = n > 0 ? "Job alerts: " + n : "Job alerts";
        _alerts.ToolTipText = n > 0 ? "Job Alert: " + n + " emergency job(s) found on the orders screen (an Order Target Date with a time). Click to see them."
                                    : "Job Alert: watching the Totalmobile orders screen for emergency jobs. None right now. Click to open Job Alert.";
        if (n > 0) { _alerts.BackColor = Color.FromArgb(179, 59, 50); _alerts.ForeColor = Color.White; }
        else { _alerts.BackColor = Color.Empty; _alerts.ForeColor = _isPrivateWindow ? Color.White : Theme.Current.Text; }
        UpdateTmButtons();
    }

    void UpdateTmButtons()
    {
        bool tm = Current is IBrowserTab bt && !bt.IsIeMode && SiteGate.TotalmobileAllowed(bt.Url, bt.Url);
        bool showAlerts = tm; // only on Totalmobile pages (Neil); the tray icon still alerts everywhere
        if (_alerts.Visible != showAlerts || _filters.Visible != tm) { _alerts.Visible = showAlerts; _filters.Visible = tm; FitAddress(); }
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

    /// <summary>What a new tab opens: the local new tab page (tiles), or the search engine's home if that's switched off.</summary>
    public static string NewTabUrl => AppState.ShowNewTabPage ? NewTabPage.Url : HomeUrl;

    public static MainForm OpenNewWindow(string url, bool isPrivate)
    {
        var f = new MainForm(isPrivate);
        f.OpenTab(url);
        f.Show();
        return f;
    }

    /// <summary>Handles a second LeanBrowser.exe launch forwarded over the named pipe: opens a new window and brings it to front.</summary>
    public static void HandleHandoff(bool isPrivate, List<string> urls)
    {
        var host = AppState.Windows.FirstOrDefault(w => !w.IsDisposed && w.IsHandleCreated);
        if (host == null) return;
        try
        {
            host.BeginInvoke(new Action(() =>
            {
                var firstUrl = urls.Count > 0 ? urls[0] : NewTabUrl;
                var win = OpenNewWindow(firstUrl, isPrivate);
                for (int i = 1; i < urls.Count; i++) win.OpenTab(urls[i], isPrivate: isPrivate, select: false);
                if (win.WindowState == FormWindowState.Minimized) win.WindowState = FormWindowState.Normal;
                win.TopMost = true; win.Activate(); win.TopMost = false;
                Diag.Log("startup", "opened new window from single-instance handoff");
            }));
        }
        catch (Exception ex) { Diag.Log("startup", "handoff dispatch failed: " + ex.Message, DiagLevel.Warn); }
    }

    void OnDownloadsChanged()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                var (active, pct) = DownloadManager.ActiveSummary();
                string txt = active == 0 ? "\u2193" : (pct >= 0 ? "\u2193 " + pct + "%" : "\u2193 (" + active + ")");
                if (_downloadsBtn.Text != txt) { _downloadsBtn.Text = txt; FitAddress(); }
                _downloadsBtn.ToolTipText = active == 0 ? "Recent downloads (Ctrl+J)" : active + " active download(s) (Ctrl+J)";
                if (_downloadsBtn.DropDown.Visible) _downloadsPanel.RefreshList();
            }));
        }
        catch { }
    }

    internal void ReloadAllNewTabs()
    {
        foreach (var win in AppState.Windows.ToList())
            foreach (var p in win._strip.Pages)
                if (p.Tag is CefTab ct && NewTabPage.IsNewTab(ct.Url)) ct.Reload();
    }

    void ShowHistory()
    {
        Diag.Log("menus", "History dialog opened");
        using var f = new HistoryForm(u => OpenTab(u), () => { RefreshAutocomplete(); ReloadAllNewTabs(); });
        f.ShowDialog(this);
    }

    void ToggleHomePin(string url, string title)
    {
        if (!(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))) return;
        if (AppState.HomePins.ContainsUrl(url))
        {
            AppState.HomePins.RemoveByUrl(url);
            AppState.SaveHomePins();
            Diag.Log("settings", "unpinned from Home screen: " + url);
            _status.Text = "Removed from Home screen pins.";
        }
        else
        {
            AppState.HomePins.Add(title, url);
            AppState.SaveHomePins();
            Diag.Log("settings", "pinned to Home screen: " + url);
            _status.Text = "Pinned to Home screen.";
        }
        ReloadAllNewTabs();
    }

    static ToolStripButton Btn(string text, string tip, Action a) { var b = new ToolStripButton(text) { ToolTipText = tip }; b.Click += (_, _) => a(); return b; }

    // ----- tabs -----

    static string DiagUrl(string url, bool priv) => priv ? "(private tab)" : url;

    public void OpenTab(string url, bool? isPrivate = null, bool? forceIe = null, int at = -1, bool pinned = false, bool select = true)
    {
        bool priv = isPrivate ?? _isPrivateWindow;
        bool ie = !priv && (forceIe ?? AppState.Sites.IsIeMode(url)) && !SiteRules.NeverIe(url) && !NewTabPage.IsNewTab(url);
        IBrowserTab tab;
        if (ie)
        {
            var it = new IeTab();
            tab = it; tab.Navigate(url);
        }
        else if (Program.UiPreview) tab = new PreviewTab(url, priv);
        else
        {
            tab = new CefTab(this, url, priv);
        }
        var page = new BrowserPage { Tag = tab, Pinned = pinned && !priv };
        page.Controls.Add(tab.View);
        BindPageEvents(page);
        Diag.Log("tabs", "opened " + (priv ? "private " : "") + (ie ? "IE-mode " : "") + (page.Pinned ? "pinned " : "") + "tab " + DiagUrl(url, priv));
        InsertPage(page, at);
        _content.Controls.Add(page);
        if (select) SelectPage(page);
        else
        {
            // background tab: lay it out at full size and create its browser now so the page loads while hidden
            page.Bounds = _content.ClientRectangle;
            try { _ = tab.View.Handle; if (tab is CefTab bc) bc.SetBackground(true); } catch (Exception ex) { Diag.Log("tabs", "background tab couldn't start yet: " + ex.Message, DiagLevel.Warn); }
            _strip.Invalidate();
        }
        SetLabel(page);
    }

    // Tabs opened from links in a row go after each other, right of the tab they came from (like Chrome).
    BrowserPage? _linkOpener; int _linkRun;

    /// <summary>A link opened as a new tab (middle-click / Ctrl+click = background, Ctrl+Shift+click / target=_blank = foreground):
    /// placed next to the tab it came from.</summary>
    public void OpenLinkTab(IBrowserTab from, string url, bool foreground, string how)
    {
        var opener = _strip.Pages.FirstOrDefault(p => p.Tag == from);
        if (opener == null) { OpenTab(url, isPrivate: from.IsPrivate, select: foreground); return; }
        if (_linkOpener != opener) { _linkOpener = opener; _linkRun = 0; }
        int at = LinkOpenRules.InsertIndex(_strip.Pages.IndexOf(opener), _linkRun, _strip.Pages.Count(p => p.Pinned), _strip.Pages.Count);
        _linkRun++;
        Diag.Log("tabs", "link opened in a new " + (foreground ? "foreground" : "background") + " tab (" + how + ") at position " + (at + 1) + " next to its tab: " + DiagUrl(url, from.IsPrivate));
        OpenTab(url, isPrivate: from.IsPrivate, forceIe: false, at: at, select: foreground);
    }

    void BindPageEvents(BrowserPage page)
    {
        if (page.Tag is not IBrowserTab tab) return;
        if (_pageDetach.TryGetValue(page, out var old)) { old(); _pageDetach.Remove(page); }
        EventHandler onState = (_, _) => { if (IsDisposed) return; SetLabel(page); if (tab == Current) UpdateChrome(); };
        tab.StateChanged += onState;
        if (tab is CefTab c)
        {
            c.RebindOwner(this);
            EventHandler onAr = (_, _) => { if (!IsDisposed && c == Current) UpdateLive(); };
            Action<int, int> onFind = (n, a) => { if (!IsDisposed && c == Current) _find.ShowResult(n, a); };
            EventHandler onAud = (_, _) => { if (!IsDisposed) { _strip.Invalidate(); if (c == Current) UpdateMediaButton(); } };
            c.AutoRefresh.Changed += onAr; c.FindResult += onFind; c.AudioChanged += onAud;
            _pageDetach[page] = () => { tab.StateChanged -= onState; c.AutoRefresh.Changed -= onAr; c.FindResult -= onFind; c.AudioChanged -= onAud; };
        }
        else if (tab is IeTab it)
        {
            Action<string> onWants = u => { if (!IsDisposed) BeginInvoke(new Action(() => OpenTab(u, isPrivate: false, forceIe: false))); };
            Action<bool> onFs = on => { if (!IsDisposed) BeginInvoke(new Action(() => { if (on && Current == it) EnterImmersive(it); else if (!on) ExitImmersive(); })); };
            Action<Keys> onKey = k => { if (!IsDisposed) BeginInvoke(new Action(() => OnIeKey(it, k))); };
            it.WantsChromium += onWants; it.FullscreenChanged += onFs; it.KeyForwarded += onKey;
            _pageDetach[page] = () => { tab.StateChanged -= onState; it.WantsChromium -= onWants; it.FullscreenChanged -= onFs; it.KeyForwarded -= onKey; };
        }
        else
        {
            _pageDetach[page] = () => { tab.StateChanged -= onState; };
        }
    }

    void ReorderTab(BrowserPage page, int toIndex)
    {
        int from = _strip.Pages.IndexOf(page);
        if (from < 0) return;
        int pinnedCount = _strip.Pages.Count(p => p.Pinned);
        int clamped = TabDragRules.ClampDropIndex(from, toIndex, page.Pinned, pinnedCount, _strip.Pages.Count);
        if (clamped == from) return;
        _strip.Pages.RemoveAt(from);
        _strip.Pages.Insert(clamped, page);
        if (page.Pinned) SavePinned();
        _strip.Invalidate();
        var host = page.Tag is IBrowserTab t ? DiagUrl(t.Url, t.IsPrivate) : "(tab)";
        Diag.Log("tabs", "reordered tab " + host + " from position " + (from + 1) + " to " + (clamped + 1));
    }

    void DetachPageForTransfer(BrowserPage page)
    {
        if (_pageDetach.TryGetValue(page, out var detach)) { detach(); _pageDetach.Remove(page); }
        SelectNeighbour(page);
        _strip.Pages.Remove(page);
        _content.Controls.Remove(page);
        if (page.Pinned) SavePinned();
        _strip.Invalidate();
    }

    internal void AttachTransferredPage(BrowserPage page, int at)
    {
        BindPageEvents(page);
        if (page.Tag is IBrowserTab t && t.IsPrivate) page.Pinned = false;
        InsertPage(page, at);
        _content.Controls.Add(page);
        SelectPage(page);
        SetLabel(page);
        if (page.Pinned) SavePinned();
    }

    void TearOffTab(BrowserPage page, Point screenPoint)
    {
        if (page.Tag is not IBrowserTab tab) return;
        // 1. Check if dropped over another Lean Browser window's tab strip -> re-attach!
        var target = AppState.Windows.FirstOrDefault(w =>
            w != this && !w.IsDisposed && w.Visible && w._isPrivateWindow == _isPrivateWindow &&
            w._strip.RectangleToScreen(w._strip.ClientRectangle).Contains(screenPoint));
        if (target != null)
        {
            int dropIdx = target._strip.DropIndexAt(target._strip.PointToClient(screenPoint), page.Pinned);
            bool closeSource = RealCount <= 1 && _hidden.Count == 0;
            DetachPageForTransfer(page);
            target.AttachTransferredPage(page, dropIdx);
            if (target.WindowState == FormWindowState.Minimized) target.WindowState = FormWindowState.Normal;
            target.Activate();
            Diag.Log("tabs", "re-attached tab " + DiagUrl(tab.Url, tab.IsPrivate) + " into another window at position " + (dropIdx + 1));
            if (closeSource) Close();
            return;
        }
        // 2. Tear off into a new window (skip if this is the only tab in the window)
        if (RealCount <= 1 && _hidden.Count == 0) return;
        DetachPageForTransfer(page);
        var win = new MainForm(isPrivate: tab.IsPrivate || _isPrivateWindow);
        win.StartPosition = FormStartPosition.Manual;
        win.Location = new Point(Math.Max(0, screenPoint.X - 140), Math.Max(0, screenPoint.Y - 24));
        win.AttachTransferredPage(page, -1);
        win.Show();
        win.Activate();
        Diag.Log("tabs", "tore off tab " + DiagUrl(tab.Url, tab.IsPrivate) + " into a new window");
    }

    /// <summary>Pinned tabs always come first; a normal tab never goes in front of them.</summary>
    void InsertPage(BrowserPage page, int at)
    {
        int pinnedCount = _strip.Pages.Count(p => p.Pinned);
        int idx = at >= 0 && at <= _strip.Pages.Count ? at : _strip.Pages.Count;
        idx = page.Pinned ? Math.Min(idx, pinnedCount) : Math.Max(idx, pinnedCount);
        _strip.Pages.Insert(idx, page);
    }

    void SelectPage(BrowserPage page)
    {
        if (!_strip.Pages.Contains(page)) return;
        if (_immersive && _strip.Selected != page) ExitImmersive();
        var old = _strip.Selected;
        if (page != _linkOpener) { _linkOpener = null; _linkRun = 0; } // switching tabs ends a run of link tabs
        if (page.Tag is DiscardedTab dt) WakeTab(page, dt);
        _strip.Selected = page;
        page.Visible = true; page.BringToFront();
        if (old != null && old != page && _strip.Pages.Contains(old))
        {
            old.Visible = false;
            if (old.Tag is CefTab oldC) { oldC.LastActive = DateTime.Now; oldC.SetBackground(true); }
        }
        if (page.Tag is CefTab ct) { ct.LastActive = DateTime.Now; ct.SetBackground(false); ct.ApplyZoom(); } // zoom is per tab; Chromium keeps it per site, so re-apply on select
        if (_find.Visible) { if (old?.Tag is CefTab oc) oc.StopFind(); if (page.Tag is CefTab nc && _find.Text2.Length > 0) nc.Find(_find.Text2, true, false, false); }
        _strip.Invalidate();
        UpdateChrome();
    }

    TabLook LookOf(BrowserPage p)
    {
        if (p.Tag is not IBrowserTab t) return new TabLook("", false, false, false);
        var title = NewTabPage.IsNewTab(t.Url) ? "New tab" : t.Title;
        int audio = t is CefTab ca ? ca.Audio.Icon(ca.AudioPlaying) : 0;
        return new TabLook(title.Length > 0 ? title : (t.IsPrivate ? "Private" : "New tab"), t.IsPrivate, t.IsIeMode, t is CefTab c && c.IsLoading, audio, t is DiscardedTab);
    }

    void SetLabel(BrowserPage page)
    {
        if (page.Tag is not IBrowserTab t) return;
        var look = LookOf(page);
        page.Tip = (page.Pinned ? "Pinned: " : "") + look.Title + "\n" + (NewTabPage.IsNewTab(t.Url) ? "New tab page" : t.Url)
            + (t is CefTab ct && !ct.Audio.IsDefault ? "\n" + ct.Audio.Describe() : t is CefTab cp && cp.AudioPlaying ? "\nPlaying sound" : "");
        _strip.Invalidate();
    }

    public bool IsForegroundTab(CefTab t) => ActiveForm == this && WindowState != FormWindowState.Minimized && Current == t;

    void CloseCurrentTab() { if (SelectedPage != null) CloseTab(SelectedPage); }

    void CloseTab(BrowserPage tp)
    {
        if (_pageDetach.TryGetValue(tp, out var det)) { det(); _pageDetach.Remove(tp); }
        var t = tp.Tag as IBrowserTab;
        if (t != null)
        {
            Diag.Log("tabs", "closed " + (t.IsIeMode ? "IE-mode " : "") + (_hidden.Contains(tp) ? "hidden " : "") + (tp.Pinned ? "pinned " : "") + "tab " + DiagUrl(t.Url, t.IsPrivate));
            if (!t.IsPrivate && !_isPrivateWindow) { AppState.Closed.Push(t.Url, t.Title, t.IsIeMode, false); AppState.SaveClosed(); } // private tabs are never recorded
        }
        if (_hidden.Remove(tp)) { t?.Close(); tp.Dispose(); UpdateHiddenButton(); return; }
        SelectNeighbour(tp);
        _strip.Pages.Remove(tp);
        _content.Controls.Remove(tp);
        t?.Close();
        tp.Dispose();
        if (tp.Pinned) SavePinned();
        if (RealCount == 0) { if (_hidden.Count > 0) ShowHidden(_hidden[0]); else { Close(); return; } }
        _strip.Invalidate();
    }

    /// <summary>Ctrl+Shift+T or Menu > Recently closed: reopens the newest closed tab (or the one picked).</summary>
    void ReopenClosed(ClosedTabs.Entry? pick = null)
    {
        var e = pick != null ? (AppState.Closed.Take(pick) ? pick : null) : AppState.Closed.Pop();
        if (e == null) { _status.Text = "No recently closed tabs."; return; }
        AppState.SaveClosed();
        Diag.Log("tabs", "reopened closed tab " + e.Url);
        OpenTab(e.Url, forceIe: e.Ie);
    }

    /// <summary>Before removing the selected tab, select the one to its left (or right).</summary>
    void SelectNeighbour(BrowserPage tp)
    {
        if (_strip.Selected != tp) return;
        int i = _strip.Pages.IndexOf(tp);
        BrowserPage? next = i > 0 ? _strip.Pages[i - 1] : (i + 1 < _strip.Pages.Count ? _strip.Pages[i + 1] : null);
        if (next != null) SelectPage(next); else _strip.Selected = null;
    }

    static string SessionLine(IBrowserTab t, bool hidden) => (t.IsIeMode ? "ie\t" : "web\t") + t.Url + (hidden ? "\thidden" : "");

    /// <summary>Pinned tabs are kept in pinned.txt (normal tabs only, never private) and always come back at startup.</summary>
    void SavePinned()
    {
        if (_isPrivateWindow) return;
        var lines = _strip.Pages.Where(p => p.Pinned).Select(p => p.Tag as IBrowserTab).Where(t => t != null && !t.IsPrivate && t.Url.StartsWith("http")).Select(t => SessionLine(t!, false));
        AppPaths.WriteText(AppPaths.Pinned, string.Join("\n", lines));
    }

    void OnClosing(object? s, FormClosingEventArgs e)
    {
        // Session restore covers normal tabs of the last normal window only; private tabs are never saved.
        if (!_isPrivateWindow && AppState.Windows.Count(w => !w._isPrivateWindow) == 1)
        {
            SavePinned();
            var lines = _strip.Pages.Where(p => !p.Pinned).Select(p => (p, hid: false)).Concat(_hidden.Select(p => (p, hid: true)))
                .Select(x => (t: x.p.Tag as IBrowserTab, x.hid)).Where(x => x.t != null && !x.t.IsPrivate && x.t.Url.StartsWith("http"))
                .Select(x => SessionLine(x.t!, x.hid));
            AppPaths.WriteText(AppPaths.Session, string.Join("\n", lines));
        }
        foreach (var tp in AllPages.ToList()) { (tp.Tag as IBrowserTab)?.Close(); }
    }

    public void RestoreSessionOrHome()
    {
        var toHide = new List<BrowserPage>();
        int pinned = 0, restored = 0;
        if (!_isPrivateWindow)
        {
            foreach (var line in AppPaths.ReadText(AppPaths.Pinned).Split('\n'))
            {
                var p = line.TrimEnd('\r').Split('\t');
                if (p.Length < 2 || !p[1].StartsWith("http")) continue;
                OpenTab(p[1], forceIe: p[0] == "ie", pinned: true); pinned++;
            }
            if (AppState.RestoreSession)
                foreach (var line in AppPaths.ReadText(AppPaths.Session).Split('\n'))
                {
                    var p = line.TrimEnd('\r').Split('\t');
                    if (p.Length < 2 || !p[1].StartsWith("http")) continue;
                    OpenTab(p[1], forceIe: p[0] == "ie"); restored++;
                    if (p.Length > 2 && p[2] == "hidden" && SelectedPage != null) toHide.Add(SelectedPage);
                }
        }
        Diag.Log("tabs", "startup: " + pinned + " pinned tab(s), " + (AppState.RestoreSession ? restored + " tab(s) restored from the last session" : "session restore off"));
        foreach (var tp in toHide) HideTab(tp);
        if (_strip.Pages.All(p => p.Pinned)) OpenTab(NewTabUrl);
    }

    void TogglePin(BrowserPage tp)
    {
        if (tp.Tag is not IBrowserTab t) return;
        if (t.IsPrivate || _isPrivateWindow) { MessageBox.Show(this, "Private tabs can't be pinned (they are never saved).", "Pin tab"); return; }
        _strip.Pages.Remove(tp);
        tp.Pinned = !tp.Pinned;
        InsertPage(tp, tp.Pinned ? _strip.Pages.Count(p => p.Pinned) : _strip.Pages.Count);
        Diag.Log("tabs", (tp.Pinned ? "pinned " : "unpinned ") + "tab " + t.Url);
        SavePinned(); SetLabel(tp); _strip.Invalidate();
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

    // ----- keyboard shortcuts (from the window and, via TabKeyHandler, from inside pages) -----

    static readonly HashSet<Keys> Shortcuts = new()
    {
        Keys.Control | Keys.T, Keys.Control | Keys.Shift | Keys.T, Keys.Control | Keys.Shift | Keys.N, Keys.Control | Keys.N, Keys.Control | Keys.W,
        Keys.Control | Keys.L, Keys.F6, Keys.F5, Keys.Alt | Keys.Left, Keys.Alt | Keys.Right, Keys.Control | Keys.D, Keys.Control | Keys.F, Keys.F3, Keys.Shift | Keys.F3,
        Keys.Control | Keys.P, Keys.Control | Keys.H, Keys.Control | Keys.J, Keys.Control | Keys.Tab, Keys.Control | Keys.Shift | Keys.Tab,
        Keys.Control | Keys.Oemplus, Keys.Control | Keys.Shift | Keys.Oemplus, Keys.Control | Keys.Add, Keys.Control | Keys.OemMinus, Keys.Control | Keys.Subtract,
        Keys.Control | Keys.D0, Keys.Control | Keys.NumPad0,
        // 0.6.3 A-B loop hotkeys: Alt+[ set A, Alt+] set B, Alt+\ toggle/clear (UK and US layouts)
        Keys.Alt | Keys.OemOpenBrackets, Keys.Alt | Keys.OemCloseBrackets, Keys.Alt | Keys.OemPipe, Keys.Alt | Keys.OemBackslash,
    };
    public static bool IsShortcut(Keys k) => Shortcuts.Contains(k);

    public void RunShortcut(Keys k, CefTab? from = null)
    {
        if (from != null && from != Current) return;
        switch (k)
        {
            case Keys.Control | Keys.T: OpenTab(NewTabUrl); break;
            case Keys.Control | Keys.Shift | Keys.T: ReopenClosed(); break;
            case Keys.Control | Keys.Shift | Keys.N: OpenNewWindow(NewTabUrl, true); break;
            case Keys.Control | Keys.N: OpenNewWindow(NewTabUrl, false); break;
            case Keys.Control | Keys.W: CloseCurrentTab(); break;
            case Keys.Control | Keys.L: case Keys.F6: _address.Focus(); _address.SelectAll(); break;
            case Keys.F5: Current?.Reload(); break;
            case Keys.Alt | Keys.Left: Current?.GoBack(); break;
            case Keys.Alt | Keys.Right: Current?.GoForward(); break;
            case Keys.Control | Keys.D: ToggleBookmark(); break;
            case Keys.Control | Keys.F: OpenFind(); break;
            case Keys.Control | Keys.H: ShowHistory(); break;
            case Keys.Control | Keys.J: _downloadsBtn.ShowDropDown(); break;
            case Keys.F3: if (Current is CefTab f3 && _find.Visible && _find.Text2.Length > 0) f3.Find(_find.Text2, true, false, true); else OpenFind(); break;
            case Keys.Shift | Keys.F3: if (Current is CefTab sf3 && _find.Visible && _find.Text2.Length > 0) sf3.Find(_find.Text2, false, false, true); break;
            case Keys.Control | Keys.P: PrintCurrent(); break;
            case Keys.Control | Keys.Tab: CycleTab(1); break;
            case Keys.Control | Keys.Shift | Keys.Tab: CycleTab(-1); break;
            case Keys.Control | Keys.Oemplus: case Keys.Control | Keys.Shift | Keys.Oemplus: case Keys.Control | Keys.Add: ZoomCurrent(1, "Ctrl +"); break;
            case Keys.Control | Keys.OemMinus: case Keys.Control | Keys.Subtract: ZoomCurrent(-1, "Ctrl -"); break;
            case Keys.Control | Keys.D0: case Keys.Control | Keys.NumPad0: ZoomCurrent(0, "Ctrl 0"); break;
            case Keys.Alt | Keys.OemOpenBrackets: LoopHotkey("a", "hotkey Alt+["); break;
            case Keys.Alt | Keys.OemCloseBrackets: LoopHotkey("b", "hotkey Alt+]"); break;
            case Keys.Alt | Keys.OemPipe: case Keys.Alt | Keys.OemBackslash: LoopHotkey("x", "hotkey Alt+\\"); break;
        }
    }

    void CycleTab(int dir)
    {
        int n = _strip.Pages.Count; if (n < 2 || SelectedPage == null) return;
        int i = _strip.Pages.IndexOf(SelectedPage);
        SelectPage(_strip.Pages[(i + dir + n) % n]);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _immersive) { (Current as IeTab)?.RequestFullscreenExit(); ExitImmersive(); return true; }
        if (keyData == Keys.Escape && _find.Visible && _find.ContainsFocus) { CloseFind(); return true; }
        if (IsShortcut(keyData)) { RunShortcut(keyData); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ----- zoom (per tab), find, print -----

    void ZoomCurrent(int dir, string how)
    {
        if (Current is not CefTab t) { _status.Text = "Zoom isn't available in IE mode."; return; }
        var pct = t.ChangeZoom(dir, how);
        _status.Text = "Zoom for this tab: " + pct + "%" + (pct == AppState.DefaultZoom ? " (default)" : "");
        UpdateZoomButton();
    }

    void UpdateZoomButton()
    {
        var pct = Current is CefTab t ? t.ZoomPercent : AppState.DefaultZoom;
        bool show = Current is CefTab && pct != 100;
        var text = pct + "%";
        if (_zoomBtn.Text != text) _zoomBtn.Text = text;
        if (_zoomBtn.Visible != show) { _zoomBtn.Visible = show; FitAddress(); }
    }

    void OpenFind()
    {
        if (Current is not CefTab && !Program.UiPreview) { MessageBox.Show(this, "Find in page isn't available in IE mode.", "Find"); return; }
        Diag.Log("find", "find bar opened");
        _find.ApplyTheme(); _playerBar.ApplyTheme();
        _find.Open();
    }

    void CloseFind()
    {
        foreach (var ct in CefTabs) ct.StopFind();
        _find.Visible = false;
        Diag.Log("find", "find bar closed");
        Current?.View.Focus();
    }

    void PrintCurrent()
    {
        if (Current is not CefTab t) { MessageBox.Show(this, "Printing isn't available in IE mode from Lean Browser. Use the CCTV viewer's own print/snapshot buttons.", "Print"); return; }
        t.Print();
    }

    async Task SavePdfCurrent()
    {
        if (Current is not CefTab t) { MessageBox.Show(this, "Save as PDF isn't available in IE mode.", "Save as PDF"); return; }
        var name = string.Join("_", (t.Title.Length > 0 ? t.Title : "page").Split(Path.GetInvalidFileNameChars())).Trim();
        if (name.Length > 80) name = name.Substring(0, 80);
        using var dlg = new SaveFileDialog { Filter = "PDF document (*.pdf)|*.pdf", FileName = name + ".pdf", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _status.Text = "Saving PDF...";
        try
        {
            var ok = await t.SavePdfAsync(dlg.FileName);
            _status.Text = ok ? "Saved " + Path.GetFileName(dlg.FileName) : "Couldn't save the PDF.";
            Diag.Log("print", ok ? "saved page as PDF (" + new FileInfo(dlg.FileName).Length / 1024 + " KB)" : "save as PDF failed", ok ? DiagLevel.Ok : DiagLevel.Error);
        }
        catch (Exception ex) { _status.Text = "Couldn't save the PDF: " + ex.Message; Diag.Log("print", "save as PDF failed: " + ex.Message, DiagLevel.Error); }
    }

    // ----- chrome updates -----

    void UpdateChrome()
    {
        var c = Current;
        if (c == null) return;
        if (!_address.Focused) _address.Text = NewTabPage.IsNewTab(c.Url) ? "" : c.Url;
        _star.Text = AppState.Bookmarks.Contains(c.Url) ? "\u2605" : "\u2606";
        bool cef = c is CefTab;
        _shield.Enabled = cef; _autoRefresh.Enabled = cef;
#if !STANDARD
        _filters.Enabled = cef;
        UpdateTmButtons();
#endif
        _shield.Text = !cef ? "Shield: n/a" : AppState.Sites.IsBlockingEnabled(c.Url) ? "Shield: On" : "Shield: Off";
        _ie.Enabled = !_isPrivateWindow && !c.IsPrivate;
        _ie.ToolTipText = _ie.Enabled ? "Open this site in IE mode for the Hikvision plugin" : "IE mode isn't available for private tabs (MSHTML shares the normal Windows cookie store).";
        Text = (NewTabPage.IsNewTab(c.Url) ? "New tab" : c.Title) + (_isPrivateWindow ? " - Lean Browser (Private) " : " - Lean Browser ") + Diag.VersionLabel;
        UpdateZoomButton();
        UpdateMediaButton();
        UpdateLive();
    }

    /// <summary>One consistent header in every theme: strip, toolbar and bookmarks bar share the theme's panel colours
    /// (private windows stay purple). Nothing is left white.</summary>
    void ApplyThemeChrome()
    {
        if (IsDisposed) return;
        var p = Theme.Current;
        BackColor = p.Window;
        _content.BackColor = p.Window;
        var strips = new ToolStrip[] { _nav, _bmBar, _statusBar };
        foreach (var ts in strips)
        {
            ts.BackColor = _isPrivateWindow ? PrivateBack : p.Panel;
            foreach (ToolStripItem i in ts.Items) if (i is not ToolStripTextBox) i.ForeColor = _isPrivateWindow ? Color.White : p.Text;
            foreach (ToolStripItem i in ts.Items) if (i is ToolStripDropDownItem dd) Theme.ApplyDropDown(dd.DropDown);
            Theme.ApplyDropDown(ts.OverflowButton.DropDown);
        }
        _status.ForeColor = _blocked.ForeColor = _isPrivateWindow ? Color.White : p.Text;
        _address.BackColor = p.Input; _address.ForeColor = p.InputText;
        _find.ApplyTheme(); _playerBar.ApplyTheme();
#if !STANDARD
        OnAlertsChanged(null, EventArgs.Empty);
#endif
        _strip.Invalidate(); Invalidate(true);
    }

    string _lastPlayerOffer = "";

    async Task PlayInPlayerAsync()
    {
        if (Current is not CefTab t || !t.LiveOffer) return;
        var url = t.PlayerUrl; var title = t.LiveTitle.Length > 0 && t.YtLiveOffer ? t.LiveTitle : t.Title;
        var site = StreamSites.StreamSiteOf(url); var host = HostPatterns.HostOf(url);
        Diag.Log("player", "Play in player clicked: " + (site.Length > 0 ? site : host) + " (" + t.PlayerReason + ")" + (t.IsPrivate ? " from a private tab" : ""));
        try
        {
            if (!ExternalPlayer.Installed)
            {
                var size = "about 60 MB";
                if (MessageBox.Show(this, "Playing in mpv needs the portable mpv player and yt-dlp (" + size + ", one-time download).\n\nThey are downloaded from their official GitHub releases into the Lean Browser data folder and checked against the published SHA-256 before use.\n\nDownload now?", "Play in player", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                _status.Text = "Downloading the player...";
                await ExternalPlayer.EnsureInstalled(msg => { try { BeginInvoke(new Action(() => _status.Text = msg)); } catch { } });
            }
            ExternalPlayer.Play(url, title, site.Length > 0 ? site : host);
            _status.Text = "Opened in mpv (its own window). If it doesn't start playing, Diagnostics > player shows why.";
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
        if (_playInPlayer.Visible != liveNow)
        {
            _playInPlayer.Visible = liveNow; FitAddress();
            if (liveNow && Current is CefTab pt)
            {
                var key = pt.Url + "|" + pt.PlayerReason;
                if (key != _lastPlayerOffer) { _lastPlayerOffer = key; Diag.Log("player", "Play in player offered: " + pt.PlayerReason + " on " + (pt.IsPrivate ? "a private tab" : HostPatterns.HostOf(pt.Url))); }
            }
        }
        if (liveNow && Current is CefTab tt)
        {
            var tip = "Open this in mpv, its own player window (" + tt.PlayerReason + "). mpv and yt-dlp are downloaded on first use.";
            if (_playInPlayer.ToolTipText != tip) _playInPlayer.ToolTipText = tip;
        }
        bool barNow = !_immersive && Current is CefTab bt && bt.ShowPlayerBar;
        if (barNow && Current is CefTab bt2) _playerBar.ShowFor(bt2.PlayerReason);
        else if (_playerBar.Visible) _playerBar.Visible = false;
        static void Set(ToolStripItem item, string text) { if (item.Text != text) item.Text = text; }
        if (Current is CefTab t)
        {
            var a = t.AutoRefresh;
            Set(_autoRefresh, a.Running ? $"\u21bb {(int)a.Remaining.TotalMinutes}:{a.Remaining.Seconds:00}" + (a.Problem ? " !" : "") : "Auto refresh");
            Set(_blocked, AppState.Sites.IsBlockingEnabled(t.Url) ? $"Blocked on this page: {t.BlockedCount}" : "Shield off for this site");
            Set(_status, a.Running ? "Auto refresh: " + a.Status : (t.IsPrivate ? "Private tab: no history, cookies or storage are kept after the last private tab closes." : AdBlock.Status));
        }
        else if (Current is IeTab it2)
        {
            Set(_autoRefresh, "Auto refresh"); Set(_blocked, "");
            Set(_status, it2.HelperRunning ? "IE mode (MSHTML, 32-bit helper) for the CCTV viewer. No ad blocking or other features run here." : "IE mode helper isn't running. Press Reload on the page to start it.");
        }
        if ((DateTime.Now - _lastSleepSweep).TotalSeconds >= 30) { _lastSleepSweep = DateTime.Now; SweepIdleTabs(); }
    }

    void UpdateMediaButton()
    {
        if (Current is CefTab ct)
        {
            var a = ct.Audio;
            string label = a.Muted ? "Muted"
                         : a.HasValidLoop ? "A\u2013B" + (Math.Abs(a.Rate - 1.0) >= 0.001 ? " " + TabAudio.FormatRate(a.Rate) : "")
                         : Math.Abs(a.Rate - 1.0) >= 0.001 ? TabAudio.FormatRate(a.Rate)
                         : a.Volume < 100 ? a.Volume + "%"
                         : "Audio";
            if (_mediaBtn.Text != label) { _mediaBtn.Text = label; FitAddress(); }
            _mediaBtn.Enabled = true;
            _mediaBtn.ToolTipText = "Tab audio, playback speed & A\u2013B loop (" + a.Describe() + ")";
        }
        else
        {
            if (_mediaBtn.Text != "Audio") { _mediaBtn.Text = "Audio"; FitAddress(); }
            _mediaBtn.Enabled = false;
            _mediaBtn.ToolTipText = "Audio, speed & A\u2013B loop (not available in IE mode)";
        }
    }

    void FitAddress()
    {
        int used = 0;
        foreach (ToolStripItem i in _nav.Items) if (i != _address && i.Available) used += i.Width + i.Margin.Horizontal;
        _address.Width = Math.Max(200, _nav.ClientSize.Width - used - _nav.Padding.Horizontal - 24);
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

    void OnPasswordsChanged()
    {
        if (IsDisposed || Disposing) return;
        void Apply() { UpdatePasswordButton(); foreach (var t in CefTabs) t.RefreshPasswordState(); if (!PasswordManager.Session.Unlocked) _saveBar.HideBar(); }
        if (!IsHandleCreated) { UpdatePasswordButton(); return; } // not shown yet: just set the label
        if (InvokeRequired) BeginInvoke(new Action(Apply)); else Apply();
    }

    /// <summary>Unlocked: the button shows the Windows user name. Locked: "Sign in".</summary>
    void UpdatePasswordButton()
    {
        bool on = PasswordManager.Session.Unlocked;
        var name = on ? PasswordManager.UserName : "";
        var text = on ? Short2(name, 24) : "Sign in";
        var tip = on ? "Passwords unlocked as " + name + ". Click to see saved logins or sign out." : "Passwords: sign in with your Windows account to unlock saved logins";
        if (_pw.Text != text) { Diag.Log("passwords", "Sign in button now shows " + (on ? "the Windows user name (unlocked)" : "\"Sign in\" (locked)")); _pw.Text = text; FitAddress(); }
        if (_pw.ToolTipText != tip) _pw.ToolTipText = tip;
    }

    void SignInFromMenu(string reason)
    {
        bool ok = PasswordManager.SignIn(this, reason);
        UpdatePasswordButton(); // this window at once, whatever the event did
        if (!ok) _status.Text = "Saved logins are still locked: Windows didn't verify the sign-in (details in Menu > Diagnostics, area passwords).";
    }

    void BuildPasswordsMenu()
    {
        UpdatePasswordButton();
        _pw.DropDownItems.Clear();
        if (!PasswordManager.Session.Unlocked)
        {
            Add(_pw, "Sign in with your Windows account...", () => SignInFromMenu("Sign in to unlock your saved logins"));
            _pw.DropDownItems.Add(new ToolStripMenuItem("Saved logins stay locked until you sign in.") { Enabled = false });
        }
        else
        {
            _pw.DropDownItems.Add(new ToolStripMenuItem("Unlocked as " + PasswordManager.UserName) { Enabled = false });
            Add(_pw, "Saved logins...", () => { using var f = new PasswordsForm(); f.ShowDialog(this); });
            Add(_pw, "Sign out (lock saved logins)", () => { PasswordManager.SignOut(); UpdatePasswordButton(); });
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
        Add(_menu, "New tab (Ctrl+T)", () => OpenTab(NewTabUrl));
        if (!_isPrivateWindow) Add(_menu, "New private tab", () => OpenTab(NewTabUrl, isPrivate: true));
        Add(_menu, "New window (Ctrl+N)", () => OpenNewWindow(NewTabUrl, false));
        Add(_menu, "New private window (Ctrl+Shift+N)", () => OpenNewWindow(NewTabUrl, true));
        var closed = new ToolStripMenuItem("Recently closed tabs");
        if (AppState.Closed.Items.Count == 0) closed.DropDownItems.Add(new ToolStripMenuItem("(none)") { Enabled = false });
        else
        {
            Add(closed, "Reopen closed tab (Ctrl+Shift+T)", () => ReopenClosed());
            closed.DropDownItems.Add(new ToolStripSeparator());
            foreach (var e in AppState.Closed.Items.Take(15).ToList())
            {
                var entry = e;
                var it = new ToolStripMenuItem((e.Ie ? "[IE] " : "") + Short2(e.Title.Length > 0 ? e.Title : e.Url, 60)) { ToolTipText = e.Url };
                it.Click += (_, _) => ReopenClosed(entry);
                closed.DropDownItems.Add(it);
            }
            closed.DropDownItems.Add(new ToolStripSeparator());
            Add(closed, "Clear this list", () => { AppState.Closed.Clear(); AppState.SaveClosed(); Diag.Log("tabs", "recently closed list cleared"); });
        }
        _menu.DropDownItems.Add(closed);
        var restore = new ToolStripMenuItem("Restore last session's tabs at startup") { Checked = AppState.RestoreSession };
        restore.Click += (_, _) => { AppState.RestoreSession = !AppState.RestoreSession; Diag.Log("settings", "restore session at startup " + (AppState.RestoreSession ? "on" : "off")); };
        _menu.DropDownItems.Add(restore);
        _menu.DropDownItems.Add(new ToolStripSeparator());

        Add(_menu, "Find in page... (Ctrl+F)", OpenFind);
        Add(_menu, "Print... (Ctrl+P)", PrintCurrent);
        Add(_menu, "Save page as PDF...", async () => await SavePdfCurrent());
        var zoom = new ToolStripMenuItem("Zoom");
        var cur = Current is CefTab zt ? zt.ZoomPercent : AppState.DefaultZoom;
        zoom.DropDownItems.Add(new ToolStripMenuItem("This tab: " + cur + "%  (Ctrl+scroll, Ctrl +/-/0)") { Enabled = false });
        Add(zoom, "Zoom in (Ctrl +)", () => ZoomCurrent(1, "menu"));
        Add(zoom, "Zoom out (Ctrl -)", () => ZoomCurrent(-1, "menu"));
        Add(zoom, "Reset to default (Ctrl 0)", () => ZoomCurrent(0, "menu"));
        zoom.DropDownItems.Add(new ToolStripSeparator());
        var def = new ToolStripMenuItem("Default page zoom for new tabs");
        foreach (var pct in Scaling.Steps.Where(s => s >= 67 && s <= 200))
        {
            var v = pct;
            var it = new ToolStripMenuItem(v + "%") { Checked = AppState.DefaultZoom == v };
            it.Click += (_, _) => { AppState.DefaultZoom = v; Diag.Log("zoom", "default page zoom for new tabs set to " + v + "%"); UpdateZoomButton(); };
            def.DropDownItems.Add(it);
        }
        Add(def, "Other...", () =>
        {
            var s = Prompt.Ask(this, "Default page zoom", "Default page zoom for new tabs (" + Scaling.Min + "-" + Scaling.Max + "%):", AppState.DefaultZoom.ToString());
            if (s == null) return;
            var v = Scaling.ParsePercent(s);
            if (v == null) { MessageBox.Show(this, "Type a percentage, for example 90 or 110.", "Default page zoom"); return; }
            AppState.DefaultZoom = v.Value; Diag.Log("zoom", "default page zoom for new tabs set to " + v.Value + "%");
        });
        zoom.DropDownItems.Add(def);
        zoom.DropDownItems.Add(new ToolStripMenuItem("Zoom is per tab and isn't remembered per site.") { Enabled = false });
        _menu.DropDownItems.Add(zoom);
        var au = Current as CefTab;
        Add(_menu, au == null ? "Audio, speed & A\u2013B loop (this tab)" : "Audio, speed & A\u2013B loop (" + au.Audio.Describe() + ")...", () =>
        {
            if (Current is CefTab c0 && _strip.Selected is BrowserPage p0) ShowVolume(c0, p0);
            else { Diag.Log("audio", "audio dialog not available: this tab is in IE mode or has no page", DiagLevel.Warn); MessageBox.Show(this, "Audio, speed and A\u2013B loop work in normal (Chromium) tabs, not in IE mode.", "Audio, speed & A\u2013B loop"); }
        });
        if (Current is IBrowserTab curHome && (curHome.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || curHome.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
        {
            bool isPinnedHome = AppState.HomePins.ContainsUrl(curHome.Url);
            Add(_menu, isPinnedHome ? "Unpin current site from Home screen" : "Pin current site to Home screen", () => ToggleHomePin(curHome.Url, curHome.Title));
        }
        Add(_menu, "Downloads (Ctrl+J)", () => _downloadsBtn.ShowDropDown());
        _menu.DropDownItems.Add(new ToolStripSeparator());

        Add(_menu, "History... (Ctrl+H)", ShowHistory);
        Add(_menu, "Clear history", () => { AppState.History.Clear(); AppState.SaveHistory(); AppState.Visits.Clear(); AppState.SaveVisits(); RefreshAutocomplete(); ReloadAllNewTabs(); Diag.Log("settings", "history and most-used tiles cleared"); });
        var ntp = new ToolStripMenuItem("New tab page with tiles (pins, bookmarks & most used)") { Checked = AppState.ShowNewTabPage };
        ntp.Click += (_, _) => { AppState.ShowNewTabPage = !AppState.ShowNewTabPage; Diag.Log("settings", "new tab page " + (AppState.ShowNewTabPage ? "on" : "off (search engine home)")); };
        _menu.DropDownItems.Add(ntp);
        var mu = new ToolStripMenuItem("Show \"Most used\" on New tab page") { Checked = AppState.ShowMostUsed };
        mu.Click += (_, _) => { AppState.ShowMostUsed = !AppState.ShowMostUsed; Diag.Log("settings", "Home Most used " + (AppState.ShowMostUsed ? "shown" : "hidden")); ReloadAllNewTabs(); };
        _menu.DropDownItems.Add(mu);
        var bar = new ToolStripMenuItem("Show bookmarks bar") { Checked = AppState.BookmarksBar };
        bar.Click += (_, _) => { AppState.BookmarksBar = !AppState.BookmarksBar; Diag.Log("settings", "bookmarks bar " + (AppState.BookmarksBar ? "shown" : "hidden")); foreach (var w in AppState.Windows) w._bmBar.Visible = AppState.BookmarksBar; };
        _menu.DropDownItems.Add(bar);
#if !STANDARD
        var tm = new ToolStripMenuItem("Totalmobile features (Auto Refresh, Job Alert, Total Filters)") { Checked = AppState.PageScriptsEnabled };
        tm.Click += (_, _) => { AppState.PageScriptsEnabled = !AppState.PageScriptsEnabled; Diag.Log("settings", "Totalmobile features " + (AppState.PageScriptsEnabled ? "on" : "off")); MessageBox.Show(this, "Takes effect on the next page load.", "Lean Browser"); };
        _menu.DropDownItems.Add(tm);
        Add(_menu, "Totalmobile site address...", EditTotalmobileSites);
        if (Current is CefTab alsoTab && SiteGate.HostOf(alsoTab.Url) is string alsoHost && alsoHost.Length > 0 && !SiteGate.IsTotalmobileHost(alsoHost))
        {
            var also = new ToolStripMenuItem("Also run Job Alert and Total Filters on " + alsoHost) { Checked = SiteGate.IsAlsoSite(alsoTab.Url) };
            also.Click += (_, _) => { SiteGate.SetAlsoSite(alsoTab.Url, !SiteGate.IsAlsoSite(alsoTab.Url)); MessageBox.Show(this, "Takes effect on the next page load.", "Lean Browser"); };
            _menu.DropDownItems.Add(also);
        }
#else
        var tm = new ToolStripMenuItem("Page scripts (Auto Refresh)") { Checked = AppState.PageScriptsEnabled };
        tm.Click += (_, _) => { AppState.PageScriptsEnabled = !AppState.PageScriptsEnabled; Diag.Log("settings", "Auto Refresh scripts " + (AppState.PageScriptsEnabled ? "on" : "off")); MessageBox.Show(this, "Takes effect on the next page load.", "Lean Browser"); };
        _menu.DropDownItems.Add(tm);
#endif
        var ryd = new ToolStripMenuItem("Show YouTube dislikes (Return YouTube Dislike)") { Checked = AppState.ShowDislikes };
        ryd.Click += (_, _) => { AppState.ShowDislikes = !AppState.ShowDislikes; Diag.Log("settings", "YouTube dislikes " + (AppState.ShowDislikes ? "on" : "off")); foreach (var c in CefTabs) c.SetDislikes(AppState.ShowDislikes); };
        _menu.DropDownItems.Add(ryd);
        var perfMenu = new ToolStripMenuItem("Memory & performance");
        var sleepSub = new ToolStripMenuItem("Sleep idle background tabs");
        foreach (var m in TabSleepPolicy.Presets)
        {
            var mv = m;
            var si = new ToolStripMenuItem(mv == 0 ? "Off" : "After " + mv + " minutes") { Checked = AppState.TabSleepMinutes == mv };
            si.Click += (_, _) => { AppState.TabSleepMinutes = mv; Diag.Log("perf", "idle tab sleeping set to " + (mv == 0 ? "off" : mv + " minutes")); };
            sleepSub.DropDownItems.Add(si);
        }
        perfMenu.DropDownItems.Add(sleepSub);
        Add(perfMenu, "Sleep eligible background tabs now", () =>
        {
            int n = SweepIdleTabs(manual: true);
            _status.Text = n > 0 ? "Put " + n + " background tab(s) to sleep to free memory." : "No eligible background tabs to sleep (active, pinned, " +
#if !STANDARD
                "Totalmobile, " +
#endif
                "audio and IE tabs stay awake).";
        });
        var rlimSub = new ToolStripMenuItem("Renderer process cap (next start)");
        foreach (var lim in new[] { 0, 4, 8, 12 })
        {
            var lv = lim;
            var li = new ToolStripMenuItem(lv == 0 ? "Default (Chromium decides)" : "Max " + lv + " renderers") { Checked = AppState.RendererLimit == lv };
            li.Click += (_, _) => { AppState.RendererLimit = lv; Diag.Log("perf", "renderer process cap set to " + (lv == 0 ? "default" : lv.ToString()) + " (takes effect on next start)"); };
            rlimSub.DropDownItems.Add(li);
        }
        perfMenu.DropDownItems.Add(rlimSub);
        _menu.DropDownItems.Add(perfMenu);
        var themeMenu = new ToolStripMenuItem("Theme");
        foreach (var (key, label) in new[] { ("system", "System (follow Windows light/dark)"), ("light", "Light"), ("dark", "Dark"), ("ledger", "Ledger") })
        {
            var ti = new ToolStripMenuItem(label) { Checked = Theme.Choice == key };
            ti.Click += (_, _) => { Diag.Log("menus", "Theme > " + label); Theme.Choice = key; };
            themeMenu.DropDownItems.Add(ti);
        }
        _menu.DropDownItems.Add(themeMenu);
        _menu.DropDownItems.Add(new ToolStripSeparator());
        Add(_menu, "Diagnostics...", ShowDiagnostics);
        Add(_menu, "Open data folder", () => ProcessGroup.OpenOutsideJob("explorer.exe", AppPaths.Root));
        Add(_menu, "About", () => MessageBox.Show(this, "Lean Browser" +
#if !STANDARD
            " Total" +
#endif
            " " + Diag.VersionLabel + " (64-bit) by StandingInRed Studios.\nEngine: Chromium " + CefSharp.Cef.ChromiumVersion + " (CEF " + CefSharp.Cef.CefVersion + ") via CefSharp.\nNo telemetry, no crash reporter, no Google sign-in or sync.\nAd blocking: " + AdBlock.Status, "About"));
        foreach (ToolStripItem i in _menu.DropDownItems) if (i is ToolStripMenuItem mi && mi.HasDropDownItems) MenuFit.Hook(mi, this, submenu: true);
        Theme.ApplyDropDown(_menu.DropDown);
    }

#if !STANDARD
    /// <summary>"Totalmobile site address": host patterns (e.g. *.clouddialogs.com or connect-28b.clouddialogs.com). Full URLs are fine:
    /// only the host is kept, so path changes at the back end of the URL don't matter.</summary>
    void EditTotalmobileSites()
    {
        var s = Prompt.Ask(this, "Totalmobile site address", "Sites where Job Alert and Total Filters run, besides the built-in Totalmobile domains.\nSeparate with commas. *.example.com covers every subdomain; a full address is fine (only the host is used).", SiteGate.SitesText);
        if (s == null) return;
        var ps = HostPatterns.Parse(s);
        if (ps.Count == 0 && s.Trim().Length > 0) { MessageBox.Show(this, "That doesn't look like a site address. Example: *.clouddialogs.com", "Totalmobile site address"); return; }
        SiteGate.SitesText = s;
        MessageBox.Show(this, "Saved: " + (ps.Count == 0 ? "(none)" : HostPatterns.Format(ps)) + "\n\nTakes effect on the next page load.", "Totalmobile site address");
        UpdateChrome();
    }
#endif

    static void Add(ToolStripDropDownItem m, string text, Action a)
    {
        var i = new ToolStripMenuItem(text);
        i.Click += (_, _) => { Diag.Log("menus", (m.Text.Length > 0 ? m.Text.Replace("&", "") + " > " : "") + text.Replace("&", "")); a(); };
        m.DropDownItems.Add(i);
    }

    // ----- bookmarks: the Bookmarks menu (everything, by folder) and the bookmarks bar; right-click any bookmark for more -----

    void BuildBookmarksMenu()
    {
        _bookmarksMenu.DropDownItems.Clear();
        Add(_bookmarksMenu, "Bookmark this page (Ctrl+D)", ToggleBookmark);
        Add(_bookmarksMenu, "New folder...", NewBookmarkFolder);
        _bookmarksMenu.DropDownItems.Add(new ToolStripSeparator());
        if (AppState.Bookmarks.Items.Count == 0 && AppState.Bookmarks.Folders.Count == 0) _bookmarksMenu.DropDownItems.Add(new ToolStripMenuItem("(none yet)") { Enabled = false });
        foreach (var f in AppState.Bookmarks.Folders)
        {
            var fi = new ToolStripMenuItem(f) { ToolTipText = "Folder. Right-click for folder options" };
            FillFolder(fi.DropDownItems, f);
            var folder = f;
            fi.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) ShowFolderMenu(folder); };
            _bookmarksMenu.DropDownItems.Add(fi);
        }
        FillFolder(_bookmarksMenu.DropDownItems, "");
        foreach (ToolStripItem i in _bookmarksMenu.DropDownItems) if (i is ToolStripMenuItem mi && mi.HasDropDownItems) MenuFit.Hook(mi, this, submenu: true);
        Theme.ApplyDropDown(_bookmarksMenu.DropDown);
        BuildBookmarksBar();
    }

    void FillFolder(ToolStripItemCollection items, string folder)
    {
        var list = AppState.Bookmarks.InFolder(folder).ToList();
        if (folder.Length > 0 && list.Count == 0) items.Add(new ToolStripMenuItem("(empty)") { Enabled = false });
        foreach (var b in list)
        {
            var bm = b;
            var item = new ToolStripMenuItem(Short(b.Title)) { ToolTipText = b.Url + "\nRight-click for more" };
            item.MouseDown += (_, e) => _menuButton = e.Button;
            item.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Right) { var at = Cursor.Position; CloseMenus(); BeginInvoke(new Action(() => ShowBookmarkMenu(bm, at))); }
                else if (e.Button == MouseButtons.Middle) { CloseMenus(); OpenBackgroundNextToCurrent(bm.Url, "middle-click on bookmark menu"); }
            };
            // a right or middle click on a menu item also raises Click; only a left click (or Enter) opens the bookmark here
            item.Click += (_, _) => { var b = _menuButton; _menuButton = MouseButtons.Left; if (b == MouseButtons.Left) Go(bm.Url); };
            items.Add(item);
        }
    }

    MouseButtons _menuButton = MouseButtons.Left;
    void CloseMenus() { _bookmarksMenu.DropDown.Close(); foreach (ToolStripItem i in _bmBar.Items) if (i is ToolStripDropDownItem d) d.DropDown.Close(); }

    void BuildBookmarksBar()
    {
        _bmBar.Items.Clear();
        _bmBar.Items.Add(_bookmarksMenu);
        _bmBar.Items.Add(new ToolStripSeparator());
        foreach (var f in AppState.Bookmarks.Folders)
        {
            var folder = f;
            var dd = new ToolStripDropDownButton(Short2(f, 24)) { ToolTipText = f + "\nRight-click for folder options" };
            FillFolder(dd.DropDownItems, f);
            dd.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) ShowFolderMenu(folder); };
            _bmBar.Items.Add(dd);
            MenuFit.Hook(dd, this, submenu: false);
            Theme.ApplyDropDown(dd.DropDown);
        }
        foreach (var b in AppState.Bookmarks.InFolder("").ToList())
        {
            var bm = b;
            var btn = new ToolStripButton(Short2(b.Title, 24)) { ToolTipText = b.Title + "\n" + b.Url + "\nRight-click for more" };
            btn.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) Go(bm.Url);
                else if (e.Button == MouseButtons.Middle) OpenBackgroundNextToCurrent(bm.Url, "middle-click on bookmark bar");
                else if (e.Button == MouseButtons.Right) ShowBookmarkMenu(bm, Cursor.Position);
            };
            _bmBar.Items.Add(btn);
        }
        if (AppState.Bookmarks.Items.Count == 0) _bmBar.Items.Add(new ToolStripLabel("Bookmarks you add (Ctrl+D) appear here") { Enabled = false });
        var p = Theme.Current;
        _bmBar.MouseUp -= OnBarMouseUp; _bmBar.MouseUp += OnBarMouseUp;
        foreach (ToolStripItem i in _bmBar.Items) if (i is not ToolStripTextBox) i.ForeColor = _isPrivateWindow ? Color.White : p.Text;
        Theme.ApplyDropDown(_bmBar.OverflowButton.DropDown);
    }

    void OnBarMouseUp(object? s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right || _bmBar.GetItemAt(e.Location) != null) return;
        var m = new ContextMenuStrip();
        var nf = new ToolStripMenuItem("New folder..."); nf.Click += (_, _) => BeginInvoke(new Action(NewBookmarkFolder)); m.Items.Add(nf);
        var add = new ToolStripMenuItem("Bookmark this page"); add.Click += (_, _) => BeginInvoke(new Action(ToggleBookmark)); m.Items.Add(add);
        var hide = new ToolStripMenuItem("Hide bookmarks bar"); hide.Click += (_, _) => { AppState.BookmarksBar = false; foreach (var w in AppState.Windows) w._bmBar.Visible = false; Diag.Log("settings", "bookmarks bar hidden"); }; m.Items.Add(hide);
        ShowMenu(m, _bmBar.PointToScreen(e.Location));
    }

    void ShowMenu(ContextMenuStrip m, Point screen)
    {
        Theme.ApplyDropDown(m);
        m.Closed += (_, _) => BeginInvoke(new Action(m.Dispose));
        MenuFit.ShowAt(m, this, screen);
    }

    /// <summary>Right-click a bookmark (bar or menu): open, open in new tab, open in private tab, edit, copy link, delete, new folder.</summary>
    void ShowBookmarkMenu(Bookmark b, Point screen)
    {
        Diag.Log("menus", "bookmark right-click menu opened");
        var m = new ContextMenuStrip();
        void A(string text, Action a, bool enabled = true) { var i = new ToolStripMenuItem(text) { Enabled = enabled }; i.Click += (_, _) => { Diag.Log("bookmarks", text + " (bookmark menu)"); BeginInvoke(a); }; m.Items.Add(i); }
        A("Open", () => Go(b.Url));
        A("Open in new tab", () => OpenTab(b.Url));
        A("Open in private tab", () => OpenTab(b.Url, isPrivate: true, forceIe: false));
        m.Items.Add(new ToolStripSeparator());
        A("Edit...", () => EditBookmark(b));
        A("Copy link", () => { try { Clipboard.SetText(b.Url); _status.Text = "Link copied."; } catch (Exception ex) { _status.Text = "Couldn't copy: " + ex.Message; } });
        A("Delete", () => { AppState.Bookmarks.Remove(b.Url); AppState.SaveBookmarks(); _status.Text = "Bookmark deleted."; });
        m.Items.Add(new ToolStripSeparator());
        A("New folder...", NewBookmarkFolder);
        ShowMenu(m, screen);
    }

    void ShowFolderMenu(string folder)
    {
        CloseMenus();
        var screen = Cursor.Position;
        BeginInvoke(new Action(() =>
        {
            var m = new ContextMenuStrip();
            void A(string text, Action a, bool enabled = true) { var i = new ToolStripMenuItem(text) { Enabled = enabled }; i.Click += (_, _) => { Diag.Log("bookmarks", text + " (folder menu)"); BeginInvoke(a); }; m.Items.Add(i); }
            var inside = AppState.Bookmarks.InFolder(folder).ToList();
            A("Open all in new tabs (" + inside.Count + ")", () => { foreach (var b in inside) OpenTab(b.Url); }, inside.Count > 0);
            A("Rename folder...", () =>
            {
                var n = Prompt.Ask(this, "Rename folder", "Folder name:", folder);
                if (n == null) return;
                if (!AppState.Bookmarks.RenameFolder(folder, n)) { MessageBox.Show(this, "That name is empty or already used.", "Rename folder"); return; }
                AppState.SaveBookmarks();
            });
            A("Delete folder (keeps its bookmarks)", () => { AppState.Bookmarks.DeleteFolder(folder); AppState.SaveBookmarks(); });
            m.Items.Add(new ToolStripSeparator());
            A("New folder...", NewBookmarkFolder);
            ShowMenu(m, screen);
        }));
    }

    void NewBookmarkFolder()
    {
        var n = Prompt.Ask(this, "New folder", "Folder name:", "New folder");
        if (n == null) return;
        if (!AppState.Bookmarks.AddFolder(n)) { MessageBox.Show(this, "That name is empty or already used.", "New folder"); return; }
        Diag.Log("bookmarks", "folder created");
        AppState.SaveBookmarks();
    }

    void EditBookmark(Bookmark b)
    {
        using var f = new BookmarkEditForm(b.Title, b.Url, b.Folder, AppState.Bookmarks.Folders);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var url = f.Url.Contains("://") ? f.Url : "https://" + f.Url;
        if (!AppState.Bookmarks.Update(b.Url, f.Title, url, f.Folder)) { MessageBox.Show(this, "Couldn't save: the address is empty or another bookmark already has it.", "Edit bookmark"); return; }
        Diag.Log("bookmarks", "bookmark edited");
        AppState.SaveBookmarks();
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
        if (!t.AutoRefresh.Running) t.AutoRefresh.LoadSiteOptions(looksLikeOrdersScreen:
#if !STANDARD
            SiteGate.TotalmobileAllowed(t.Url, t.Url) ||
#endif
            t.Url.IndexOf(".aspx", StringComparison.OrdinalIgnoreCase) >= 0);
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

    void ReplaceCurrent(string url, bool ie) { if (SelectedPage is BrowserPage tp && tp.Tag is IBrowserTab) ReplaceTab(tp, url, ie); else OpenTab(url, forceIe: ie); }

    /// <summary>Reloads a tab's page in the other engine, in the same strip position.</summary>
    void ReplaceTab(BrowserPage old, string url, bool ie)
    {
        int idx = _strip.Pages.IndexOf(old);
        Diag.Log("tabs", "switched tab to " + (ie ? "IE mode " : "normal mode ") + url);
        var keep = (old.Tag as CefTab)?.Audio.Copy();
        OpenTab(url, forceIe: ie, at: idx, pinned: old.Pinned);
        if (keep != null && !keep.IsDefault && _strip.Pages.ElementAtOrDefault(Math.Max(0, Math.Min(idx, _strip.Pages.Count - 1)))?.Tag is CefTab nc) nc.SetAudioState(keep, "engine switch");
        _strip.Pages.Remove(old); _content.Controls.Remove(old); (old.Tag as IBrowserTab)?.Close(); old.Dispose();
        if (old.Pinned) SavePinned();
        _strip.Invalidate();
    }

    void SwitchEngine(BrowserPage tp, bool toIe)
    {
        if (tp.Tag is not IBrowserTab t) return;
        var url = t.Url;
        if (!url.StartsWith("http")) { MessageBox.Show(this, "This tab has no web address to reload.", "Lean Browser"); return; }
        if (toIe && SiteRules.NeverIe(url)) { MessageBox.Show(this, SiteRules.KeyFor(url) + " can't run in IE mode (it would get no ad blocking). IE mode is for the CCTV viewer.", "IE mode"); return; }
        ReplaceTab(tp, url, toIe);
    }


    void OpenBackgroundNextToCurrent(string url, string how)
    {
        if (Current != null) OpenLinkTab(Current, url, foreground: false, how: how);
        else { Diag.Log("tabs", "opened background tab (" + how + ") " + DiagUrl(url, _isPrivateWindow)); OpenTab(url, select: false); }
    }

    void DuplicateTab(BrowserPage tp, bool select, string how)
    {
        if (tp.Tag is not IBrowserTab t) return;
        if (!(t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || NewTabPage.IsNewTab(t.Url))) return;
        int at = _strip.Pages.IndexOf(tp) + 1;
        if (at <= 0) at = -1;
        Diag.Log("tabs", "duplicated tab into a " + (select ? "foreground" : "background") + " tab (" + how + ") " + DiagUrl(t.Url, t.IsPrivate));
        var srcAudio = (t as CefTab)?.Audio.Copy() ?? (t as DiscardedTab)?.SavedAudio.Copy();
        OpenTab(t.Url, isPrivate: t.IsPrivate, forceIe: t.IsIeMode, at: at, select: select);
        if (srcAudio != null && !srcAudio.IsDefault)
        {
            var opened = at >= 0 && at < _strip.Pages.Count ? _strip.Pages[at].Tag as CefTab : Current as CefTab;
            if (opened != null && opened != t) opened.SetAudioState(srcAudio, "duplicated tab");
        }
    }

    TabSleepInfo SleepInfoOf(BrowserPage p)
    {
        var t = p.Tag as IBrowserTab;
        var c = t as CefTab;
#if STANDARD
        bool tm = false;
#else
        bool tm = c != null && SiteGate.TotalmobileAllowed(c.Url, c.Url);
#endif
        return new TabSleepInfo
        {
            Url = t?.Url ?? "",
            IsSelected = p == _strip.Selected,
            IsHidden = _hidden.Contains(p),
            IsPinned = p.Pinned,
            IsIeMode = t?.IsIeMode ?? false,
            IsPrivate = (t?.IsPrivate ?? false) || _isPrivateWindow,
            IsProtectedSite = tm,
            AutoRefreshRunning = c?.AutoRefresh.Running ?? false,
            AudioPlaying = c?.AudioPlaying ?? false,
            IsLoading = c?.IsLoading ?? false,
            IsAlreadyDiscarded = t is DiscardedTab,
            LastActive = c?.LastActive ?? DateTime.Now,
        };
    }

    void SleepTab(BrowserPage p, string why)
    {
        if (p.Tag is not CefTab c) return;
        var url = c.Url; var title = c.Title; var audio = c.Audio.Copy(); var zoom = c.ZoomPercent;
        var dt = new DiscardedTab(url, title, audio, zoom);
        p.Controls.Remove(c.View);
        c.Close();
        p.Tag = dt;
        p.Controls.Add(dt.View);
        SetLabel(p);
        p.Tip = (string.IsNullOrWhiteSpace(title) ? url : title) + "\n" + url + "\n(Sleeping to save memory - click to reload)";
        _strip.Invalidate();
        Diag.Log("perf", "put idle tab to sleep (" + why + "): " + HostPatterns.HostOf(url), DiagLevel.Ok);
    }

    void WakeTab(BrowserPage p, DiscardedTab dt)
    {
        var url = dt.Url; var audio = dt.SavedAudio.Copy(); var zoom = dt.SavedZoom;
        var sleptSec = (int)(DateTime.Now - dt.SleptAt).TotalSeconds;
        p.Controls.Remove(dt.View);
        dt.Close();
        var c = new CefTab(this, url, isPrivate: false);
        c.AutoRefresh.Changed += (_, _) => { if (c == Current) UpdateLive(); };
        c.FindResult += (n, a) => { if (c == Current) _find.ShowResult(n, a); };
        c.AudioChanged += (_, _) => { if (!IsDisposed) _strip.Invalidate(); };
        c.StateChanged += (_, _) => { if (IsDisposed) return; SetLabel(p); if (c == Current) UpdateChrome(); };
        if (!audio.IsDefault) c.SetAudioState(audio, "woke sleeping tab");
        p.Tag = c;
        p.Controls.Add(c.View);
        SetLabel(p);
        _strip.Invalidate();
        Diag.Log("perf", "woke sleeping tab after " + sleptSec + " s: " + HostPatterns.HostOf(url), DiagLevel.Info);
    }

    int SweepIdleTabs(bool manual = false)
    {
        int mins = AppState.TabSleepMinutes;
        if (!manual && mins <= 0) return 0;
        int slept = 0; var now = DateTime.Now;
        foreach (var p in _strip.Pages.ToList())
        {
            var info = SleepInfoOf(p);
            if (manual)
            {
                if (TabSleepPolicy.CanSleepManually(info)) { SleepTab(p, "manual sleep"); slept++; }
            }
            else if (TabSleepPolicy.ShouldAutoSleep(info, now, mins, out var why))
            {
                SleepTab(p, why); slept++;
            }
        }
        return slept;
    }

    // ----- tab strip: right-click menu, tab list, hidden tabs -----

    /// <summary>Volume & mute (this tab). Changes apply straight away; the tab strip icon follows.</summary>
    /// <summary>Per-tab audio state of every open tab in every window, for the diagnostics report and export.</summary>
    internal static string AudioSummaryAll()
    {
        var sb = new System.Text.StringBuilder();
        int w = 0;
        foreach (var win in AppState.Windows.ToList())
        {
            w++;
            try
            {
                var pages = win._strip.Pages.Concat(win._hidden).ToList();
                if (pages.Count == 0) { sb.Append("window ").Append(w).Append(": no tabs\r\n"); continue; }
                int i = 0;
                foreach (var p in pages)
                {
                    i++;
                    if (p.Tag is not IBrowserTab t) continue;
                    var host = t.IsPrivate ? "(private tab)" : HostPatterns.HostOf(t.Url);
                    var c = t as CefTab;
                    sb.Append("window ").Append(w).Append(win._isPrivateWindow ? " (private)" : "").Append(' ')
                      .Append(LeanBrowser.Core.TabAudioReport.Line(i, t.IsIeMode ? "IE mode" : t is DiscardedTab ? "sleeping" : c == null ? "preview" : "web", host, c?.Audio, c?.AudioPlaying ?? false, win._hidden.Contains(p), p.Pinned)).Append("\r\n");
                }
            }
            catch (Exception ex) { sb.Append("window ").Append(w).Append(": ").Append(ex.Message).Append("\r\n"); }
        }
        if (sb.Length == 0) sb.Append("no windows\r\n");
        return sb.ToString().TrimEnd();
    }

    /// <summary>0.6.3: A-B loop hotkeys for the current tab.</summary>
    void LoopHotkey(string action, string how)
    {
        if (Current is not CefTab t) { Diag.Log("audio", how + " ignored: A-B loop isn't available in this tab", DiagLevel.Warn); return; }
        _ = t.LoopHotkeyAsync(action, how);
    }

    VolumeForm? _openVolume;
    CefTab? _openVolumeTab;

    void ShowVolume(CefTab tab, BrowserPage page)
    {
        Diag.Log("audio", "audio/speed/loop dialog opened for tab " + (HostPatterns.HostOf(tab.Url) is var h && h.Length > 0 ? h : "(no page)") + " (" + tab.Audio.Describe() + ")");
        using var f = new VolumeForm(HostPatterns.HostOf(tab.Url), tab.Audio.Copy(),
            (st, how) => { if (!tab.View.IsDisposed) tab.SetAudioState(st, how); },
            () => tab.View.IsDisposed ? Task.FromResult<double?>(null) : tab.GetActiveMediaTimeAsync());
        // 0.6.3: keep the dialog in sync with loop changes made on the YouTube player bar or with the hotkeys
        EventHandler onLoop = (_, _) => { if (!f.IsDisposed && !tab.View.IsDisposed) f.SyncLoopFromTab(tab.Audio); };
        tab.AudioChanged += onLoop;
        _openVolume = f; _openVolumeTab = tab;
        f.KeyPreview = true;
        f.KeyDown += (_, e) =>
        {
            if (!e.Alt || e.Control) return;
            string? act = e.KeyCode == Keys.OemOpenBrackets ? "a" : e.KeyCode == Keys.OemCloseBrackets ? "b"
                : e.KeyCode is Keys.OemPipe or Keys.OemBackslash ? "x" : null;
            if (act == null || tab.View.IsDisposed) return;
            e.Handled = true; e.SuppressKeyPress = true;
            _ = tab.LoopHotkeyAsync(act, "hotkey Alt+" + (act == "a" ? "[" : act == "b" ? "]" : "\\") + " (Audio dialog)");
        };
        try { f.ShowDialog(this); }
        finally { tab.AudioChanged -= onLoop; _openVolume = null; _openVolumeTab = null; }
        _strip.Invalidate();
        UpdateMediaButton();
    }

    void ShowTabMenu(BrowserPage tp, Point screen)
    {
        if (tp.Tag is not IBrowserTab t) return;
        Diag.Log("menus", "tab right-click menu opened");
        var m = new ContextMenuStrip();
        void A(string text, Action a, bool enabled = true) { var i = new ToolStripMenuItem(text) { Enabled = enabled }; i.Click += (_, _) => BeginInvoke(a); m.Items.Add(i); }
        A("Reload", () => t.Reload());
        A("Duplicate", () => DuplicateTab(tp, select: true, how: "tab menu"), t.Url.StartsWith("http") || NewTabPage.IsNewTab(t.Url));
        A(tp.Pinned ? "Unpin tab" : "Pin tab", () => TogglePin(tp), !t.IsPrivate && !_isPrivateWindow);
        if (t is CefTab)
        {
            var whyNo = TabSleepPolicy.ProtectedReason(SleepInfoOf(tp));
            A(whyNo.Length == 0 ? "Sleep tab now (free memory)" : "Sleep tab (" + whyNo + ")", () => SleepTab(tp, "tab menu"), whyNo.Length == 0);
        }
        if (t is CefTab at)
        {
            A(at.Audio.Muted ? "Unmute tab" : "Mute tab", () => at.SetAudio(at.Audio.Volume, !at.Audio.Muted, "tab menu"));
            A("Audio, speed & A\u2013B loop... (" + at.Audio.Describe() + ")", () => ShowVolume(at, tp));
            var spMenu = new ToolStripMenuItem("Playback speed (" + TabAudio.FormatRate(at.Audio.Rate) + ")");
            foreach (var r in new[] { 0.5, 1.0, 1.5, 2.0, 3.0, 4.0, 5.0 })
            {
                var rate = r;
                var si = new ToolStripMenuItem(TabAudio.FormatRate(rate)) { Checked = Math.Abs(at.Audio.Rate - rate) < 0.01 };
                si.Click += (_, _) => BeginInvoke(new Action(() => { var st = at.Audio.Copy(); st.Rate = rate; at.SetAudioState(st, "tab menu speed"); }));
                spMenu.DropDownItems.Add(si);
            }
            m.Items.Add(spMenu);
        }
        else A("Audio, speed & A\u2013B loop (not in IE mode)", () => { }, false);
        if (t.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            bool hp = AppState.HomePins.ContainsUrl(t.Url);
            A(hp ? "Unpin from Home screen" : "Pin to Home screen", () => ToggleHomePin(t.Url, t.Title));
        }
        A("Hide tab (keeps running)", () => HideTab(tp));
        if (t.IsIeMode) A("Switch to normal mode", () => SwitchEngine(tp, false));
        else if (t.IsPrivate || _isPrivateWindow) A("Switch to IE mode (not in private tabs)", () => { }, false);
        else if (SiteRules.NeverIe(t.Url)) A("Switch to IE mode (not for this site)", () => { }, false);
        else A("Switch to IE mode", () => SwitchEngine(tp, true));
        m.Items.Add(new ToolStripSeparator());
        A("Close tab", () => CloseTab(tp));
        A("Close other tabs (keeps pinned)", () => { foreach (var p in _strip.Pages.Where(p => p != tp && !p.Pinned).ToList()) CloseTab(p); }, _strip.Pages.Any(p => p != tp && !p.Pinned));
        A("Reopen closed tab (Ctrl+Shift+T)", () => ReopenClosed(), AppState.Closed.Items.Count > 0);
        ShowMenu(m, screen);
    }

    /// <summary>The strip's "more tabs" list (every tab, when they don't all fit) or the hidden-tabs list.</summary>
    void ShowListMenu(Point screen, bool hiddenOnly)
    {
        Diag.Log("menus", hiddenOnly ? "hidden tabs menu opened" : "all tabs menu opened");
        var m = new ContextMenuStrip();
        IEnumerable<BrowserPage> pages = hiddenOnly ? _hidden.ToList() : _strip.Pages.ToList();
        foreach (var tp in pages)
        {
            if (tp.Tag is not IBrowserTab t) continue;
            var page = tp;
            var label = (tp.Pinned ? "(pinned) " : "") + (t.IsIeMode ? "[IE] " : t.IsPrivate ? "[Private] " : "") + Short2(LookOf(tp).Title, 50) + (hiddenOnly ? "   \u2014   " + Short2(t.Url, 60) : "");
            var item = new ToolStripMenuItem(label) { ToolTipText = t.Url, Checked = page == SelectedPage };
            item.Click += (_, _) => BeginInvoke(new Action(() => { if (hiddenOnly) ShowHidden(page); else SelectPage(page); }));
            m.Items.Add(item);
        }
        if (hiddenOnly && _hidden.Count > 0) { m.Items.Add(new ToolStripSeparator()); var all = new ToolStripMenuItem("Show all"); all.Click += (_, _) => BeginInvoke(new Action(() => { foreach (var tp in _hidden.ToList()) ShowHidden(tp); })); m.Items.Add(all); }
        ShowMenu(m, screen);
    }

    /// <summary>Hidden tabs leave the strip but keep running: the browser control moves to an off-screen host panel,
    /// so Auto Refresh, Job Alert and a CCTV feed carry on.</summary>
    void HideTab(BrowserPage tp)
    {
        if (tp.Tag is not IBrowserTab t || _hidden.Contains(tp)) return;
        if (RealCount <= 1) OpenTab(NewTabUrl); // always keep one visible tab
        SelectNeighbour(tp);
        _strip.Pages.Remove(tp);
        _content.Controls.Remove(tp);
        _hiddenHost.Controls.Add(t.View);
        _hidden.Add(tp);
        if (t is CefTab hiddenCef) hiddenCef.SetHidden(true); // tell Chromium the page is hidden so it throttles timers/rendering
        if (tp.Pinned) { tp.Pinned = false; SavePinned(); }
        Diag.Log("tabs", "hid tab (keeps running) " + DiagUrl(t.Url, t.IsPrivate) + "; hidden now " + _hidden.Count);
        UpdateHiddenButton();
    }

    void ShowHidden(BrowserPage tp)
    {
        if (!_hidden.Remove(tp) || tp.Tag is not IBrowserTab t) return;
        tp.Controls.Add(t.View);
        if (t is CefTab shownCef) shownCef.SetHidden(false);
        InsertPage(tp, -1);
        _content.Controls.Add(tp);
        SelectPage(tp);
        Diag.Log("tabs", "showed hidden tab " + DiagUrl(t.Url, t.IsPrivate) + "; hidden now " + _hidden.Count);
        SetLabel(tp); UpdateHiddenButton();
    }

    void UpdateHiddenButton() { _strip.HiddenCount = _hidden.Count; _strip.Invalidate(); }

    // ----- IE plugin fullscreen: the window goes immersive (no header, page covers the monitor) -----

    void EnterImmersive(IeTab it)
    {
        if (_immersive) return;
        _immersive = true;
        _preBorder = FormBorderStyle; _preState = WindowState; _preBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _nav.Visible = _bmBar.Visible = _statusBar.Visible = _strip.Visible = false; _find.Visible = false; _playerBar.Visible = false;
        var scr = Screen.FromControl(this).Bounds;
        FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Normal; Bounds = scr;
        LayoutImmersive();
        BeginInvoke(new Action(() => it.FitFullscreen("immersive")));
    }

    void LayoutImmersive() { }

    /// <summary>A key typed in the IE helper's window (another process), handed back so tab shortcuts keep working.</summary>
    void OnIeKey(IeTab it, Keys k)
    {
        Diag.Log("ie", "shortcut from the IE page: " + k);
        if (k == Keys.Escape) { if (_immersive) ExitImmersive(); return; }
        if (k == Keys.F11 && _immersive) { ExitImmersive(); return; }
        if (IsShortcut(k)) RunShortcut(k);
    }

    void ExitImmersive()
    {
        if (!_immersive) return;
        _immersive = false;
        _nav.Visible = _statusBar.Visible = _strip.Visible = true; _bmBar.Visible = AppState.BookmarksBar;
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

/// <summary>Edit a bookmark: name, address and folder.</summary>
sealed class BookmarkEditForm : Form
{
    readonly TextBox _title = new() { Width = 380 }, _url = new() { Width = 380 };
    readonly ComboBox _folder = new() { Width = 380, DropDownStyle = ComboBoxStyle.DropDown };
    public string Title => _title.Text.Trim();
    public string Url => _url.Text.Trim();
    public string Folder => _folder.Text.Trim() == "(no folder)" ? "" : _folder.Text.Trim();

    public BookmarkEditForm(string title, string url, string folder, IEnumerable<string> folders)
    {
        Text = "Edit bookmark"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; StartPosition = FormStartPosition.CenterParent; Padding = new Padding(10);
        Load += (_, _) => Theme.Register(this);
        _title.Text = title; _url.Text = url;
        _folder.Items.Add("(no folder)"); foreach (var f in folders) _folder.Items.Add(f);
        _folder.Text = folder.Length == 0 ? "(no folder)" : folder;
        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
        var row = new FlowLayoutPanel { AutoSize = true }; row.Controls.AddRange(new Control[] { ok, cancel });
        flow.Controls.AddRange(new Control[] { new Label { Text = "Name:", AutoSize = true }, _title, new Label { Text = "Address:", AutoSize = true }, _url,
            new Label { Text = "Folder (type a new name to create one):", AutoSize = true }, _folder, row });
        Controls.Add(flow); AcceptButton = ok; CancelButton = cancel;
    }
}
