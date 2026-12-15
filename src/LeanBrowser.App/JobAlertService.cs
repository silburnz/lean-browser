using System.Media;
using System.Net.Http;
using System.Text;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>
/// Native Job Alert: pages run the ported detection (time in Order Target Date + Status New) and report emergencies;
/// this beeps, shows a Windows notification and sends ntfy phone alerts. Nothing flashes.
/// </summary>
static class JobAlertService
{
    public static readonly JobAlertTracker Tracker = new();
    static readonly System.Windows.Forms.Timer Timer = new() { Interval = 1000 };
    static NotifyIcon? _tray;
    public static event EventHandler? Changed;
    public static string LastNtfyError { get; private set; } = "";

    public static JobAlertSettings Settings => Tracker.Settings;

    public static void Start()
    {
        Tracker.Settings = JobAlertSettings.Load(AppState.Settings);
        Tracker.SetDone(AppState.Settings.Get("ja.done", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
        Tracker.NtfyBudget.Day = AppState.Settings.Get("ja.ntfyDay", "");
        Tracker.NtfyBudget.Count = AppState.Settings.GetInt("ja.ntfyCount", 0);
        _tray = new NotifyIcon { Icon = System.Drawing.SystemIcons.Warning, Text = "Lean Browser - Job Alert", Visible = true };
        _tray.BalloonTipClicked += (_, _) => AppState.Windows.FirstOrDefault()?.ShowJobAlerts();
        _tray.DoubleClick += (_, _) => AppState.Windows.FirstOrDefault()?.ShowJobAlerts();
        Timer.Tick += (_, _) => Handle(Tracker.Tick(DateTime.Now));
        Timer.Start();
    }

    public static void Stop()
    {
        Timer.Stop();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        Save();
    }

    public static void Save()
    {
        Tracker.Settings.Save(AppState.Settings);
        AppState.Settings.Set("ja.done", string.Join(",", Tracker.DoneJobs));
        AppState.Settings.Set("ja.ntfyDay", Tracker.NtfyBudget.Day);
        AppState.Settings.Set("ja.ntfyCount", Tracker.NtfyBudget.Count);
        AppState.SaveSettings();
    }

    /// <summary>State the page script asks for ("getState").</summary>
    public static Dictionary<string, object> PageState() => new()
    {
        ["urlFilter"] = Settings.UrlFilter,
        ["doneJobs"] = Tracker.DoneJobs.ToArray(),
        ["statusFilterEnabled"] = Settings.StatusFilterEnabled,
        ["statusFilterValue"] = Settings.StatusFilterValue,
    };

    public static void OnScan(string tabId, Dictionary<string, object> msg)
    {
        bool table = msg.TryGetValue("tablePresent", out var tp) && tp is bool b && b;
        var list = new List<Emergency>();
        if (msg.TryGetValue("emergencies", out var em) && em is System.Collections.IEnumerable items)
            foreach (var o in items)
                if (o is Dictionary<string, object> d)
                    list.Add(new Emergency(Str(d, "jobNumber"), Str(d, "targetDate"), Str(d, "address"), Str(d, "status")));
        Handle(Tracker.OnScan(tabId, table, list, DateTime.Now));
    }

    public static void OnTabClosed(string tabId) => Handle(Tracker.OnTabClosed(tabId, DateTime.Now));

    public static void MarkDone(string job) { Tracker.MarkDone(job); Save(); BroadcastState(); Changed?.Invoke(null, EventArgs.Empty); }
    public static void UndoDone(string job) { Tracker.UndoDone(job); Save(); BroadcastState(); Changed?.Invoke(null, EventArgs.Empty); }

    /// <summary>Pushes done-list / filter changes to every page (as chrome.storage.onChanged in the extension).</summary>
    public static void BroadcastState()
    {
        var changes = new Dictionary<string, object>();
        foreach (var kv in PageState()) changes[kv.Key] = new Dictionary<string, object> { ["newValue"] = kv.Value };
        var js = "window.__lb && window.__lb.storageChanged(" + Json.Serialize(changes) + ");";
        foreach (var t in AppState.AllCefTabs()) t.RunInAllFrames(js);
    }

    static string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? v.ToString() : "";

    static void Handle(JobAlertActions a)
    {
        if (a.Beep) Beep.Play(Settings.Volume);
        if (a.NewEmergencies.Count > 0 && Settings.DesktopNotifications && !Tracker.IsQuiet(DateTime.Now) && _tray != null)
        {
            var e = a.NewEmergencies[0];
            var more = a.NewEmergencies.Count > 1 ? $" (+{a.NewEmergencies.Count - 1} more)" : "";
            _tray.ShowBalloonTip(15000, "Emergency job: " + e.JobNumber + more, ("Target: " + e.TargetDate + "\n" + e.Address).Trim(), ToolTipIcon.Warning);
        }
        foreach (var (job, kind) in a.NtfySends) _ = SendNtfy(job, kind);
        if (a.NtfySends.Count > 0) Save();
        if (a.NewEmergencies.Count > 0 || a.Beep || a.NtfySends.Count > 0) Changed?.Invoke(null, EventArgs.Empty);
        else if (_lastCount != Tracker.ActiveCount) Changed?.Invoke(null, EventArgs.Empty);
        _lastCount = Tracker.ActiveCount;
    }
    static int _lastCount;

    public static async Task<string> SendNtfy(Emergency? e, string kind)
    {
        if (!Ntfy.IsValidTopic(Settings.NtfyTopic)) return LastNtfyError = "Set a valid ntfy topic first (letters, digits, - and _).";
        var (title, body, prio, tags) = Ntfy.BuildMessage(e, kind);
        var url = Settings.NtfyServer.TrimEnd('/') + "/" + Settings.NtfyTopic;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "text/plain") };
            req.Headers.TryAddWithoutValidation("Title", Ascii(title));
            req.Headers.TryAddWithoutValidation("Priority", prio);
            req.Headers.TryAddWithoutValidation("Tags", tags);
            using var res = await AppState.Http.SendAsync(req).ConfigureAwait(true);
            LastNtfyError = res.IsSuccessStatusCode ? "" : "ntfy answered " + (int)res.StatusCode;
        }
        catch (Exception ex) { LastNtfyError = "ntfy failed: " + ex.Message; }
        Changed?.Invoke(null, EventArgs.Empty);
        return LastNtfyError.Length == 0 ? "Sent." : LastNtfyError;
    }

    static string Ascii(string s) => new string(s.Select(c => c < 128 && c >= 32 ? c : '?').ToArray());
}

