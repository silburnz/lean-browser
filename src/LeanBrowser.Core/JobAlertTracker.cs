namespace LeanBrowser.Core;

public sealed record Emergency(string JobNumber, string TargetDate, string Address, string Status);

public sealed class JobAlertSettings
{
    public int BeepIntervalSec = 60;
    public int Volume = 70;            // 0-100
    public bool Muted;
    public long SnoozeUntilTicks;
    public bool StatusFilterEnabled = true;
    public string StatusFilterValue = "New";
    public string UrlFilter = "";
    public bool DesktopNotifications = true;
    public bool NtfyEnabled;
    public string NtfyTopic = "";
    public string NtfyServer = Ntfy.DefaultServer;
    public int NtfyReminderMinutes = Ntfy.DefaultReminderMinutes;

    public void Save(KeyValueStore s)
    {
        s.Set("ja.beepSec", BeepIntervalSec); s.Set("ja.volume", Volume); s.Set("ja.muted", Muted); s.Set("ja.snooze", SnoozeUntilTicks);
        s.Set("ja.statusOn", StatusFilterEnabled); s.Set("ja.status", StatusFilterValue); s.Set("ja.urlFilter", UrlFilter);
        s.Set("ja.desktop", DesktopNotifications); s.Set("ja.ntfyOn", NtfyEnabled); s.Set("ja.ntfyTopic", NtfyTopic);
        s.Set("ja.ntfyServer", NtfyServer); s.Set("ja.ntfyMin", NtfyReminderMinutes);
    }
    public static JobAlertSettings Load(KeyValueStore s) => new()
    {
        BeepIntervalSec = Math.Max(5, s.GetInt("ja.beepSec", 60)), Volume = Math.Min(100, Math.Max(0, s.GetInt("ja.volume", 70))),
        Muted = s.GetBool("ja.muted", false), SnoozeUntilTicks = s.GetLong("ja.snooze", 0),
        StatusFilterEnabled = s.GetBool("ja.statusOn", true), StatusFilterValue = s.Get("ja.status", "New"), UrlFilter = s.Get("ja.urlFilter", ""),
        DesktopNotifications = s.GetBool("ja.desktop", true), NtfyEnabled = s.GetBool("ja.ntfyOn", false), NtfyTopic = s.Get("ja.ntfyTopic", ""),
        NtfyServer = s.Get("ja.ntfyServer", Ntfy.DefaultServer), NtfyReminderMinutes = Ntfy.ClampReminderMinutes(s.GetInt("ja.ntfyMin", Ntfy.DefaultReminderMinutes)),
    };
}

/// <summary>What the host should do after a scan or a tick.</summary>
public sealed class JobAlertActions
{
    public bool Beep;
    public List<Emergency> NewEmergencies = new();
    public List<(Emergency Job, string Kind)> NtfySends = new(); // Kind: "alert" | "reminder"
}

/// <summary>
/// Port of Job Alert 1.2.0's background logic. Pages report the emergencies they can see (already filtered by
/// time + Status New + not done); this tracks the union across tabs, beeps immediately on a new one and then every
/// BeepIntervalSec, and schedules ntfy first alerts and reminders inside the daily budget.
/// </summary>
public sealed class JobAlertTracker
{
    sealed class Active { public Emergency Job = null!; public DateTime FirstSeen; public DateTime? LastNtfy; public bool FirstSent; }

    readonly Dictionary<string, List<Emergency>> _byTab = new();
    readonly Dictionary<string, Active> _active = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _done = new(StringComparer.OrdinalIgnoreCase);
    DateTime _lastBeep = DateTime.MinValue;
    public JobAlertSettings Settings { get; set; } = new();
    public Ntfy.Budget NtfyBudget { get; } = new();

    public IReadOnlyCollection<string> DoneJobs => _done;
    public IReadOnlyList<Emergency> ActiveEmergencies => _active.Values.OrderBy(a => a.FirstSeen).Select(a => a.Job).ToList();
    public int ActiveCount => _active.Count;

    public void SetDone(IEnumerable<string> jobs) { _done.Clear(); foreach (var j in jobs) if (!string.IsNullOrWhiteSpace(j)) _done.Add(j.Trim().ToUpperInvariant()); }

    public void MarkDone(string job)
    {
        job = (job ?? "").Trim().ToUpperInvariant();
        if (job.Length == 0) return;
        _done.Add(job); _active.Remove(job);
        foreach (var l in _byTab.Values) l.RemoveAll(e => string.Equals(e.JobNumber, job, StringComparison.OrdinalIgnoreCase));
    }

    public void UndoDone(string job) => _done.Remove((job ?? "").Trim().ToUpperInvariant());

    public bool IsQuiet(DateTime now) => Settings.Muted || now.Ticks < Settings.SnoozeUntilTicks;

    /// <summary>A page's scan. tablePresent=false scans are ignored (the page just doesn't show a job list).</summary>
    public JobAlertActions OnScan(string tabId, bool tablePresent, IEnumerable<Emergency> emergencies, DateTime now)
    {
        var act = new JobAlertActions();
        if (!tablePresent) return act;
        _byTab[tabId] = emergencies.Where(e => !_done.Contains(e.JobNumber)).ToList();
        Recompute(now, act);
        return act;
    }

    public JobAlertActions OnTabClosed(string tabId, DateTime now)
    {
        var act = new JobAlertActions();
        if (_byTab.Remove(tabId)) Recompute(now, act);
        return act;
    }

