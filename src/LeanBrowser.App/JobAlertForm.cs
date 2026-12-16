using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Job Alert panel: active emergencies, done list, sound, notifications and ntfy phone alerts.</summary>
sealed class JobAlertForm : Form
{
    readonly ListView _active = new() { View = View.Details, FullRowSelect = true, Width = 600, Height = 150, HideSelection = false };
    readonly ListBox _done = new() { Width = 600, Height = 70 };
    readonly CheckBox _mute = new() { Text = "Mute all", AutoSize = true };
    readonly CheckBox _desktop = new() { Text = "Windows notifications", AutoSize = true };
    readonly NumericUpDown _beepSec = new() { Minimum = 5, Maximum = 3600, Width = 70 };
    readonly TrackBar _volume = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 160 };
    readonly CheckBox _statusOn = new() { Text = "Only when Status is", AutoSize = true };
    readonly TextBox _status = new() { Width = 100 };
    readonly TextBox _urlFilter = new() { Width = 220 };
    readonly CheckBox _ntfyOn = new() { Text = "Enable phone alerts (ntfy)", AutoSize = true };
    readonly TextBox _topic = new() { Width = 220 };
    readonly TextBox _server = new() { Width = 220 };
    readonly NumericUpDown _remind = new() { Minimum = 1, Maximum = 120, Width = 60 };
    readonly Label _ntfyInfo = new() { AutoSize = true, MaximumSize = new Size(600, 0) };
    readonly Label _snoozeInfo = new() { AutoSize = true };

    public JobAlertForm()
    {
        Load += (_, _) => Theme.Register(this);
        Text = "Job Alert"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; StartPosition = FormStartPosition.CenterParent; Padding = new Padding(10); ShowInTaskbar = false;
        _active.Columns.Add("Job", 120); _active.Columns.Add("Target", 130); _active.Columns.Add("Address", 260); _active.Columns.Add("Status", 70);

        var s = JobAlertService.Settings;
        _mute.Checked = s.Muted; _desktop.Checked = s.DesktopNotifications; _beepSec.Value = Math.Max(5, Math.Min(3600, s.BeepIntervalSec));
        _volume.Value = s.Volume; _statusOn.Checked = s.StatusFilterEnabled; _status.Text = s.StatusFilterValue; _urlFilter.Text = s.UrlFilter;
        _ntfyOn.Checked = s.NtfyEnabled; _topic.Text = s.NtfyTopic; _server.Text = s.NtfyServer; _remind.Value = Ntfy.ClampReminderMinutes(s.NtfyReminderMinutes);

        var markDone = Btn("Mark selected done", () => { foreach (ListViewItem i in _active.SelectedItems) JobAlertService.MarkDone(i.Text); });
        var undo = Btn("Undo selected", () => { if (_done.SelectedItem is string j) JobAlertService.UndoDone(j); });
        var snooze = Btn("Snooze 10 min", () => { s.SnoozeUntilTicks = DateTime.Now.AddMinutes(10).Ticks; SaveAll(); });
        var unsnooze = Btn("Cancel snooze", () => { s.SnoozeUntilTicks = 0; SaveAll(); });
        var test = Btn("Test beep", () => Beep.Play(_volume.Value));
        var gen = Btn("Generate", () => _topic.Text = Ntfy.GenerateTopic());
        var copy = Btn("Copy", () => { try { Clipboard.SetText(_topic.Text); } catch { } });
        var send = Btn("Send test", async () => { SaveAll(); _ntfyInfo.Text = "Sending..."; _ntfyInfo.Text = await JobAlertService.SendNtfy(null, "test") + " " + Budget(); });
        var save = Btn("Save", () => { SaveAll(); Close(); });

        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        flow.Controls.Add(new Label { Text = "Active emergencies (Order Target Date has a time and Status matches). Rows are outlined in steady red on the page.", AutoSize = true, MaximumSize = new Size(600, 0) });
        flow.Controls.Add(_active);
        flow.Controls.Add(Row(markDone));
        flow.Controls.Add(new Label { Text = "Done jobs (ignored until you undo):", AutoSize = true });
        flow.Controls.Add(_done);
        flow.Controls.Add(Row(undo));
        flow.Controls.Add(Row(_mute, snooze, unsnooze, _snoozeInfo));
        flow.Controls.Add(Row(L("Beep every (s)"), _beepSec, L("Volume"), _volume, test));
        flow.Controls.Add(Row(_desktop, _statusOn, _status));
        flow.Controls.Add(Row(L("Only run on URLs containing (blank = all pages)"), _urlFilter));
        flow.Controls.Add(new Label { Text = "Phone alerts: install the ntfy app, subscribe to the topic below, and turn on its 'keep alerting' option for urgent messages.", AutoSize = true, MaximumSize = new Size(600, 0), Margin = new Padding(3, 10, 3, 3) });
        flow.Controls.Add(Row(_ntfyOn));
        flow.Controls.Add(Row(L("Topic"), _topic, gen, copy));
        flow.Controls.Add(Row(L("Server"), _server, L("Reminder every (min)"), _remind));
        flow.Controls.Add(Row(send, _ntfyInfo));
        flow.Controls.Add(Row(save));
        Controls.Add(flow);

        JobAlertService.Changed += OnChanged;
        FormClosed += (_, _) => JobAlertService.Changed -= OnChanged;
        Refill();
    }

    string Budget() => $"{JobAlertService.Tracker.NtfyBudget.Count}/{Ntfy.DailyLimit} used today.";

    void OnChanged(object? s, EventArgs e) { if (!IsDisposed) BeginInvoke(new Action(Refill)); }

    void Refill()
    {
        _active.BeginUpdate(); _active.Items.Clear();
        foreach (var e in JobAlertService.Tracker.ActiveEmergencies)
            _active.Items.Add(new ListViewItem(new[] { e.JobNumber, e.TargetDate, e.Address, e.Status }));
        _active.EndUpdate();
        _done.Items.Clear(); foreach (var d in JobAlertService.Tracker.DoneJobs.OrderBy(x => x)) _done.Items.Add(d);
        var snz = JobAlertService.Settings.SnoozeUntilTicks;
        _snoozeInfo.Text = snz > DateTime.Now.Ticks ? "Snoozed until " + new DateTime(snz).ToString("HH:mm") : "";
        var err = JobAlertService.LastNtfyError;
        if (!_ntfyInfo.Text.StartsWith("Sending")) _ntfyInfo.Text = (err.Length > 0 ? err + " " : "") + Budget();
    }

    void SaveAll()
    {
        var s = JobAlertService.Settings;
        s.Muted = _mute.Checked; s.DesktopNotifications = _desktop.Checked; s.BeepIntervalSec = (int)_beepSec.Value; s.Volume = _volume.Value;
        s.StatusFilterEnabled = _statusOn.Checked; s.StatusFilterValue = _status.Text.Trim().Length > 0 ? _status.Text.Trim() : "New";
        s.UrlFilter = _urlFilter.Text.Trim();
        s.NtfyEnabled = _ntfyOn.Checked && Ntfy.IsValidTopic(_topic.Text.Trim()); s.NtfyTopic = _topic.Text.Trim();
        s.NtfyServer = _server.Text.Trim().Length > 0 ? _server.Text.Trim() : Ntfy.DefaultServer; s.NtfyReminderMinutes = (int)_remind.Value;
        if (_ntfyOn.Checked && !s.NtfyEnabled) _ntfyInfo.Text = "Topic must be letters, digits, - or _ (press Generate).";
        JobAlertService.Save();
        JobAlertService.BroadcastState();
        Refill();
    }

    static Label L(string t) => new() { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };
    static Button Btn(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += (_, _) => a(); return b; }
    static FlowLayoutPanel Row(params Control[] cs)
    {
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        p.Controls.AddRange(cs); return p;
    }
}
