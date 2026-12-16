namespace LeanBrowser.App;

/// <summary>Inline "Save login for host?" bar under the toolbars (no popup, nothing clipped). Save / Never for this site / Not now.</summary>
sealed class SaveLoginBar : Panel
{
    readonly Label _text = new() { AutoSize = true, Margin = new Padding(8, 8, 8, 3) };
    string _host = "", _user = "", _pass = "";
    public event Action<string, string, string>? SaveRequested;
    public event Action<string>? NeverRequested;

    public SaveLoginBar()
    {
        Dock = DockStyle.Top; Height = 34; Visible = false; BackColor = Color.FromArgb(255, 249, 220);
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = false };
        Button B(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += (_, _) => a(); return b; }
        flow.Controls.Add(_text);
        flow.Controls.Add(B("Save", () => { var h = _host; var u = _user; var p = _pass; HideBar(); SaveRequested?.Invoke(h, u, p); }));
        flow.Controls.Add(B("Never for this site", () => { var h = _host; HideBar(); NeverRequested?.Invoke(h); }));
        flow.Controls.Add(B("Not now", HideBar));
        Controls.Add(flow);
    }

    public void Offer(string host, string user, string pass, bool update)
    {
        _host = host; _user = user; _pass = pass;
        _text.Text = (update ? "Update the saved password for " : "Save the login for ") + host + (user.Length > 0 ? " (user " + user + ")" : "") + "?";
        Visible = true;
    }

    public void HideBar() { Visible = false; _pass = ""; }
}
