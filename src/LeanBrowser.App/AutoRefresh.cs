using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>
/// Native Auto Refresh for one tab. The timer runs here (not in the page), so background tabs refresh on time.
/// Click modes ask the ported locate-refresh.js to click Totalmobile's Search / Refresh / picked button; that script
/// refuses Book Appt, Allocate, Release, Save Order and Assign controls, and C# double-checks the clicked label.
/// </summary>
sealed class AutoRefreshController
{
    readonly CefTab _tab;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    readonly Random _rng = new();
    DateTime _due;
    bool _busy;
    public AutoRefreshOptions Options = new();
    public bool Running { get; private set; }
    public string Status { get; private set; } = "Off";
    public bool Problem { get; private set; }
    public event EventHandler? Changed;

    public AutoRefreshController(CefTab tab) { _tab = tab; _timer.Tick += async (_, _) => await Tick(); }

    public string Site => SiteRules.KeyFor(_tab.Url);

    public void LoadSiteOptions(bool looksLikeOrdersScreen) => Options = AutoRefreshOptions.LoadFor(AppState.Settings, Site, looksLikeOrdersScreen);

    public void Start()
    {
        Options.SaveFor(AppState.Settings, Site); AppState.SaveSettings();
        Running = true; Problem = false; _due = DateTime.Now + Options.NextDelay(_rng);
        Diag.Log("autorefresh", "started on " + Site + ": mode " + Options.Mode + ", every " + Options.NextDelay(_rng).TotalSeconds.ToString("0") + " s (randomised), fallback reload " + Options.FallbackReload);
        Status = "Running"; _timer.Start(); Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Stop() { if (Running) Diag.Log("autorefresh", "stopped on " + Site + " (last status: " + Status + ")"); Running = false; _timer.Stop(); Status = "Off"; Problem = false; Changed?.Invoke(this, EventArgs.Empty); }

    public TimeSpan Remaining => Running ? (_due - DateTime.Now < TimeSpan.Zero ? TimeSpan.Zero : _due - DateTime.Now) : TimeSpan.Zero;

    public void Note(string text) { Status = text; Changed?.Invoke(this, EventArgs.Empty); }

    public void SetPicked(string descJson, string label)
    {
        Options.PickedButtonJson = descJson; Options.PickedLabel = label; Options.Mode = RefreshMode.ClickPicked;
        Options.SaveFor(AppState.Settings, Site); AppState.SaveSettings();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    async Task Tick()
    {
        if (!Running || _busy) return;
        if (DateTime.Now < _due) { Changed?.Invoke(this, EventArgs.Empty); return; }
        _due = DateTime.Now + Options.NextDelay(_rng);
        if (Options.OnlyWhenBackground && _tab.Owner.IsForegroundTab(_tab)) { Status = "Skipped: tab is in front"; Changed?.Invoke(this, EventArgs.Empty); return; }
        _busy = true;
        try { await RefreshOnce(); }
        catch (Exception ex) { Status = "Error: " + ex.Message; Problem = true; Diag.Log("autorefresh", Site + ": error " + ex.Message, DiagLevel.Error); }
        finally { _busy = false; Changed?.Invoke(this, EventArgs.Empty); }
    }

    public async Task RefreshOnce()
    {
        if (Options.Mode == RefreshMode.Reload) { _tab.Reload(); Status = "Reloaded at " + DateTime.Now.ToString("HH:mm:ss"); Problem = false; Diag.Log("autorefresh", Site + ": full page reload (reload mode chosen)"); return; }
        object picked = Options.PickedButtonJson.Length > 0 ? Json.Any(Options.PickedButtonJson) ?? "" : "";
        var answers = await _tab.Dispatch(new Dictionary<string, object>
        {
            ["type"] = "CLICK_REFRESH", ["mode"] = AutoRefreshOptions.ModeJs(Options.Mode), ["pickedButton"] = picked,
        });
        string reason = "not-found", name = Options.Mode == RefreshMode.ClickRefresh ? "Refresh" : Options.Mode == RefreshMode.ClickPicked ? Options.PickedLabel : "Search";
        foreach (var a in answers)
        {
            var d = Json.Obj(a);
            if (d == null) continue;
            if (d.TryGetValue("clicked", out var c) && c is bool b && b)
            {
                var n = d.TryGetValue("name", out var nn) ? nn?.ToString() ?? name : name;
                // Belt and braces: the page script already refuses these, but never report success for a forbidden label.
                if (ClickSafety.IsForbidden(n)) { Status = "Refused a booking control"; Problem = true; Stop(); return; }
                Status = "Clicked " + n + " at " + DateTime.Now.ToString("HH:mm:ss"); Problem = false; Diag.Log("autorefresh", Site + ": clicked " + n, DiagLevel.Ok); return;
            }
            if (d.TryGetValue("reason", out var r) && r is string rs && rs != "not-found") reason = rs;
        }
        if (reason == "typing") { Diag.Log("autorefresh", Site + ": skipped, user typing in a search box"); Status = "Skipped: you're typing in a search box"; _due = DateTime.Now.AddSeconds(3); return; }
        if (reason == "unsafe") { Diag.Log("autorefresh", Site + ": refused, the target is a booking/allocation control", DiagLevel.Warn); Status = "Refused: that's a booking/allocation control"; Problem = true; return; }
        if (Options.FallbackReload) { _tab.Reload(); Status = "! " + name + " not found, reloaded instead"; Problem = true; Diag.Log("autorefresh", Site + ": " + name + " button not found (" + reason + "), fell back to a full page reload", DiagLevel.Warn); return; }
        Status = "! " + name + " button not found"; Problem = true;
        Diag.Log("autorefresh", Site + ": " + name + " button not found (" + reason + "), no reload (fallback off)", DiagLevel.Warn);
    }
}

/// <summary>Auto Refresh settings for the current tab. Non-modal so "Pick button" can be used on the page.</summary>
sealed class AutoRefreshForm : Form
{
    readonly CefTab _tab;
    readonly ComboBox _interval = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    readonly NumericUpDown _custom = new() { Minimum = 1, Maximum = 86400, Value = 30, Width = 80 };
    readonly RadioButton _search = new() { Text = "Click the Search button (keeps this tab's filters)", AutoSize = true };
    readonly RadioButton _refresh = new() { Text = "Click the Refresh button", AutoSize = true };
    readonly RadioButton _picked = new() { Text = "Click a button I pick", AutoSize = true };
    readonly RadioButton _reload = new() { Text = "Reload the page (may pick up filters from another window)", AutoSize = true };
    readonly NumericUpDown _jitter = new() { Minimum = 0, Maximum = 50, Width = 60 };
    readonly CheckBox _bgOnly = new() { Text = "Only refresh while this tab is in the background", AutoSize = true };
    readonly CheckBox _fallback = new() { Text = "If the button can't be found, reload the page instead", AutoSize = true };
#if !STANDARD
    readonly CheckBox _apptLink = new() { Text = "When I click Book Appt, open it in a new window", AutoSize = true };
#endif
    readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(460, 0) };
    readonly Button _start = new() { Text = "Start", AutoSize = true };
    readonly Button _stop = new() { Text = "Stop", AutoSize = true };
    readonly Button _pick = new() { Text = "Pick button on the page", AutoSize = true };
    readonly Button _diag = new() { Text = "Copy diagnostics", AutoSize = true };

    public AutoRefreshForm(CefTab tab)
    {
        Load += (_, _) => Theme.Register(this);
        _tab = tab;
        Text = "Auto Refresh - " + SiteRules.KeyFor(tab.Url);
        FormBorderStyle = FormBorderStyle.FixedToolWindow; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; Padding = new Padding(10);

        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        foreach (var (l, s) in AutoRefreshOptions.Presets) _interval.Items.Add(l);
        _interval.Items.Add("Custom (seconds)");
        flow.Controls.Add(Row(new Label { Text = "Every", AutoSize = true, Anchor = AnchorStyles.Left }, _interval, _custom));
        flow.Controls.Add(new Label { Text = "How to refresh:", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
        flow.Controls.AddRange(new Control[] { _search, _refresh, Row(_picked, _pick), _reload });
        flow.Controls.Add(Row(new Label { Text = "Random jitter +/- %", AutoSize = true, Anchor = AnchorStyles.Left }, _jitter));
        flow.Controls.AddRange(new Control[] { _bgOnly, _fallback
#if !STANDARD
            , _apptLink
#endif
        });
        flow.Controls.Add(new Label { Text = "Never clicks " +
#if STANDARD
            "booking, allocation or release controls.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 6, 3, 3) });
#else
            "Book Appt, Allocate, Release, Save Order or Assign.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 6, 3, 3) });
#endif
        flow.Controls.Add(_status);
        flow.Controls.Add(Row(_start, _stop, _diag));
        Controls.Add(flow);

        var o = tab.AutoRefresh.Options;
        int idx = Array.FindIndex(AutoRefreshOptions.Presets, p => p.Sec == o.IntervalSec);
        _interval.SelectedIndex = idx >= 0 ? idx : AutoRefreshOptions.Presets.Length;
        _custom.Value = Math.Max(1, Math.Min(86400, o.IntervalSec));
        _custom.Enabled = idx < 0;
        _interval.SelectedIndexChanged += (_, _) => _custom.Enabled = _interval.SelectedIndex == AutoRefreshOptions.Presets.Length;
        (o.Mode switch { RefreshMode.ClickRefresh => _refresh, RefreshMode.ClickPicked => _picked, RefreshMode.Reload => _reload, _ => _search }).Checked = true;
        _picked.Text = o.PickedLabel.Length > 0 ? "Click my picked button: " + o.PickedLabel : "Click a button I pick";
        _picked.Enabled = o.PickedButtonJson.Length > 0;
        _jitter.Value = Math.Max(0, Math.Min(50, o.JitterPct));
        _bgOnly.Checked = o.OnlyWhenBackground; _fallback.Checked = o.FallbackReload;
#if !STANDARD
        _apptLink.Checked = AppState.ApptLinkNewWindow;
#endif

        _start.Click += (_, _) => { Apply(); _tab.AutoRefresh.Start(); UpdateStatus(); };
        _stop.Click += (_, _) => { _tab.AutoRefresh.Stop(); UpdateStatus(); };
        _pick.Click += async (_, _) => { _status.Text = "Click the button on the page that refreshes the list (Esc cancels)."; await _tab.Dispatch(new { type = "START_PICK" }); };
        _diag.Click += (_, _) =>
        {
            var text = "Lean Browser Auto Refresh diagnostics\nSite: " + SiteRules.KeyFor(_tab.Url) + "\nStatus: " + _tab.AutoRefresh.Status +
                       "\nMode: " + _tab.AutoRefresh.Options.Mode + "\nPicked: " + _tab.AutoRefresh.Options.PickedButtonJson
#if STANDARD
                       + ""
#else
                       + "\nLast Book Appt diagnostic: " + _tab.LastApptLinkDiag
#endif
            ;
            try { Clipboard.SetText(text); _status.Text = "Diagnostics copied (order numbers etc. are redacted by the page script)."; } catch { }
        };
#if !STANDARD
        _apptLink.CheckedChanged += (_, _) =>
        {
            AppState.ApptLinkNewWindow = _apptLink.Checked;
            var js = "window.__lb && window.__lb.storageChanged({apptLinkNewWindow:{newValue:" + (_apptLink.Checked ? "true" : "false") + "}});";
            foreach (var t in AppState.AllCefTabs()) t.RunInAllFrames(js);
        };
#endif
        _tab.PickFinished += OnPicked;
        _tab.AutoRefresh.Changed += OnChanged;
        FormClosed += (_, _) => { _tab.PickFinished -= OnPicked; _tab.AutoRefresh.Changed -= OnChanged; };
        UpdateStatus();
    }

    void OnPicked(object? s, string text) => BeginInvoke(new Action(() =>
    {
        _status.Text = text;
        var o = _tab.AutoRefresh.Options;
        _picked.Enabled = o.PickedButtonJson.Length > 0;
        if (o.PickedLabel.Length > 0) { _picked.Text = "Click my picked button: " + o.PickedLabel; _picked.Checked = o.Mode == RefreshMode.ClickPicked; }
    }));
    void OnChanged(object? s, EventArgs e) { if (!IsDisposed) UpdateStatus(); }

    void Apply()
    {
        var o = _tab.AutoRefresh.Options;
        o.IntervalSec = _interval.SelectedIndex < AutoRefreshOptions.Presets.Length ? AutoRefreshOptions.Presets[_interval.SelectedIndex].Sec : (int)_custom.Value;
        o.Mode = _refresh.Checked ? RefreshMode.ClickRefresh : _picked.Checked ? RefreshMode.ClickPicked : _reload.Checked ? RefreshMode.Reload : RefreshMode.ClickSearch;
        o.JitterPct = (int)_jitter.Value; o.OnlyWhenBackground = _bgOnly.Checked; o.FallbackReload = _fallback.Checked;
    }

    void UpdateStatus()
    {
        var a = _tab.AutoRefresh;
        _start.Enabled = !a.Running; _stop.Enabled = a.Running;
        if (!_status.Text.StartsWith("Click the button") && !_status.Text.StartsWith("Picked") && !_status.Text.StartsWith("Diagnostics"))
            _status.Text = a.Running ? $"{a.Status}. Next in {(int)a.Remaining.TotalSeconds} s." : a.Status;
    }

    static FlowLayoutPanel Row(params Control[] cs)
    {
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        p.Controls.AddRange(cs);
        return p;
    }
}
