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
        _tray = new NotifyIcon { Icon = AppIcon.Small(), Text = "Lean Browser - Job Alert", Visible = true };
        Diag.Log("jobalert", "started: tray icon shown, desktop notifications " + (Settings.DesktopNotifications ? "on" : "off") + ", ntfy phone alerts " + (Settings.NtfyEnabled ? "on" : "off"));
        _tray.BalloonTipClicked += (_, _) => AppState.Windows.FirstOrDefault()?.ShowJobAlerts();
        _tray.DoubleClick += (_, _) => AppState.Windows.FirstOrDefault()?.ShowJobAlerts();
        Timer.Tick += (_, _) => { if (Tracker.ActiveCount > 0) Handle(Tracker.Tick(DateTime.Now)); };
        Timer.Start();
    }

    public static void Stop()
    {
        Timer.Stop();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        Diag.Log("jobalert", "stopped: tray icon removed");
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
        int before = Tracker.ActiveCount;
        Handle(Tracker.OnScan(tabId, table, list, DateTime.Now));
        if (list.Count != _lastScanMatches || table != _lastTable)
        {
            _lastScanMatches = list.Count; _lastTable = table;
            Diag.Log("jobalert", table ? "scan: " + list.Count + " emergency match(es), " + Tracker.ActiveCount + " active" : "scan: no orders table on the page", table ? DiagLevel.Info : DiagLevel.Warn);
        }
        _ = before;
    }

    static int _lastScanMatches = -1; static bool _lastTable = true;

    public static void OnTabClosed(string tabId) => Handle(Tracker.OnTabClosed(tabId, DateTime.Now));

    public static void MarkDone(string job) { Diag.Log("jobalert", "job marked done"); Tracker.MarkDone(job); Save(); BroadcastState(); Changed?.Invoke(null, EventArgs.Empty); }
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
        if (a.NewEmergencies.Count > 0) Diag.Log("jobalert", "alert: " + a.NewEmergencies.Count + " new emergency job(s)" + (Tracker.IsQuiet(DateTime.Now) ? " (quiet hours: no sound/notification)" : ""), DiagLevel.Warn);
        if (a.Beep) { Beep.Play(Settings.Volume); Diag.Log("jobalert", "alert sound played"); }
        if (a.NewEmergencies.Count > 0 && Settings.DesktopNotifications && !Tracker.IsQuiet(DateTime.Now) && _tray != null)
        {
            var e = a.NewEmergencies[0];
            var more = a.NewEmergencies.Count > 1 ? $" (+{a.NewEmergencies.Count - 1} more)" : "";
            Diag.Log("jobalert", "tray notification shown");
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
        // Test sends count toward the same daily ntfy allowance as real alerts (ntfy.sh limits per sender, tests included).
        if (kind == "test")
        {
            if (!Tracker.NtfyBudget.TryUse(DateTime.Now, reminder: false))
            {
                Diag.Log("jobalert", "ntfy test not sent: daily limit of " + Ntfy.DailyLimit + " reached", DiagLevel.Warn);
                return LastNtfyError = "Not sent: today's limit of " + Ntfy.DailyLimit + " ntfy messages from Lean is used up (tests count too).";
            }
            Save();
            Diag.Log("jobalert", "ntfy test counted: " + Tracker.NtfyBudget.Count + "/" + Ntfy.DailyLimit + " sent from Lean today");
        }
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
            Diag.Log("jobalert", "ntfy " + kind + " " + (res.IsSuccessStatusCode ? "sent" : "failed: HTTP " + (int)res.StatusCode), res.IsSuccessStatusCode ? DiagLevel.Ok : DiagLevel.Error);
        }
        catch (Exception ex) { LastNtfyError = "ntfy failed: " + ex.Message; Diag.Log("jobalert", "ntfy " + kind + " failed: " + ex.Message, DiagLevel.Error); }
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