    void Recompute(DateTime now, JobAlertActions act)
    {
        var visible = new Dictionary<string, Emergency>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in _byTab.Values) foreach (var e in l) if (!visible.ContainsKey(e.JobNumber)) visible[e.JobNumber] = e;
        foreach (var gone in _active.Keys.Where(k => !visible.ContainsKey(k)).ToList()) _active.Remove(gone);
        foreach (var e in visible.Values)
        {
            if (_active.TryGetValue(e.JobNumber, out var a)) { a.Job = e; continue; }
            _active[e.JobNumber] = new Active { Job = e, FirstSeen = now };
            act.NewEmergencies.Add(e);
        }
        if (act.NewEmergencies.Count > 0 && !IsQuiet(now)) { act.Beep = true; _lastBeep = now; }
        QueueNtfy(now, act);
    }

    /// <summary>Call about once a second.</summary>
    public JobAlertActions Tick(DateTime now)
    {
        var act = new JobAlertActions();
        if (_active.Count > 0 && !IsQuiet(now) && (now - _lastBeep).TotalSeconds >= Math.Max(5, Settings.BeepIntervalSec))
        { act.Beep = true; _lastBeep = now; }
        QueueNtfy(now, act);
        return act;
    }

    void QueueNtfy(DateTime now, JobAlertActions act)
    {
        if (!Settings.NtfyEnabled || !Ntfy.IsValidTopic(Settings.NtfyTopic)) return;
        var every = TimeSpan.FromMinutes(Ntfy.ClampReminderMinutes(Settings.NtfyReminderMinutes));
        foreach (var a in _active.Values.OrderBy(x => x.FirstSeen))
        {
            if (!a.FirstSent)
            {
                if (!NtfyBudget.TryUse(now, reminder: false)) continue;
                a.FirstSent = true; a.LastNtfy = now; act.NtfySends.Add((a.Job, "alert"));
            }
            else if (a.LastNtfy.HasValue && now - a.LastNtfy.Value >= every)
            {
                if (!NtfyBudget.TryUse(now, reminder: true)) continue;
                a.LastNtfy = now; act.NtfySends.Add((a.Job, "reminder"));
            }
        }
    }
}

public static class Ntfy
{
    public const string DefaultServer = "https://ntfy.sh";
    public const int DailyLimit = 250;
    public const int ReminderBudget = 240; // reminders stop here so a few sends stay free for new emergencies
    public const int DefaultReminderMinutes = 3;

    public static int ClampReminderMinutes(int m) => Math.Min(120, Math.Max(1, m));
    public static bool IsValidTopic(string? t) => !string.IsNullOrEmpty(t) && t!.Length <= 64 && t.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_');

    public static string GenerateTopic(Random? rng = null)
    {
        rng ??= new Random();
        const string chars = "abcdefghijkmnpqrstuvwxyz23456789";
        var sb = new System.Text.StringBuilder("jobalert-");
        for (int i = 0; i < 16; i++) sb.Append(chars[rng.Next(chars.Length)]);
        return sb.ToString();
    }

    /// <summary>Phone setup steps shown next to the ntfy settings (Lean Browser Total and the Job Alert Chrome extension).</summary>
    public const string PhoneSetupHelp =
        "Phone alerts: 1) Install the ntfy app and subscribe to the topic below. " +
        "2) In ntfy, open the topic's settings and turn on Instant delivery (otherwise alerts can arrive minutes late). " +
        "3) In Android Settings > Apps > ntfy > Battery, choose Unrestricted so the phone doesn't put ntfy to sleep. " +
        "4) Optional: allow ntfy through Do Not Disturb (Settings > Notifications > Do Not Disturb > Apps) so urgent alerts still sound, and turn on ntfy's 'keep alerting' option for urgent messages.";

    /// <summary>"12/250 sent from Lean today (tests included)." Shows 0 once the day has changed.</summary>
    public static string BudgetLabel(Budget b, DateTime now, string from)
    {
        int n = b.Day == now.ToString("yyyy-MM-dd") ? b.Count : 0;
        return n + "/" + DailyLimit + " sent from " + from + " today (tests included).";
    }

    public static (string Title, string Body, string Priority, string Tags) BuildMessage(Emergency? e, string kind)
    {
        if (kind == "test") return ("Job Alert test", "This is a test from Lean Browser. Phone alerts are working.", "urgent", "white_check_mark");
        var lines = new List<string>();
        if (kind == "reminder") lines.Add("Reminder: this job still has a target time.");
        if (!string.IsNullOrEmpty(e?.TargetDate)) lines.Add("Target: " + e!.TargetDate);
        if (!string.IsNullOrEmpty(e?.Address)) lines.Add(e!.Address);
        return ("Emergency job: " + (e?.JobNumber ?? ""), lines.Count > 0 ? string.Join("\n", lines) : "A job now has a target time.", "urgent", "warning,rotating_light");
    }

    /// <summary>Counts sends per local day: first alerts may use all 250, reminders pause at 240.</summary>
    public sealed class Budget
    {
        public string Day { get; set; } = "";
        public int Count { get; set; }
        public bool TryUse(DateTime now, bool reminder)
        {
            var day = now.ToString("yyyy-MM-dd");
            if (day != Day) { Day = day; Count = 0; }
            if (Count >= (reminder ? ReminderBudget : DailyLimit)) return false;
            Count++; return true;
        }
    }
}