/// <summary>Three short 880 Hz tones generated in memory; volume scales the amplitude.</summary>
static class Beep
{
    public static void Play(int volume)
    {
        try
        {
            var wav = Make(Math.Max(0, Math.Min(100, volume)) / 100.0);
            var p = new SoundPlayer(new MemoryStream(wav));
            p.Play();
        }
        catch { System.Media.SystemSounds.Exclamation.Play(); }
    }

    static byte[] Make(double vol)
    {
        const int rate = 22050;
        var samples = new List<short>();
        for (int n = 0; n < 3; n++)
        {
            for (int i = 0; i < rate * 0.16; i++)
            {
                double env = Math.Min(1, Math.Min(i, rate * 0.16 - i) / (rate * 0.01));
                samples.Add((short)(Math.Sin(2 * Math.PI * 880 * i / rate) * 32767 * 0.8 * vol * env));
            }
            for (int i = 0; i < rate * 0.09; i++) samples.Add(0);
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int data = samples.Count * 2;
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + data); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(data);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms.ToArray();
    }
}

static class Json
{
    static readonly System.Web.Script.Serialization.JavaScriptSerializer S = new() { MaxJsonLength = int.MaxValue };
    public static string Serialize(object o) => S.Serialize(o);
    public static Dictionary<string, object>? Obj(string json) { try { return S.Deserialize<Dictionary<string, object>>(json); } catch { return null; } }
    public static object? Any(string json) { try { return S.DeserializeObject(json); } catch { return null; } }
}
