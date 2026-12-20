using System.Globalization;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Per-tab volume (0-100%), mute, playback speed (0.25x-5x), and A-B video loop. Changes apply live as you move
/// sliders or click buttons; stays for the tab session only. Static UI, no flashing.</summary>
sealed class VolumeForm : Form
{
    readonly TrackBar _bar = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, SmallChange = TabAudio.Step, LargeChange = 10, Width = 300 };
    readonly NumericUpDown _num = new() { Minimum = 0, Maximum = 100, Increment = TabAudio.Step, Width = 62 };
    readonly CheckBox _mute = new() { Text = "Mute this tab", AutoSize = true };
    readonly Label _label = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };

    readonly TrackBar _speedBar = new() { Minimum = 25, Maximum = 500, TickFrequency = 50, SmallChange = 25, LargeChange = 50, Width = 300 };
    readonly NumericUpDown _speedNum = new() { Minimum = 0.25M, Maximum = 5.00M, DecimalPlaces = 2, Increment = 0.25M, Width = 68 };
    readonly Label _speedLabel = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };

    readonly TextBox _boxA = new() { Width = 72 };
    readonly TextBox _boxB = new() { Width = 72 };
    readonly CheckBox _loopOn = new() { Text = "Repeat A–B section", AutoSize = true };
    readonly Label _loopStatus = new() { AutoSize = true };

    readonly TabAudio _state;
    readonly Action<TabAudio, string> _apply;
    readonly Func<Task<double?>>? _getCurrentTime;
    bool _sync;

    public VolumeForm(string host, TabAudio state, Action<TabAudio, string> apply, Func<Task<double?>>? getCurrentTime = null)
    {
        _state = state.Copy();
        _apply = apply;
        _getCurrentTime = getCurrentTime;
        Text = "Audio, speed & A–B loop" + (string.IsNullOrEmpty(host) ? "" : " - " + host);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Padding = new Padding(12);

        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };

        // --- Volume & mute ---
        panel.Controls.Add(_label);
        var volRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        volRow.Controls.Add(_bar); volRow.Controls.Add(_num); volRow.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(0, 6, 3, 0) });
        panel.Controls.Add(volRow);
        panel.Controls.Add(_mute);

        panel.Controls.Add(Divider());

        // --- Playback speed (0.25x - 5x) ---
        panel.Controls.Add(_speedLabel);
        var spRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        spRow.Controls.Add(_speedBar); spRow.Controls.Add(_speedNum); spRow.Controls.Add(new Label { Text = "×", AutoSize = true, Margin = new Padding(0, 6, 3, 0) });
        panel.Controls.Add(spRow);

        var quickRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 4) };
        quickRow.Controls.Add(new Label { Text = "Quick:", AutoSize = true, Margin = new Padding(3, 6, 4, 0) });
        foreach (var r in TabAudio.QuickRates)
        {
            var rate = r;
            var qb = new Button { Text = rate.ToString("0.#", CultureInfo.InvariantCulture) + "×", AutoSize = true, MinimumSize = new Size(44, 26) };
            qb.Click += (_, _) => { SetSpeed(rate); Commit("speed preset " + TabAudio.FormatRate(rate)); };
            quickRow.Controls.Add(qb);
        }
        panel.Controls.Add(quickRow);

        panel.Controls.Add(Divider());

        // --- A-B video loop ---
        panel.Controls.Add(new Label { Text = "A–B video section loop (YouTube & HTML5 video)", AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) });
        var abRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
        var setA = new Button { Text = "Set A (now)", AutoSize = true };
        var setB = new Button { Text = "Set B (now)", AutoSize = true };
        setA.Click += async (_, _) => await CaptureTimestamp(isA: true);
        setB.Click += async (_, _) => await CaptureTimestamp(isA: false);
        abRow.Controls.Add(setA);
        abRow.Controls.Add(new Label { Text = "A:", AutoSize = true, Margin = new Padding(6, 6, 2, 0) });
        abRow.Controls.Add(_boxA);
        abRow.Controls.Add(setB);
        abRow.Controls.Add(new Label { Text = "B:", AutoSize = true, Margin = new Padding(6, 6, 2, 0) });
        abRow.Controls.Add(_boxB);
        panel.Controls.Add(abRow);

        var loopCtrl = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
        var applyLoop = new Button { Text = "Apply A–B", AutoSize = true };
        var clearLoop = new Button { Text = "Clear loop", AutoSize = true };
        applyLoop.Click += (_, _) => ApplyTypedLoop(enableIfValid: true, "A-B apply button");
        clearLoop.Click += (_, _) =>
        {
            _state.ClearLoop();
            _sync = true; _boxA.Text = ""; _boxB.Text = ""; _loopOn.Checked = false; _sync = false;
            UpdateLoopStatus();
            Commit("A-B loop cleared");
        };
        loopCtrl.Controls.Add(_loopOn);
        loopCtrl.Controls.Add(applyLoop);
        loopCtrl.Controls.Add(clearLoop);
        panel.Controls.Add(loopCtrl);
        panel.Controls.Add(_loopStatus);

        panel.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(430, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 6, 3, 6),
            Text = "Applies to HTML5 audio/video across frames in this tab for this session only. Type timestamps like 0:05 or 1:23, or click Set A / Set B while the video plays."
                + "\nShortcuts: Alt+[ set A, Alt+] set B, Alt+\\ toggle/clear the loop. On YouTube you can also use the A, B and x buttons on the player bar."
        });

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.OK };
        var reset = new Button { Text = "Reset all", AutoSize = true };
        reset.Click += (_, _) =>
        {
            _state.Volume = TabAudio.Default; _state.Muted = false; _state.Rate = TabAudio.DefaultRate; _state.ClearLoop();
            SyncFromState();
            Commit("audio/speed/loop reset");
        };
        buttons.Controls.Add(close); buttons.Controls.Add(reset);
        panel.Controls.Add(buttons);
        Controls.Add(panel);
        AcceptButton = close;

        SyncFromState();
        _bar.ValueChanged += (_, _) => { if (!_sync) { SetVolume(_bar.Value, _mute.Checked); Commit("volume slider"); } };
        _num.ValueChanged += (_, _) => { if (!_sync) { SetVolume((int)_num.Value, _mute.Checked); Commit("volume box"); } };
        _mute.CheckedChanged += (_, _) => { if (!_sync) { SetVolume(_bar.Value, _mute.Checked); Commit("mute box"); } };
        _speedBar.ValueChanged += (_, _) => { if (!_sync) { SetSpeed(_speedBar.Value / 100.0); Commit("speed slider"); } };
        _speedNum.ValueChanged += (_, _) => { if (!_sync) { SetSpeed((double)_speedNum.Value); Commit("speed box"); } };
        _loopOn.CheckedChanged += (_, _) => { if (!_sync) ApplyTypedLoop(enableIfValid: _loopOn.Checked, _loopOn.Checked ? "A-B loop enabled" : "A-B loop paused"); };
        Load += (_, _) => Theme.Register(this);
    }

    static Panel Divider() => new() { Height = 1, Width = 430, BackColor = Theme.Current.Border, Margin = new Padding(0, 6, 0, 6) };

    void SyncFromState()
    {
        _sync = true;
        _bar.Value = _state.Volume; _num.Value = _state.Volume; _mute.Checked = _state.Muted;
        _label.Text = _state.Muted ? "Muted (volume " + _state.Volume + "%)" : "Volume: " + _state.Volume + "%";
        int rInt = Math.Max(25, Math.Min(500, (int)Math.Round(_state.Rate * 100)));
        _speedBar.Value = rInt; _speedNum.Value = (decimal)_state.Rate;
        _speedLabel.Text = "Playback speed: " + TabAudio.FormatRate(_state.Rate);
        _boxA.Text = TabAudio.FormatTimestamp(_state.LoopA);
        _boxB.Text = TabAudio.FormatTimestamp(_state.LoopB);
        _loopOn.Checked = _state.HasValidLoop;
        UpdateLoopStatus();
        _sync = false;
    }

    void SetVolume(int volume, bool muted)
    {
        _state.Volume = TabAudio.Clamp(volume);
        _state.Muted = muted;
        SyncFromState();
    }

    void SetSpeed(double rate)
    {
        _state.Rate = TabAudio.ClampRate(rate);
        SyncFromState();
    }

    async Task CaptureTimestamp(bool isA)
    {
        if (_getCurrentTime == null) { _loopStatus.Text = "No active video found in this tab."; return; }
        double? t = null;
        try { t = await _getCurrentTime(); } catch { }
        if (!t.HasValue) { _loopStatus.Text = "No active video/audio element found in this tab."; return; }
        if (isA) _boxA.Text = TabAudio.FormatTimestamp(t.Value);
        else _boxB.Text = TabAudio.FormatTimestamp(t.Value);
        var a = TabAudio.ParseTimestamp(_boxA.Text);
        var b = TabAudio.ParseTimestamp(_boxB.Text);
        bool autoEnable = a.HasValue && b.HasValue && b.Value > a.Value;
        _state.SetLoop(a, b, autoEnable);
        SyncFromState();
        Commit(isA ? "Set A (" + TabAudio.FormatTimestamp(t.Value) + ")" : "Set B (" + TabAudio.FormatTimestamp(t.Value) + ")");
    }

    void ApplyTypedLoop(bool enableIfValid, string how)
    {
        var a = TabAudio.ParseTimestamp(_boxA.Text);
        var b = TabAudio.ParseTimestamp(_boxB.Text);
        if (enableIfValid && (!a.HasValue || !b.HasValue))
        {
            _sync = true; _loopOn.Checked = false; _sync = false;
            _loopStatus.Text = "Enter valid A and B timestamps (e.g. 0:05 and 0:09), or click Set A / Set B.";
            return;
        }
        if (enableIfValid && Math.Abs(b!.Value - a!.Value) < 0.1)
        {
            _sync = true; _loopOn.Checked = false; _sync = false;
            _loopStatus.Text = "B must be after A.";
            return;
        }
        _state.SetLoop(a, b, enableIfValid);
        SyncFromState();
        Commit(how);
    }

    void UpdateLoopStatus()
    {
        if (_state.HasValidLoop)
            _loopStatus.Text = "Active: repeating " + TabAudio.FormatTimestamp(_state.LoopA) + " – " + TabAudio.FormatTimestamp(_state.LoopB);
        else if (_state.LoopA.HasValue || _state.LoopB.HasValue)
            _loopStatus.Text = "Loop off (A=" + (TabAudio.FormatTimestamp(_state.LoopA) is var fa && fa.Length > 0 ? fa : "-") + ", B=" + (TabAudio.FormatTimestamp(_state.LoopB) is var fb && fb.Length > 0 ? fb : "-") + ")";
        else
            _loopStatus.Text = "Loop off";
    }

    /// <summary>0.6.3: the tab's loop changed elsewhere (YouTube player-bar buttons or hotkeys): show the new A/B/loop state.</summary>
    public void SyncLoopFromTab(TabAudio tab)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(new Action(() => SyncLoopFromTab(tab))); } catch { } return; }
        if (_state.LoopA == tab.LoopA && _state.LoopB == tab.LoopB && _state.LoopEnabled == tab.LoopEnabled) return;
        _state.LoopA = tab.LoopA; _state.LoopB = tab.LoopB; _state.LoopEnabled = tab.LoopEnabled;
        SyncFromState();
    }

    void Commit(string how) => _apply(_state.Copy(), how);
}
