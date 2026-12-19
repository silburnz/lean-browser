using System.Globalization;
using System.Text;

namespace LeanBrowser.Core;

/// <summary>Per-tab volume (0-100%), mute, playback speed (0.25x-5x), and A-B video loop, kept for the session only and never per site. StandingInRed Studios.</summary>
public sealed class TabAudio
{
    public const int Default = 100, Min = 0, Max = 100, Step = 5;
    public const double DefaultRate = 1.0, MinRate = 0.25, MaxRate = 5.0;
    public static readonly double[] QuickRates = { 1.0, 1.5, 2.0, 3.0, 4.0, 5.0 };

    int _volume = Default;
    double _rate = DefaultRate;

    public int Volume { get => _volume; set => _volume = Clamp(value); }
    public bool Muted { get; set; }
    public double Rate { get => _rate; set => _rate = ClampRate(value); }
    public double? LoopA { get; set; }
    public double? LoopB { get; set; }
    public bool LoopEnabled { get; set; }

    public bool HasValidLoop => LoopEnabled && LoopA.HasValue && LoopB.HasValue && LoopB.Value > LoopA.Value;

    public static int Clamp(int v) => v < Min ? Min : v > Max ? Max : v;

    public static double ClampRate(double r)
    {
        if (double.IsNaN(r) || double.IsInfinity(r)) return DefaultRate;
        if (r < MinRate) r = MinRate;
        if (r > MaxRate) r = MaxRate;
        return Math.Round(r, 2);
    }

    public static double? ParseRate(string? s)
    {
        if (s == null) return null;
        var t = s.Trim();
        if (t.EndsWith("x", StringComparison.OrdinalIgnoreCase) || t.EndsWith("×", StringComparison.Ordinal))
            t = t.Substring(0, t.Length - 1).Trim();
        if (t.Length == 0 || !double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var r)) return null;
        return ClampRate(r);
    }

    /// <summary>Parses timestamps like "5", "5.5", "0:05", "1:23.5", or "1:02:03" into seconds (&gt;= 0). Null if invalid.</summary>
    public static double? ParseTimestamp(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var parts = s!.Trim().Split(':');
        if (parts.Length == 1)
        {
            if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) && !double.IsNaN(sec) && !double.IsInfinity(sec) && sec >= 0)
                return Math.Round(sec, 2);
            return null;
        }
        if (parts.Length == 2)
        {
            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) && m >= 0 &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) && !double.IsNaN(sec) && !double.IsInfinity(sec) && sec >= 0 && sec < 60)
                return Math.Round(m * 60.0 + sec, 2);
            return null;
        }
        if (parts.Length == 3)
        {
            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) && h >= 0 &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) && m >= 0 && m < 60 &&
                double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) && !double.IsNaN(sec) && !double.IsInfinity(sec) && sec >= 0 && sec < 60)
                return Math.Round(h * 3600.0 + m * 60.0 + sec, 2);
            return null;
        }
        return null;
    }

    /// <summary>Formats seconds as m:ss (or h:mm:ss), with optional tenths if fractional.</summary>
    public static string FormatTimestamp(double? seconds)
    {
        if (!seconds.HasValue || double.IsNaN(seconds.Value) || double.IsInfinity(seconds.Value) || seconds.Value < 0) return "";
        double total = Math.Round(seconds.Value, 1);
        int h = (int)(total / 3600);
        int m = (int)((total % 3600) / 60);
        double s = total - h * 3600 - m * 60;
        int wholeS = (int)Math.Floor(s);
        int tenths = (int)Math.Round((s - wholeS) * 10);
        if (tenths >= 10) { wholeS++; tenths = 0; }
        if (wholeS >= 60) { m++; wholeS -= 60; }
        if (m >= 60) { h++; m -= 60; }
        string frac = tenths > 0 ? "." + tenths.ToString(CultureInfo.InvariantCulture) : "";
        if (h > 0) return h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + wholeS.ToString("00", CultureInfo.InvariantCulture) + frac;
        return m.ToString(CultureInfo.InvariantCulture) + ":" + wholeS.ToString("00", CultureInfo.InvariantCulture) + frac;
    }

    public static string FormatRate(double r)
    {
        r = ClampRate(r);
        return r.ToString("0.##", CultureInfo.InvariantCulture) + "x";
    }

    public void SetLoop(double? a, double? b, bool enabled)
    {
        if (a.HasValue && (double.IsNaN(a.Value) || a.Value < 0)) a = 0;
        if (b.HasValue && (double.IsNaN(b.Value) || b.Value < 0)) b = 0;
        if (a.HasValue && b.HasValue && b.Value < a.Value) (a, b) = (b, a);
        LoopA = a.HasValue ? Math.Round(a.Value, 2) : null;
        LoopB = b.HasValue ? Math.Round(b.Value, 2) : null;
        LoopEnabled = enabled && LoopA.HasValue && LoopB.HasValue && LoopB.Value > LoopA.Value;
    }

    public void ClearLoop() { LoopA = null; LoopB = null; LoopEnabled = false; }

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

    public bool IsDefault => _volume == Default && !Muted && Math.Abs(_rate - DefaultRate) < 0.001 && !HasValidLoop;

    /// <summary>Tab icon: 0 none, 1 speaker (playing at the tab volume), 2 speaker with waves lowered (playing, below 100%),
    /// 3 muted speaker (muted or 0%, whether or not it is playing).</summary>
    public int Icon(bool playing)
    {
        if (Muted || _volume == 0) return 3;
        if (!playing) return 0;
        return _volume < 100 ? 2 : 1;
    }

    public string Describe()
    {
        var sb = new StringBuilder();
        sb.Append(Muted ? "muted (volume " + _volume + "%)" : "volume " + _volume + "%");
        if (Math.Abs(_rate - DefaultRate) >= 0.001) sb.Append(", speed ").Append(FormatRate(_rate));
        if (HasValidLoop) sb.Append(", loop ").Append(FormatTimestamp(LoopA)).Append('-').Append(FormatTimestamp(LoopB));
        return sb.ToString();
    }

    public TabAudio Copy() => new TabAudio { Volume = _volume, Muted = Muted, Rate = _rate, LoopA = LoopA, LoopB = LoopB, LoopEnabled = LoopEnabled };

    /// <summary>The tab's state as JSON for the page script.</summary>
    public string ToJson()
    {
        var sb = new StringBuilder();
        sb.Append("{\"v\":").Append((_volume / 100.0).ToString("0.##", CultureInfo.InvariantCulture))
          .Append(",\"m\":").Append(Muted ? "true" : "false");
        if (Math.Abs(_rate - DefaultRate) >= 0.001)
            sb.Append(",\"r\":").Append(_rate.ToString("0.##", CultureInfo.InvariantCulture));
        if (HasValidLoop)
            sb.Append(",\"la\":").Append(LoopA!.Value.ToString("0.##", CultureInfo.InvariantCulture))
              .Append(",\"lb\":").Append(LoopB!.Value.ToString("0.##", CultureInfo.InvariantCulture))
              .Append(",\"le\":true");
        sb.Append('}');
        return sb.ToString();
    }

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
