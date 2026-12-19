using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>History manager: search, open, delete individual entries, delete all entries for a domain, or clear all.</summary>
sealed class HistoryForm : Form
{
    readonly TextBox _search = new() { Dock = DockStyle.Fill };
    readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, HideSelection = false };
    readonly Button _openBtn = new() { Text = "Open", AutoSize = true };
    readonly Button _delBtn = new() { Text = "Delete selected", AutoSize = true };
    readonly Button _delDomainBtn = new() { Text = "Delete domain...", AutoSize = true };
    readonly Button _clearBtn = new() { Text = "Clear all history", AutoSize = true };
    readonly Label _countLbl = new() { AutoSize = true, Margin = new Padding(8, 7, 0, 0) };
    readonly Action<string> _openUrl;
    readonly Action _onChanged;

    public HistoryForm(Action<string> openUrl, Action onChanged)
    {
        _openUrl = openUrl;
        _onChanged = onChanged;
        Text = "History";
        Width = 820; Height = 540; StartPosition = FormStartPosition.CenterParent;
        try { Icon = AppIcon.Get(); } catch { }

        _list.Columns.Add("Title", 280);
        _list.Columns.Add("Domain", 150);
        _list.Columns.Add("Address", 240);
        _list.Columns.Add("Visited", 115);

        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 36, ColumnCount = 2, Padding = new Padding(8, 6, 8, 4) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.Controls.Add(new Label { Text = "Search:", AutoSize = true, Margin = new Padding(0, 5, 6, 0) }, 0, 0);
        top.Controls.Add(_search, 1, 0);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8, 6, 8, 6), WrapContents = false };
        bottom.Controls.AddRange(new Control[] { _openBtn, _delBtn, _delDomainBtn, _clearBtn, _countLbl });

        Controls.Add(_list);
        Controls.Add(top);
        Controls.Add(bottom);

        _search.TextChanged += (_, _) => Populate();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) => OpenSelected();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) DeleteSelected(); else if (e.KeyCode == Keys.Enter) OpenSelected(); };

        var ctx = new ContextMenuStrip();
        ctx.Items.Add("Open in new tab", null, (_, _) => OpenSelected());
        ctx.Items.Add("Delete entry", null, (_, _) => DeleteSelected());
        ctx.Items.Add("Delete all for this domain", null, (_, _) => DeleteSelectedDomain());
        _list.ContextMenuStrip = ctx;

        _openBtn.Click += (_, _) => OpenSelected();
        _delBtn.Click += (_, _) => DeleteSelected();
        _delDomainBtn.Click += (_, _) => DeleteSelectedDomain();
        _clearBtn.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Clear all browsing history and most-used visit counts?", "Clear history", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            AppState.History.Clear(); AppState.SaveHistory();
            AppState.Visits.Clear(); AppState.SaveVisits();
            Diag.Log("settings", "all history cleared from History dialog");
            _onChanged();
            Populate();
        };

        Load += (_, _) => { Theme.Register(this); Populate(); };
    }

    void Populate()
    {
        var q = (_search.Text ?? "").Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        int shown = 0;
        foreach (var e in AppState.History.Items)
        {
            var site = SiteKey.Of(e.Url);
            if (q.Length > 0 &&
                e.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                e.Url.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                site.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            var it = new ListViewItem(string.IsNullOrWhiteSpace(e.Title) ? site : e.Title) { Tag = e };
            it.SubItems.Add(site);
            it.SubItems.Add(e.Url);
            it.SubItems.Add(new DateTime(e.Ticks).ToString("yyyy-MM-dd HH:mm"));
            _list.Items.Add(it);
            if (++shown >= 1500) break;
        }
        _list.EndUpdate();
        _countLbl.Text = shown + " of " + AppState.History.Items.Count + " entries";
        UpdateButtons();
    }

    void UpdateButtons()
    {
        bool any = _list.SelectedItems.Count > 0;
        _openBtn.Enabled = any;
        _delBtn.Enabled = any;
        _delDomainBtn.Enabled = any;
        if (any && _list.SelectedItems[0].Tag is History.Entry e)
        {
            var d = SiteKey.Of(e.Url);
            _delDomainBtn.Text = d.Length > 0 ? "Delete all for " + d : "Delete domain...";
        }
        else _delDomainBtn.Text = "Delete domain...";
    }

    void OpenSelected()
    {
        if (_list.SelectedItems.Count == 0) return;
        if (_list.SelectedItems[0].Tag is History.Entry e) _openUrl(e.Url);
    }

    void DeleteSelected()
    {
        if (_list.SelectedItems.Count == 0) return;
        int n = 0;
        foreach (ListViewItem it in _list.SelectedItems)
            if (it.Tag is History.Entry e && AppState.History.RemoveUrl(e.Url)) n++;
        if (n > 0)
        {
            AppState.SaveHistory();
            Diag.Log("settings", "deleted " + n + " individual history entry/entries");
            _onChanged();
            Populate();
        }
    }

    void DeleteSelectedDomain()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not History.Entry e) return;
        var domain = SiteKey.Of(e.Url);
        if (string.IsNullOrEmpty(domain)) return;
        int n = AppState.History.RemoveDomain(domain);
        AppState.Visits.Remove(domain);
        AppState.SaveHistory();
        AppState.SaveVisits();
        Diag.Log("settings", "deleted " + n + " history entry/entries for domain " + domain);
        _onChanged();
        Populate();
    }
}
