using System.Diagnostics;

namespace LeanBrowser.App;

/// <summary>Diagnostics window (☰ Menu > Diagnostics): per-feature status, recent events, Open log folder, Export diagnostics.
/// Resizable; everything is laid out with docking/anchoring so nothing is clipped, and its dropdowns stay inside it.</summary>
sealed class DiagnosticsForm : Form
{
    readonly ListView _status = new() { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill, HideSelection = false };
    readonly ListView _events = new() { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill };
    readonly ComboBox _area = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    readonly Label _note = new() { AutoSize = true, ForeColor = Color.DimGray, Text = "Everything stays on this PC: Lean Browser sends no telemetry. Exports are redacted." };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    readonly ListView _procs = new() { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Dock = DockStyle.Fill };
    readonly Label _procLabel = new() { Dock = DockStyle.Top, AutoSize = false, Height = 24, Padding = new Padding(8, 4, 8, 0), Text = "Processes (main and helpers)" };
    readonly Dictionary<int, (TimeSpan cpu, DateTime at)> _lastCpu = new();
    int _lastCount = -1;
    string _lastTop = "";

    public DiagnosticsForm(bool exportNow = false)
    {
        Load += (_, _) => Theme.Register(this);
        Text = "Lean Browser " + Diag.VersionLabel + " - Diagnostics";
        try { Icon = AppIcon.Get(); } catch { }
        Width = 1000; Height = 680; MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = true;

        _status.Columns.Add("Feature", 130); _status.Columns.Add("Status", 80); _status.Columns.Add("Last event", 740);
        _events.Columns.Add("Time", 160); _events.Columns.Add("Area", 100); _events.Columns.Add("Level", 70); _events.Columns.Add("Event", 640);
        _procs.Columns.Add("Process", 230); _procs.Columns.Add("PID", 70); _procs.Columns.Add("CPU %", 70); _procs.Columns.Add("Memory (MB)", 100); _procs.Columns.Add("Started", 90);
        _area.Items.Add("All areas"); _area.Items.AddRange(DiagStatus.Areas); _area.SelectedIndex = 0;
        _area.SelectedIndexChanged += (_, _) => Refresh(force: true);

        var top = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 30, Padding = new Padding(8, 8, 8, 0), Text = "Feature status (worst warning or error in the last 30 minutes, and the last event)" };
        var statusHost = new Panel { Dock = DockStyle.Top, Height = 250, Padding = new Padding(8, 0, 8, 4) };
        statusHost.Controls.Add(_status);
        var procHost = new Panel { Dock = DockStyle.Top, Height = 120, Padding = new Padding(8, 0, 8, 4) };
        procHost.Controls.Add(_procs);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(6, 2, 6, 2) };
        var open = Btn("Open log folder", () => { try { ProcessGroup.OpenOutsideJob("explorer.exe", AppPaths.Root); Diag.Log("menus", "log folder opened"); } catch (Exception ex) { Diag.Log("menus", "couldn't open the log folder: " + ex.Message, DiagLevel.Warn); } });
        var export = Btn("Export diagnostics", Export);
        var copy = Btn("Copy summary", () => { try { Clipboard.SetText(Redact.Text(Diag.Status.Summary(DateTime.Now))); _note.Text = "Summary copied (redacted)."; } catch { } });
        bar.Controls.Add(new Label { Text = "Show:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        bar.Controls.Add(_area); bar.Controls.Add(open); bar.Controls.Add(export); bar.Controls.Add(copy); bar.Controls.Add(_note);
        _note.Margin = new Padding(8, 8, 3, 3);

        var eventsHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 8) };
        eventsHost.Controls.Add(_events);

        Controls.Add(eventsHost); Controls.Add(bar); Controls.Add(procHost); Controls.Add(_procLabel); Controls.Add(statusHost); Controls.Add(top);
        Height = 800;
        Resize += (_, _) => FitColumns();
        Shown += (_, _) => { FitColumns(); Refresh(force: true); if (exportNow) BeginInvoke(new Action(Export)); };
        _timer.Tick += (_, _) => Refresh(force: false);
        _timer.Start();
        FormClosed += (_, _) => _timer.Stop();
    }

    static Button Btn(string text, Action a) { var b = new Button { Text = text, AutoSize = true }; b.Click += (_, _) => a(); return b; }

    void FitColumns()
    {
        if (_status.Columns.Count < 3) return;
        _status.Columns[2].Width = Math.Max(200, _status.ClientSize.Width - _status.Columns[0].Width - _status.Columns[1].Width - 4);
        _events.Columns[3].Width = Math.Max(200, _events.ClientSize.Width - _events.Columns[0].Width - _events.Columns[1].Width - _events.Columns[2].Width - 4);
    }

    void Refresh(bool force)
    {
        var now = DateTime.Now;
        RefreshProcesses(now);
        _status.BeginUpdate();
        var rows = DiagStatus.Areas.Select(a => (a, s: Diag.Status.For(a, now))).ToList();
        if (_status.Items.Count != rows.Count) { _status.Items.Clear(); foreach (var _ in rows) _status.Items.Add(new ListViewItem(new[] { "", "", "" })); }
        for (int i = 0; i < rows.Count; i++)
        {
            var it = _status.Items[i]; var (lv, last) = rows[i].s;
            Set(it, 0, rows[i].a); Set(it, 1, DiagStatus.LevelText(lv)); Set(it, 2, last);
            var c = lv == DiagLevel.Error ? Theme.Current.Dark ? Color.FromArgb(255, 120, 110) : Color.Firebrick : lv == DiagLevel.Warn ? Theme.Current.Header : Theme.Current.Text;
            if (it.ForeColor != c) it.ForeColor = c;
        }
        _status.EndUpdate();

        var area = _area.SelectedIndex <= 0 ? null : (string)_area.SelectedItem!;
        var ev = Diag.Status.Recent(500).Where(e => area == null || e.Area == area).ToList();
        var top = ev.Count > 0 ? ev[0].Line : "";
        if (!force && ev.Count == _lastCount && top == _lastTop) return; // steady: no repaint unless something changed
        _lastCount = ev.Count; _lastTop = top;
        _events.BeginUpdate();
        _events.Items.Clear();
        foreach (var e in ev)
        {
            var it = new ListViewItem(new[] { e.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"), e.Area, e.Level == DiagLevel.Info ? "" : DiagStatus.LevelText(e.Level), e.Message });
            if (e.Level == DiagLevel.Error) it.ForeColor = Theme.Current.Dark ? Color.FromArgb(255, 120, 110) : Color.Firebrick; else if (e.Level == DiagLevel.Warn) it.ForeColor = Theme.Current.Header; else it.ForeColor = Theme.Current.Text;
            _events.Items.Add(it);
        }
        _events.EndUpdate();
    }

    void RefreshProcesses(DateTime now)
    {
        var rows = new List<string[]>();
        double totalCpu = 0, totalMb = 0;
        int me = System.Diagnostics.Process.GetCurrentProcess().Id;
        var seen = new HashSet<int>();
        foreach (var pr in System.Diagnostics.Process.GetProcessesByName("LeanBrowser"))
        {
            try
            {
                var cpu = pr.TotalProcessorTime;
                double pct = 0;
                if (_lastCpu.TryGetValue(pr.Id, out var prev) && now > prev.at)
                    pct = (cpu - prev.cpu).TotalMilliseconds / (now - prev.at).TotalMilliseconds / Environment.ProcessorCount * 100.0;
                _lastCpu[pr.Id] = (cpu, now);
                seen.Add(pr.Id);
                double mb = pr.WorkingSet64 / 1048576.0;
                string started = ""; try { started = pr.StartTime.ToString("HH:mm:ss"); } catch { }
                rows.Add(new[] { pr.Id == me ? (Program.DiagnosticsOnly ? "Lean Browser (Diagnostics only)" : "Lean Browser (main)") : "Lean Browser helper (page, GPU or utility)", pr.Id.ToString(), pct.ToString("0.0"), mb.ToString("0"), started });
                totalCpu += pct; totalMb += mb;
            }
            catch { }
            finally { pr.Dispose(); }
        }
        foreach (var id in _lastCpu.Keys.Where(k => !seen.Contains(k)).ToList()) _lastCpu.Remove(id);
        rows = rows.OrderBy(r => r[0].Contains("main") || r[0].Contains("only") ? 0 : 1).ThenBy(r => int.Parse(r[1])).ToList();
        rows.Add(new[] { "Total (" + (rows.Count) + ")", "", totalCpu.ToString("0.0"), totalMb.ToString("0"), "" });
        _procs.BeginUpdate();
        if (_procs.Items.Count != rows.Count) { _procs.Items.Clear(); foreach (var _ in rows) _procs.Items.Add(new ListViewItem(new[] { "", "", "", "", "" })); }
        for (int i = 0; i < rows.Count; i++) for (int j = 0; j < 5; j++) Set(_procs.Items[i], j, rows[i][j]);
        _procs.EndUpdate();
        int job = ProcessGroup.ProcessCount();
        var label = "Processes (main and helpers). Job object: " + ProcessGroup.Status + (job >= 0 ? "; " + Math.Max(0, job - 1) + " helper(s) in the job" : "");
        if (_procLabel.Text != label) _procLabel.Text = label;
    }

    static void Set(ListViewItem it, int i, string text) { if (it.SubItems[i].Text != text) it.SubItems[i].Text = text; }

    void Export()
    {
        try
        {
            var p = Diag.Export();
            _note.Text = "Exported: " + p;
            try { ProcessGroup.OpenOutsideJob("explorer.exe", "/select,\"" + p + "\""); } catch { }
        }
        catch (Exception ex) { Diag.Log("menus", "diagnostics export failed: " + ex.Message, DiagLevel.Error); _note.Text = "Export failed: " + ex.Message; }
        Refresh(force: true);
    }
}
