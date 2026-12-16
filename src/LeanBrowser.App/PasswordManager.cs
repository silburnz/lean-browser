namespace LeanBrowser.App;

/// <summary>Password manager state shared by all windows: the session (locked/unlocked), the toolbar button text, save offers.</summary>
static class PasswordManager
{
    public static readonly VaultSession Session = new();
    public static event Action? Changed;
    public static int AutoLockMinutes { get => Math.Max(0, AppState.Settings.GetInt("pw.autolockMinutes", 0)); set { AppState.Settings.Set("pw.autolockMinutes", Math.Max(0, value).ToString()); AppState.SaveSettings(); } }
    public static bool Enabled { get => AppState.Settings.GetBool("pw.enabled", true); set { AppState.Settings.Set("pw.enabled", value); AppState.SaveSettings(); } }

    static PasswordManager() { Session.Changed += () => Changed?.Invoke(); }

    public static bool SignIn(IWin32Window owner, string reason)
    {
        if (Session.Unlocked) return true;
        if (!WinSignIn.Verify(owner, reason)) return false;
        try { Session.Unlock(VaultStore.Load()); Diag.Log("passwords", "vault unlocked (" + Session.Entries.Count + " saved login(s))", DiagLevel.Ok); return true; }
        catch (Exception ex) { Diag.Log("passwords", "vault couldn't be opened: " + ex.GetType().Name + ": " + ex.Message, DiagLevel.Error); MessageBox.Show(owner, "The saved logins file couldn't be opened:\n" + ex.Message, "Passwords"); return false; }
    }

    public static void SignOut() { if (!Session.Unlocked) return; Session.Lock(); Diag.Log("passwords", "signed out: vault locked and cleared from memory"); }

    public static void SaveVault()
    {
        try { VaultStore.Save(Session.Entries); }
        catch (Exception ex) { Diag.Log("passwords", "vault couldn't be saved: " + ex.Message, DiagLevel.Error); }
    }

    public static bool NeverSave(string key) => AppState.Settings.Get("pw.never", "").Split(',').Contains(key);
    public static void SetNeverSave(string key) { var l = AppState.Settings.Get("pw.never", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList(); if (!l.Contains(key)) l.Add(key); AppState.Settings.Set("pw.never", string.Join(",", l)); AppState.SaveSettings(); }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO p);

    /// <summary>Seconds since the last keyboard/mouse input in this Windows session.</summary>
    static double SessionIdleSeconds()
    {
        try { var li = new LASTINPUTINFO { cbSize = 8 }; if (GetLastInputInfo(ref li)) return unchecked((uint)Environment.TickCount - li.dwTime) / 1000.0; } catch { }
        return 0;
    }

    public static void Tick()
    {
        if (Session.Unlocked && SessionIdleSeconds() < 5) Session.Touch(); // any recent input counts as activity
        if (Session.IdleExpired(DateTime.Now, AutoLockMinutes)) { Session.Lock(); Diag.Log("passwords", "auto-locked after " + AutoLockMinutes + " minute(s) idle"); }
    }
}
