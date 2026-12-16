using LeanBrowser.Core;

namespace LeanBrowser.App;

sealed class MainForm : Form
{
    public static event EventHandler<MainForm>? WindowCreated;
    static readonly Color PrivateBack = Color.FromArgb(58, 36, 84), PrivateTab = Color.FromArgb(92, 58, 130), IeTabColor = Color.FromArgb(214, 226, 240);

    readonly bool _isPrivateWindow;
    readonly TabControl _tabs = new() { Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed, Padding = new Point(14, 4) };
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
    readonly ToolStripButton _alerts = new("Alerts: 0") { ToolTipText = "Job Alert emergencies" };
    readonly ToolStripDropDownButton _filters = new("Filters") { ToolTipText = "Total Filters presets for the Totalmobile orders screen" };
    readonly ToolStripDropDownButton _ie = new("IE mode (CCTV)") { ToolTipText = "Open this site in IE mode for the Hikvision plugin" };
    readonly ToolStripDropDownButton _vpn = new("VPN") { ToolTipText = "Switch whole-PC VPN profile" };
    readonly ToolStripDropDownButton _menu = new("\u2630 Menu");
    readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 1000 };

    public IEnumerable<CefTab> CefTabs => _tabs.TabPages.Cast<TabPage>().Select(p => p.Tag).OfType<CefTab>();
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
            _address, _engine, _star, _menu,
        });
        _tools.Items.AddRange(new ToolStripItem[] { _bookmarksMenu, new ToolStripSeparator(), _shield, _autoRefresh, _alerts, _filters, new ToolStripSeparator(), _ie, _vpn });
        _statusBar.Items.AddRange(new ToolStripItem[] { _status, _blocked });
        _address.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        _address.AutoCompleteSource = AutoCompleteSource.CustomSource;
        _address.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(_address.Text); } };
        _address.Enter += (_, _) => BeginInvoke(new Action(() => _address.SelectAll()));

        _shield.ButtonClick += (_, _) => ToggleShield();
        _shield.DropDownOpening += (_, _) => BuildShieldMenu();
        _autoRefresh.Click += (_, _) => { if (Current is CefTab t) ShowAutoRefresh(t); else MessageBox.Show(this, "Auto Refresh works in normal and private tabs, not IE mode.", "Auto Refresh"); };
        _alerts.Click += (_, _) => ShowJobAlerts();
        _filters.DropDownOpening += async (_, _) => await BuildFiltersMenu();
        _ie.DropDownOpening += (_, _) => BuildIeMenu();
        _vpn.DropDownOpening += (_, _) => BuildVpnMenu();
        _star.Click += (_, _) => ToggleBookmark();
        BuildEngineMenu(); BuildMainMenu(); BuildBookmarksMenu();
        AppState.BookmarksChanged += OnBookmarksChanged;
        JobAlertService.Changed += OnAlertsChanged;
        AdBlock.Updated += OnAdblockUpdated;

        if (isPrivate)
        {
            _nav.BackColor = _tools.BackColor = _statusBar.BackColor = PrivateBack;
            foreach (ToolStripItem i in _nav.Items.Cast<ToolStripItem>().Concat(_tools.Items.Cast<ToolStripItem>())) if (i is not ToolStripTextBox) i.ForeColor = Color.White;
            _status.ForeColor = _blocked.ForeColor = Color.White;
        }

        _tabs.DrawItem += DrawTab;
        _tabs.SelectedIndexChanged += (_, _) => UpdateChrome();
        _tabs.MouseUp += (_, e) => { if (e.Button == MouseButtons.Middle) CloseTabAt(e.Location); };
        Resize += (_, _) => FitAddress();
        _uiTimer.Tick += (_, _) => UpdateLive();
        _uiTimer.Start();

        Controls.Add(_tabs); Controls.Add(_tools); Controls.Add(_nav); Controls.Add(_statusBar);
        AppState.Windows.Add(this);
        FormClosing += OnClosing;
        FormClosed += (_, _) =>
        {
            AppState.Windows.Remove(this);
            AppState.BookmarksChanged -= OnBookmarksChanged; JobAlertService.Changed -= OnAlertsChanged; AdBlock.Updated -= OnAdblockUpdated;
        };
        RefreshAutocomplete();
        FitAddress();
        OnAlertsChanged(null, EventArgs.Empty);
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
    void OnAlertsChanged(object? s, EventArgs e)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(new Action(() => OnAlertsChanged(s, e))); return; }
        int n = JobAlertService.Tracker.ActiveCount;
        _alerts.Text = "Alerts: " + n;
        _alerts.BackColor = n > 0 ? Color.FromArgb(179, 59, 50) : (_isPrivateWindow ? PrivateBack : SystemColors.Control);
        _alerts.ForeColor = n > 0 || _isPrivateWindow ? Color.White : SystemColors.ControlText;
    }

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

    public void OpenTab(string url, bool? isPrivate = null, bool? forceIe = null)
    {
        bool priv = isPrivate ?? _isPrivateWindow;
        bool ie = !priv && (forceIe ?? AppState.Sites.IsIeMode(url));
        IBrowserTab tab;
        if (ie) { tab = new IeTab(); tab.Navigate(url); }
        else
        {
            var c = new CefTab(this, url, priv);
            c.AutoRefresh.Changed += (_, _) => { if (c == Current) UpdateLive(); };
            tab = c;
        }
        var page = new TabPage(priv ? "Private" : "New tab") { Tag = tab };
        page.Controls.Add(tab.View);
        tab.StateChanged += (_, _) => { page.Text = TabLabel(tab); _tabs.Invalidate(); if (tab == Current) UpdateChrome(); };
        _tabs.TabPages.Add(page);
        _tabs.SelectedTab = page;
        UpdateChrome();
    }

    static string TabLabel(IBrowserTab t) => Short((t.IsPrivate ? "\U0001F576 " : t.IsIeMode ? "[IE] " : "") + t.Title) + "   ";

    void DrawTab(object? sender, DrawItemEventArgs e)
    {
        var page = _tabs.TabPages[e.Index];
        var tab = page.Tag as IBrowserTab;
        bool sel = e.Index == _tabs.SelectedIndex;
        Color back = tab?.IsPrivate == true ? PrivateTab : tab?.IsIeMode == true ? IeTabColor : sel ? SystemColors.Window : SystemColors.Control;
        Color fore = tab?.IsPrivate == true ? Color.White : SystemColors.ControlText;
        using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
        if (sel) using (var p = new Pen(tab?.IsPrivate == true ? Color.White : SystemColors.Highlight, 2)) e.Graphics.DrawLine(p, e.Bounds.Left + 2, e.Bounds.Bottom - 2, e.Bounds.Right - 2, e.Bounds.Bottom - 2);
        TextRenderer.DrawText(e.Graphics, page.Text, Font, e.Bounds, fore, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.LeftAndRightPadding);
    }

    public bool IsForegroundTab(CefTab t) => ActiveForm == this && WindowState != FormWindowState.Minimized && Current == t;

    void CloseCurrentTab() { if (_tabs.SelectedTab != null) CloseTab(_tabs.SelectedTab); }

    void CloseTab(TabPage tp)
    {
        var t = tp.Tag as IBrowserTab;
        _tabs.TabPages.Remove(tp);
        t?.Close();
        tp.Dispose();
        if (_tabs.TabCount == 0) Close();
    }

    void CloseTabAt(Point p)
    {
        for (int i = 0; i < _tabs.TabCount; i++)
            if (_tabs.GetTabRect(i).Contains(p)) { CloseTab(_tabs.TabPages[i]); break; }
    }

    void OnClosing(object? s, FormClosingEventArgs e)
    {
        // Session restore covers normal tabs of the last normal window only; private tabs are never saved.
        if (!_isPrivateWindow && AppState.Windows.Count(w => !w._isPrivateWindow) == 1)
        {
            var lines = _tabs.TabPages.Cast<TabPage>().Select(p => p.Tag as IBrowserTab).Where(t => t != null && !t.IsPrivate && t.Url.StartsWith("http"))
                .Select(t => (t!.IsIeMode ? "ie\t" : "web\t") + t.Url);
            AppPaths.WriteText(AppPaths.Session, string.Join("\n", lines));
        }
        foreach (var tp in _tabs.TabPages.Cast<TabPage>().ToList()) { (tp.Tag as IBrowserTab)?.Close(); }
    }

    public void RestoreSessionOrHome()
    {
        if (!_isPrivateWindow)
            foreach (var line in AppPaths.ReadText(AppPaths.Session).Split('\n'))
            {
                var p = line.TrimEnd('\r').Split('\t');
                if (p.Length == 2 && p[1].StartsWith("http")) OpenTab(p[1], forceIe: p[0] == "ie");
            }
        if (_tabs.TabCount == 0) OpenTab(HomeUrl);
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
            case Keys.Control | Keys.Tab: if (_tabs.TabCount > 1) _tabs.SelectedIndex = (_tabs.SelectedIndex + 1) % _tabs.TabCount; return true;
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
        _shield.Enabled = cef; _autoRefresh.Enabled = cef; _filters.Enabled = cef;
        _shield.Text = !cef ? "Shield: n/a" : AppState.Sites.IsBlockingEnabled(c.Url) ? "Shield: On" : "Shield: Off";
        _ie.Enabled = !_isPrivateWindow && !c.IsPrivate;
        _ie.ToolTipText = _ie.Enabled ? "Open this site in IE mode for the Hikvision plugin" : "IE mode isn't available for private tabs (MSHTML shares the normal Windows cookie store).";
        Text = c.Title + (_isPrivateWindow ? " - Lean Browser (Private)" : " - Lean Browser");
        UpdateLive();
    }

    void UpdateLive()
    {
        if (Current is CefTab t)
        {
            var a = t.AutoRefresh;
            _autoRefresh.Text = a.Running ? $"\u21bb {(int)a.Remaining.TotalMinutes}:{a.Remaining.Seconds:00}" + (a.Problem ? " !" : "") : "Auto refresh";
            _blocked.Text = AppState.Sites.IsBlockingEnabled(t.Url) ? $"Blocked on this page: {t.BlockedCount}" : "Shield off for this site";
            _status.Text = a.Running ? "Auto refresh: " + a.Status : (t.IsPrivate ? "Private tab: no history, cookies or storage are kept after the last private tab closes." : AdBlock.Status);
        }
        else if (Current is IeTab) { _autoRefresh.Text = "Auto refresh"; _blocked.Text = ""; _status.Text = "IE mode (MSHTML) for the CCTV viewer. No ad blocking or other features run here."; }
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
            item.Click += (_, _) => { AppState.SearchEngine = id; BuildEngineMenu(); };
            _engine.DropDownItems.Add(item);
        }
        _engine.DropDownItems.Add(new ToolStripSeparator());
        var img = new ToolStripMenuItem("Images mode (searches go to image search)") { Checked = AppState.ImagesMode };
        img.Click += (_, _) => { AppState.ImagesMode = !AppState.ImagesMode; BuildEngineMenu(); };
        _engine.DropDownItems.Add(img);
        _engine.DropDownItems.Add(new ToolStripMenuItem("No search suggestions are fetched from any engine.") { Enabled = false });
        _engine.Text = SearchEngines.Get(AppState.SearchEngine).Name + (AppState.ImagesMode ? " Images" : "");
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
        var tm = new ToolStripMenuItem("Totalmobile features (Auto Refresh, Job Alert, Total Filters)") { Checked = AppState.TotalmobileFeatures };
        tm.Click += (_, _) => { AppState.TotalmobileFeatures = !AppState.TotalmobileFeatures; BuildMainMenu(); MessageBox.Show(this, "Takes effect on the next page load.", "Lean Browser"); };
        _menu.DropDownItems.Add(tm);
        Add(_menu, "Open data folder", () => System.Diagnostics.Process.Start("explorer.exe", AppPaths.Root));
        Add(_menu, "About", () => MessageBox.Show(this, "Lean Browser 0.3.0 by StandingInRed Studios.\nEngine: Chromium " + CefSharp.Cef.ChromiumVersion + " (CEF " + CefSharp.Cef.CefVersion + ") via CefSharp.\nNo telemetry, no crash reporter, no Google sign-in or sync.\nAd blocking: " + AdBlock.Status, "About"));
    }

    static void Add(ToolStripDropDownItem m, string text, Action a) { var i = new ToolStripMenuItem(text); i.Click += (_, _) => a(); m.DropDownItems.Add(i); }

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
        // drop the tab's document-start ad-block scripts first, so a page with the Shield off really loads without them
        t.ResetAdScriptsAsync().ContinueWith(_ => t.UI(t.Reload));
    }

    void BuildShieldMenu()
    {
        _shield.DropDownItems.Clear();
        _shield.DropDownItems.Add(new ToolStripMenuItem(AdBlock.Status) { Enabled = false });
        Add(_shield, "Update filter lists now", () => AdBlock.StartBackgroundUpdate(force: true));
        if (Current is CefTab t) Add(_shield, (AppState.Sites.IsBlockingEnabled(t.Url) ? "Turn blocking off for " : "Turn blocking on for ") + SiteRules.KeyFor(t.Url), ToggleShield);
    }

    void ShowAutoRefresh(CefTab t)
    {
        if (!t.AutoRefresh.Running) t.AutoRefresh.LoadSiteOptions(looksLikeTotalmobile: t.Url.IndexOf("totalmobile", StringComparison.OrdinalIgnoreCase) >= 0 || t.Url.IndexOf(".aspx", StringComparison.OrdinalIgnoreCase) >= 0);
        new AutoRefreshForm(t).Show(this);
    }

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
        if (presets.Count == 0) _filters.DropDownItems.Add(new ToolStripMenuItem("Open the Totalmobile orders screen first") { Enabled = false });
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
        });
        Add(_filters, "Delete saved presets...", () =>
        {
            if (MessageBox.Show(this, "Delete all your saved presets? Built-in presets stay.", "Total Filters", MessageBoxButtons.YesNo) == DialogResult.Yes)
            { AppState.Settings.Set("tf.user", "[]"); AppState.SaveSettings(); }
        });
        _filters.DropDownItems.Add(new ToolStripMenuItem("Only clicks filter controls, never booking/allocation/release.") { Enabled = false });
    }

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
                if (!url.StartsWith("http")) { MessageBox.Show(this, "Type the camera's address first (for example http://192.168.1.64).", "IE mode"); return; }
                AppState.Sites.SetIeMode(url, true); AppState.SaveSites();
                var ask = MessageBox.Show(this, "Also add " + SiteRules.KeyFor(url) + " to Trusted Sites and allow ActiveX in that zone (your Windows account only)? The Hikvision plugin needs this.",
                    "IE mode", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (ask == DialogResult.Yes) MessageBox.Show(this, IeSetup.SetupSite(url), "IE mode");
                ReplaceCurrent(url, ie: true);
            });
        }
        else
        {
            Add(_ie, "Set up Trusted Sites + ActiveX for this site", () => MessageBox.Show(this, IeSetup.SetupSite(url), "IE mode"));
            Add(_ie, "Plugin won't load? Open in Edge (IE mode fallback)", () => MessageBox.Show(this, IeSetup.OpenInEdge(url), "IE mode"));
            Add(_ie, "Stop using IE mode for this site", () => { AppState.Sites.SetIeMode(url, false); AppState.SaveSites(); ReplaceCurrent(url, ie: false); });
        }
        _ie.DropDownItems.Add(new ToolStripSeparator());
        foreach (var kv in AppState.Sites.All.Where(k => k.Value.IeMode))
        {
            var host = kv.Key;
            Add(_ie, "Open " + host, () => OpenTab("http://" + host + "/", forceIe: true));
        }
    }

    void ReplaceCurrent(string url, bool ie)
    {
        var old = _tabs.SelectedTab;
        OpenTab(url, forceIe: ie);
        if (old != null) { _tabs.TabPages.Remove(old); (old.Tag as IBrowserTab)?.Close(); old.Dispose(); }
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
