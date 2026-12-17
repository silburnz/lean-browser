namespace LeanBrowser.App;

/// <summary>
/// Slim, non-flashing info bar at the top of the page when "Play in player" is offered (streaming sites like Kick/Twitch,
/// YouTube live/premieres, or any page whose video failed to decode). Stays static, themed, nothing clips; dismiss X hides
/// it for that page while the toolbar button remains available.
/// </summary>
sealed class PlayerBar : Panel
{
    readonly Label _text = new() { AutoSize = true, Text = "This video can't play here.", Margin = new Padding(4, 6, 10, 0) };
    readonly Button _play = new() { Text = "Play in player", AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 1, 8, 1), Margin = new Padding(0, 2, 6, 0), TabStop = false };
    readonly Button _dismiss = new() { Text = "\u00d7", Width = 28, Height = 26, FlatStyle = FlatStyle.Flat, Dock = DockStyle.Right, TabStop = false };

    public event Action? PlayRequested, DismissRequested;

    public PlayerBar()
    {
        Dock = DockStyle.Top; Visible = false; Height = 34; Padding = new Padding(8, 3, 6, 3);
        _play.FlatAppearance.BorderSize = 1;
        _dismiss.FlatAppearance.BorderSize = 0;
        var tip = new ToolTip();
        tip.SetToolTip(_play, "Open this stream or video in mpv (downloaded on first use)");
        tip.SetToolTip(_dismiss, "Hide this bar for this page (the toolbar button stays available)");
        var left = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = Padding.Empty, Margin = Padding.Empty };
        left.Controls.Add(_text); left.Controls.Add(_play);
        Controls.Add(left); Controls.Add(_dismiss);
        _play.Click += (_, _) => PlayRequested?.Invoke();
        _dismiss.Click += (_, _) => DismissRequested?.Invoke();
    }

    public void ShowFor(string reason)
    {
        var msg = string.IsNullOrEmpty(reason) ? "This video can't play here." : "This video can't play here (" + reason + ").";
        if (_text.Text != msg) _text.Text = msg;
        if (!Visible) Visible = true;
    }

    public void ApplyTheme()
    {
        var p = Theme.Current;
        BackColor = p.Panel; ForeColor = p.Text;
        _text.ForeColor = p.Text;
        _play.BackColor = p.Accent; _play.ForeColor = p.Dark ? p.Window : Color.White; _play.FlatAppearance.BorderColor = p.Accent;
        _dismiss.BackColor = p.Panel; _dismiss.ForeColor = p.DimText;
    }
}
