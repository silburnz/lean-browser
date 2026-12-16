using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Volume & mute (this tab): a 0-100% slider, a percentage box and a Mute box. Changes apply straight away to this tab only.
/// StandingInRed Studios.</summary>
sealed class VolumeForm : Form
{
    readonly TrackBar _bar = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, SmallChange = TabAudio.Step, LargeChange = 10, Width = 300 };
    readonly NumericUpDown _num = new() { Minimum = 0, Maximum = 100, Width = 60 };
    readonly CheckBox _mute = new() { Text = "Mute this tab", AutoSize = true };
    readonly Label _label = new() { AutoSize = true };
    readonly Action<int, bool, string> _apply;
    bool _sync;

    public VolumeForm(string host, TabAudio state, Action<int, bool, string> apply)
    {
        _apply = apply;
        Text = "Volume & mute (this tab)";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12); KeyPreview = true;
        var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(380, 0), Text = "Only this tab" + (host.Length > 0 ? " (" + host + ")" : "") + ", for this session. It isn't remembered per site." });
        _label.Margin = new Padding(3, 8, 3, 0);
        panel.Controls.Add(_label);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        row.Controls.Add(_bar); row.Controls.Add(_num); row.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(0, 6, 3, 0) });
        panel.Controls.Add(row);
        panel.Controls.Add(_mute);
        panel.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 6, 3, 6),
            Text = "Applies to audio and video on the page, including players inside frames and sound made with Web Audio. Windows' own volume still sets the overall level." });
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.OK };
        var reset = new Button { Text = "Reset to 100%", AutoSize = true };
        reset.Click += (_, _) => { Set(100, false); _apply(100, false, "volume dialog reset"); };
        buttons.Controls.Add(close); buttons.Controls.Add(reset);
        panel.Controls.Add(buttons);
        Controls.Add(panel);
        AcceptButton = close;

        Set(state.Volume, state.Muted);
        _bar.ValueChanged += (_, _) => { if (!_sync) { Set(_bar.Value, _mute.Checked); _apply(_bar.Value, _mute.Checked, "volume slider"); } };
        _num.ValueChanged += (_, _) => { if (!_sync) { int v = (int)_num.Value; Set(v, _mute.Checked); _apply(v, _mute.Checked, "volume box"); } };
        _mute.CheckedChanged += (_, _) => { if (!_sync) { Set(_bar.Value, _mute.Checked); _apply(_bar.Value, _mute.Checked, "mute box"); } };
        Load += (_, _) => Theme.Register(this);
    }

    void Set(int volume, bool muted)
    {
        _sync = true;
        volume = TabAudio.Clamp(volume);
        _bar.Value = volume; _num.Value = volume; _mute.Checked = muted;
        _label.Text = muted ? "Muted (volume " + volume + "%)" : "Volume: " + volume + "%";
        _sync = false;
    }
}
