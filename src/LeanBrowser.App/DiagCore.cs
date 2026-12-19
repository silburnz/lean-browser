using System.Text;

namespace LeanBrowser.App;

enum DiagLevel { Info, Ok, Warn, Error }

sealed class DiagEvent
{
    public DateTime Time; public string Area = ""; public DiagLevel Level; public string Message = "";
    public string Line => Time.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  [" + Area + "] " + (Level == DiagLevel.Info ? "" : Level.ToString().ToUpperInvariant() + " ") + Message;
}

/// <summary>Size-capped append-only log: past the cap the file becomes .old (one generation kept). Never throws.</summary>
sealed class RotatingLog
{
    readonly object _lock = new();
    readonly string _path; readonly long _cap;
    public RotatingLog(string path, long capBytes) { _path = path; _cap = capBytes; }
    public string Path => _path;
    public string OldPath => _path + ".old";

    public void Append(string line)
    {
        try
        {
            lock (_lock)
            {
                var fi = new FileInfo(_path);
                if (fi.Exists && fi.Length > _cap) { if (File.Exists(OldPath)) File.Delete(OldPath); File.Move(_path, OldPath); }
                File.AppendAllText(_path, line + "\r\n", Encoding.UTF8);
            }
        }
        catch { }
    }
}

/// <summary>Per-feature status for the Diagnostics window: the level is the worst of the area's warning/error events in the
/// last 30 minutes (an error stays visible for a while instead of being hidden by the next info line), and the text is the
/// last event. Pure apart from the clock passed in: unit-tested.</summary>
sealed class DiagStatus
{
    public static readonly string[] Areas = { "startup", "tabs", "navigation", "compat", "adblock", "dislikes", "autorefresh",
#if STANDARD
        "alerts",
#else
        "jobalert",
#endif
        "filters", "vpn", "menus", "settings", "passwords", "ie", "player", "zoom", "audio", "find", "print", "bookmarks", "downloads", "perf", "crash" };
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(30);
    readonly object _lock = new();
    readonly Dictionary<string, List<DiagEvent>> _byArea = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<DiagEvent> _recent = new();
    public const int RecentMax = 1000;

    public void Add(DiagEvent e)
    {
        lock (_lock)
        {
            if (!_byArea.TryGetValue(e.Area, out var l)) _byArea[e.Area] = l = new List<DiagEvent>();
            l.Add(e);
            if (l.Count > 200) l.RemoveRange(0, l.Count - 200);
            _recent.Enqueue(e);
            while (_recent.Count > RecentMax) _recent.Dequeue();
        }
    }

    public List<DiagEvent> Recent(int max = 500)
    {
        lock (_lock) { var a = _recent.ToArray(); return a.Skip(Math.Max(0, a.Length - max)).Reverse().ToList(); }
    }

    public (DiagLevel Level, string Last) For(string area, DateTime now)
    {
        lock (_lock)
        {
            if (!_byArea.TryGetValue(area, out var l) || l.Count == 0) return (DiagLevel.Info, "no events yet");
            var level = DiagLevel.Ok;
            foreach (var e in l)
            {
                if (now - e.Time > Window) continue;
                if (e.Level == DiagLevel.Error) level = DiagLevel.Error;
                else if (e.Level == DiagLevel.Warn && level != DiagLevel.Error) level = DiagLevel.Warn;
            }
            var last = l[l.Count - 1];
            return (level, last.Time.ToString("HH:mm:ss") + "  " + last.Message);
        }
    }

    public static string LevelText(DiagLevel l) => l switch { DiagLevel.Error => "ERROR", DiagLevel.Warn => "Warning", _ => "OK" };

    public string Summary(DateTime now)
    {
        var sb = new StringBuilder();
        foreach (var a in Areas) { var (lv, last) = For(a, now); sb.Append(a.PadRight(12)).Append(LevelText(lv).PadRight(9)).Append(last).Append("\r\n"); }
        return sb.ToString();
    }
}
