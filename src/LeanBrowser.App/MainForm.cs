using LeanBrowser.Core;

namespace LeanBrowser.App;

sealed class MainForm : Form
{
    const string Home = "https://duckduckgo.com/";
    readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    readonly ToolStrip _bar = new() { GripStyle = ToolStripGripStyle.Hidden, Stretch = true };
    readonly ToolStripTextBox _address = new() { AutoSize = false, Width = 600 };
    readonly ToolStripButton _shield = new("Shield: On") { CheckOnClick = false, ToolTipText = "Ad blocking for this site" };
    readonly ToolStripButton _ie = new("IE mode") { ToolTipText = "Open this site in IE mode (for ActiveX, e.g. CCTV)" };
    readonly ToolStripButton _star = new("\u2606") { ToolTipText = "Bookmark this page" };
    readonly ToolStripDropDownButton _bookmarksMenu = new("Bookmarks");
    readonly ToolStripDropDownButton _vpn = new("VPN: off") { ToolTipText = "Switch VPN profile (hands off to the provider's client)" };
    readonly SiteRules _rules = SiteRules.Parse(AppPaths.ReadText(AppPaths.SiteRules));
    readonly Bookmarks _bookmarks = Bookmarks.Parse(AppPaths.ReadText(AppPaths.Bookmarks));
    readonly IRequestFilter _filter = new HostListFilter();

    public MainForm(string? startUrl)
    {
        Text = "Lean Browser";
        Width = 1280; Height = 860;
        StartPosition = FormStartPosition.CenterScreen;

        _bar.Items.AddRange(new ToolStripItem[]
        {
            Btn("\u2190", "Back", () => Current?.GoBack()),
            Btn("\u2192", "Forward", () => Current?.GoForward()),
            Btn("\u21bb", "Reload", () => Current?.Reload()),
            Btn("+", "New tab", () => OpenTab(Home)),
            _address, _star, _shield, _ie, _bookmarksMenu, _vpn,
        });
        _address.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(_address.Text); } };
        _shield.Click += (_, _) => { if (Current != null) { _rules.ToggleBlocking(Current.Url); SaveRules(); Current.Reload(); UpdateChrome(); } };
        _ie.Click += (_, _) => ToggleIeMode();
        _star.Click += (_, _) => { if (Current != null) { if (!_bookmarks.Add(Current.Title, Current.Url)) _bookmarks.Remove(Current.Url); SaveBookmarks(); UpdateChrome(); } };
        _vpn.DropDownItems.Add("(VPN profiles: phase 2)").Enabled = false;
        _tabs.SelectedIndexChanged += (_, _) => UpdateChrome();
        _tabs.MouseUp += (_, e) => { if (e.Button == MouseButtons.Middle) CloseTabAt(e.Location); };
        Resize += (_, _) => FitAddress();

        Controls.Add(_tabs);
        Controls.Add(_bar);
        RebuildBookmarksMenu();
        OpenTab(startUrl ?? Home);
        FitAddress();
    }

    static ToolStripButton Btn(string text, string tip, Action a) { var b = new ToolStripButton(text) { ToolTipText = tip }; b.Click += (_, _) => a(); return b; }

    IBrowserTab? Current => _tabs.SelectedTab?.Tag as IBrowserTab;

    void OpenTab(string url, bool? forceIe = null)
    {
        bool ie = forceIe ?? _rules.IsIeMode(url);
        IBrowserTab tab;
        if (ie) { tab = new IeTab(); tab.Navigate(url); }
        else { var w = new WebViewTab(_rules, _filter, url); w.NewTabRequested += (_, u) => BeginInvoke(new Action(() => OpenTab(u))); tab = w; }
        var page = new TabPage("New tab") { Tag = tab };
        page.Controls.Add(tab.View);
        tab.StateChanged += (_, _) => { page.Text = Short((tab.IsIeMode ? "[IE] " : "") + tab.Title); if (tab == Current) UpdateChrome(); };
        _tabs.TabPages.Add(page);
        _tabs.SelectedTab = page;
    }

    void Go(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return;
        string url = t.Contains("://") ? t
            : (t.Contains('.') && !t.Contains(' ')) ? "https://" + t
            : "https://duckduckgo.com/?q=" + Uri.EscapeDataString(t);
        // A site marked IE mode must open in an IE tab (and the reverse), so swap tab type if needed.
        if (Current == null || Current.IsIeMode != _rules.IsIeMode(url)) OpenTab(url);
        else Current.Navigate(url);
    }

    void ToggleIeMode()
    {
        if (Current == null) return;
        var url = Current.Url;
        _rules.SetIeMode(url, !Current.IsIeMode);
        SaveRules();
        var old = _tabs.SelectedTab;
        OpenTab(url, !Current.IsIeMode);
        if (old != null) { _tabs.TabPages.Remove(old); old.Dispose(); }
    }

    void CloseTabAt(Point p)
    {
        for (int i = 0; i < _tabs.TabCount; i++)
            if (_tabs.GetTabRect(i).Contains(p)) { var tp = _tabs.TabPages[i]; _tabs.TabPages.Remove(tp); tp.Dispose(); break; }
        if (_tabs.TabCount == 0) OpenTab(Home);
    }

    void UpdateChrome()
    {
        var c = Current;
        if (c == null) return;
        if (!_address.Focused) _address.Text = c.Url;
        bool on = _rules.IsBlockingEnabled(c.Url);
        _shield.Text = c.IsIeMode ? "Shield: n/a" : on ? "Shield: On" : "Shield: Off";
        _shield.Enabled = !c.IsIeMode;
        _ie.Checked = c.IsIeMode;
        _star.Text = _bookmarks.Contains(c.Url) ? "\u2605" : "\u2606";
        Text = c.Title + " - Lean Browser";
    }

    void RebuildBookmarksMenu()
    {
        _bookmarksMenu.DropDownItems.Clear();
        if (_bookmarks.Items.Count == 0) _bookmarksMenu.DropDownItems.Add("(none yet: press \u2606)").Enabled = false;
        foreach (var b in _bookmarks.Items) { var u = b.Url; _bookmarksMenu.DropDownItems.Add(Short(b.Title), null, (_, _) => Go(u)); }
    }

    void FitAddress()
    {
        int used = 0;
        foreach (ToolStripItem i in _bar.Items) if (i != _address) used += i.Width + i.Margin.Horizontal;
        _address.Width = Math.Max(200, _bar.ClientSize.Width - used - 24);
    }

    void SaveRules() => File.WriteAllText(AppPaths.SiteRules, _rules.Serialize());
    void SaveBookmarks() { File.WriteAllText(AppPaths.Bookmarks, _bookmarks.Serialize()); RebuildBookmarksMenu(); }
    static string Short(string s) => s.Length > 28 ? s.Substring(0, 27) + "\u2026" : s;
}
