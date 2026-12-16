namespace LeanBrowser.App;

/// <summary>Find in page (Ctrl+F): a bar under the header with the search box, "match n of m", previous/next and close.
/// Enter = next, Shift+Enter = previous, Esc closes. Themed; nothing animates.</summary>
sealed class FindBar : Panel
{
    readonly TextBox _box = new() { Width = 260 };
    readonly Label _count = new() { AutoSize = false, Width = 120, TextAlign = ContentAlignment.MiddleLeft, Text = "" };
    readonly CheckBox _case = new() { Text = "Match case", AutoSize = true };
    readonly Button _prev = new() { Text = "\u25b2", Width = 30, FlatStyle = FlatStyle.Flat };
    readonly Button _next = new() { Text = "\u25bc", Width = 30, FlatStyle = FlatStyle.Flat };
    readonly Button _close = new() { Text = "\u00d7", Width = 30, FlatStyle = FlatStyle.Flat };

    /// <summary>text, forward, matchCase, findNext (false = new search).</summary>
    public event Action<string, bool, bool, bool>? Search;
    public event Action? CloseRequested;
    string _last = "";

    public FindBar()
    {
        Dock = DockStyle.Top; Visible = false; Padding = new Padding(6, 3, 6, 3);
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, WrapContents = false, Padding = Padding.Empty, Margin = Padding.Empty };
        var lbl = new Label { Text = "Find in page:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) };
        _box.Margin = new Padding(0, 2, 4, 0); _count.Margin = new Padding(4, 2, 4, 0); _count.Height = _box.Height;
        _case.Margin = new Padding(4, 4, 4, 0);
        foreach (var b in new[] { _prev, _next, _close }) { b.Height = _box.Height + 2; b.Margin = new Padding(0, 1, 2, 0); b.FlatAppearance.BorderSize = 1; b.TabStop = false; }
        new ToolTip().SetToolTip(_prev, "Previous match (Shift+Enter)");
        new ToolTip().SetToolTip(_next, "Next match (Enter)");
        new ToolTip().SetToolTip(_close, "Close (Esc)");
        flow.Controls.AddRange(new Control[] { lbl, _box, _prev, _next, _count, _case, _close });
        Controls.Add(flow);
        Height = _box.Height + 12;
        _box.TextChanged += (_, _) => Run(true, false);
        _box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Run(!e.Shift, true); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseRequested?.Invoke(); }
        };
        _prev.Click += (_, _) => Run(false, true);
        _next.Click += (_, _) => Run(true, true);
        _case.CheckedChanged += (_, _) => Run(true, false);
        _close.Click += (_, _) => CloseRequested?.Invoke();
    }

    void Run(bool forward, bool next)
    {
        var t = _box.Text;
        if (t.Length == 0) { _count.Text = ""; Search?.Invoke("", true, false, false); _last = ""; return; }
        Search?.Invoke(t, forward, _case.Checked, next && t == _last);
        _last = t;
    }

    public string Text2 => _box.Text;
    public void Open(string? seed = null)
    {
        Visible = true;
        if (!string.IsNullOrEmpty(seed)) _box.Text = seed;
        _box.Focus(); _box.SelectAll();
        if (_box.Text.Length > 0) Run(true, false);
    }

    public void ShowResult(int count, int active)
    {
        _count.Text = _box.Text.Length == 0 ? "" : count == 0 ? "No matches" : active + " of " + count;
        _count.ForeColor = count == 0 && _box.Text.Length > 0 ? Color.FromArgb(220, 80, 70) : Theme.Current.Text;
    }

    public void ShowUnavailable(string why) { _count.Text = why; }

    public void ApplyTheme()
    {
        var p = Theme.Current;
        BackColor = p.Panel; ForeColor = p.Text;
        foreach (Control c in Controls[0].Controls)
        {
            c.ForeColor = p.Text;
            if (c is Button b) { b.BackColor = p.Button; b.FlatAppearance.BorderColor = p.ButtonBorder; }
            if (c is TextBox tb) { tb.BackColor = p.Input; tb.ForeColor = p.InputText; }
        }
    }
}
