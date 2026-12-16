namespace LeanBrowser.App;

/// <summary>Password manager state shared by all windows: the session (locked/unlocked), the toolbar button text, save offers.</summary>
static class PasswordManager
{
    public static readonly VaultSession Session = new();
    public static event Action? Changed;
    public static int AutoLockMinutes { get => Math.Max(0, AppState.Settings.GetInt("pw.autolockMinutes", 0)); set { AppState.Settings.Set("pw.autolockMinutes", Math.Max(0, value).ToString()); AppState.SaveSettings(); } }
    public static bool Enabled { get => AppState.Settings.GetBool("pw.enabled", true); set { AppState.Settings.Set("pw.enabled", value); AppState.SaveSettings(); } }

    static PasswordManager() { Session.Changed += RaiseChanged; }

    /// <summary>Tells every window, one at a time, so a window that is closing (or not shown yet) can't stop the others
    /// from updating their Sign in button.</summary>
    static void RaiseChanged()
    {
        Diag.Log("passwords", "session " + (Session.Unlocked ? "unlocked" : "locked") + ": updating " + (Changed?.GetInvocationList().Length ?? 0) + " window(s)");
        var list = Changed?.GetInvocationList();
        if (list == null) return;
        foreach (var d in list)
        {
            try { ((Action)d)(); }
            catch (Exception ex) { Diag.Log("passwords", "a window couldn't update its Sign in button: " + ex.GetType().Name + ": " + ex.Message, DiagLevel.Warn); }
        }
    }

    [System.Runtime.InteropServices.DllImport("secur32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool GetUserNameExW(int format, System.Text.StringBuilder name, ref uint size);
    static string? _userName;
    /// <summary>The Windows user's display name when Windows has one (domain/Microsoft accounts), otherwise the login name.</summary>
    public static string UserName
    {
        get
        {
            if (_userName != null) return _userName;
            string n = "";
            try { var sb = new System.Text.StringBuilder(256); uint len = 256; if (GetUserNameExW(3 /* NameDisplay */, sb, ref len)) n = sb.ToString().Trim(); } catch { }
            if (n.Length == 0) n = Environment.UserName;
            return _userName = n;
        }
    }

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
