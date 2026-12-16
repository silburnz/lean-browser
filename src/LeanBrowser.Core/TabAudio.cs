using System.Globalization;
using System.Text;

namespace LeanBrowser.Core;

/// <summary>Per-tab volume (0-100%) and mute, kept for the session only and never per site. StandingInRed Studios.</summary>
public sealed class TabAudio
{
    public const int Default = 100, Min = 0, Max = 100, Step = 5;
    int _volume = Default;
    public int Volume { get => _volume; set => _volume = Clamp(value); }
    public bool Muted { get; set; }

    public static int Clamp(int v) => v < Min ? Min : v > Max ? Max : v;

    /// <summary>A typed percentage: "40", "40 %", "40%". Null when it isn't a number; clamped to 0-100.</summary>
    public static int? ParsePercent(string? s)
    {
        if (s == null) return null;
        var t = s.Trim();
        if (t.EndsWith("%", StringComparison.Ordinal)) t = t.Substring(0, t.Length - 1).Trim();
        if (t.Length == 0 || !int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) return null;
        return Clamp(v);
    }

    /// <summary>Slider nudge (arrow keys / mouse wheel), in steps of 5.</summary>
    public int Nudge(int dir) => Clamp(_volume + (dir > 0 ? Step : dir < 0 ? -Step : 0));

    /// <summary>The gain the page actually plays at: 0 when muted, otherwise volume/100.</summary>
    public double Effective => Muted ? 0 : _volume / 100.0;

    public bool IsDefault => _volume == Default && !Muted;

    /// <summary>Tab icon: 0 none, 1 speaker (playing at the tab volume), 2 speaker with waves lowered (playing, below 100%),
    /// 3 muted speaker (muted or 0%, whether or not it is playing).</summary>
    public int Icon(bool playing)
    {
        if (Muted || _volume == 0) return 3;
        if (!playing) return 0;
        return _volume < 100 ? 2 : 1;
    }

    public string Describe() => Muted ? "muted (volume " + _volume + "%)" : "volume " + _volume + "%";

    public TabAudio Copy() => new TabAudio { Volume = _volume, Muted = Muted };

    /// <summary>The tab's state as JSON for the page script.</summary>
    public string ToJson() => "{\"v\":" + (_volume / 100.0).ToString("0.##", CultureInfo.InvariantCulture) + ",\"m\":" + (Muted ? "true" : "false") + "}";

    /// <summary>Builds the page script for one frame: the template with its state placeholder filled in.</summary>
    public static string Script(string template, TabAudio state) => template.Replace("__LB_AUDIO__", state.ToJson());

    /// <summary>Script that changes the state in a frame that already has the page script (all frames).</summary>
    public string ApplyScript() => "(function(){try{if(window.__lbAudio)window.__lbAudio.set(" + ToJson() + ");}catch(e){}})();";
}

/// <summary>One line per tab for the diagnostics report: engine, audio state and whether it is playing sound.</summary>
public static class TabAudioReport
{
    public static string Line(int index, string engine, string host, TabAudio? audio, bool playing, bool hidden, bool pinned)
    {
        var sb = new StringBuilder();
        sb.Append("tab ").Append(index).Append(": ").Append(engine);
        if (!string.IsNullOrEmpty(host)) sb.Append(' ').Append(host);
        if (pinned) sb.Append(", pinned");
        if (hidden) sb.Append(", hidden");
        if (audio == null) sb.Append(", volume control not available");
        else sb.Append(", ").Append(audio.Describe()).Append(playing ? ", playing sound" : ", silent");
        return sb.ToString();
    }
}
