using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LeanBrowser.App;

/// <summary>Vault file %LOCALAPPDATA%\LeanBrowser\passwords.vault: DPAPI (CurrentUser) with an extra random entropy key kept in
/// passwords.key. The entropy only stops another program casually handing the blob to DPAPI; it is not a secret from the same user.</summary>
static class VaultStore
{
    public static string VaultPath => Path.Combine(AppPaths.Root, "passwords.vault");
    static string KeyPath => Path.Combine(AppPaths.Root, "passwords.key");
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("LBVAULT1");

    static byte[] Entropy()
    {
        if (File.Exists(KeyPath)) { var k = File.ReadAllBytes(KeyPath); if (k.Length == 32) return k; }
        var n = new byte[32]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(n);
        File.WriteAllBytes(KeyPath, n);
        return n;
    }

    public static bool Exists => File.Exists(VaultPath);

    public static void Save(List<VaultEntry> entries)
    {
        var plain = Encoding.UTF8.GetBytes(VaultCore.ToJson(entries));
        try
        {
            var enc = ProtectedData.Protect(plain, Entropy(), DataProtectionScope.CurrentUser);
            var all = new byte[Magic.Length + enc.Length];
            Buffer.BlockCopy(Magic, 0, all, 0, Magic.Length); Buffer.BlockCopy(enc, 0, all, Magic.Length, enc.Length);
            var tmp = VaultPath + ".tmp"; File.WriteAllBytes(tmp, all);
            if (File.Exists(VaultPath)) File.Delete(VaultPath);
            File.Move(tmp, VaultPath);
        }
        finally { Array.Clear(plain, 0, plain.Length); }
    }

    public static List<VaultEntry> Load()
    {
        if (!File.Exists(VaultPath)) return new List<VaultEntry>();
        var all = File.ReadAllBytes(VaultPath);
        if (all.Length < Magic.Length || !Magic.SequenceEqual(all.Take(Magic.Length))) throw new InvalidDataException("passwords.vault is not a Lean Browser vault");
        var enc = all.Skip(Magic.Length).ToArray();
        var plain = ProtectedData.Unprotect(enc, Entropy(), DataProtectionScope.CurrentUser);
        try { return VaultCore.FromJson(Encoding.UTF8.GetString(plain)); }
        finally { Array.Clear(plain, 0, plain.Length); }
    }
}

/// <summary>Windows sign-in check: CredUIPromptForWindowsCredentials (current user only), unpack, LogonUser.
/// If the account has no password, or LogonUser refuses because of account restrictions (PIN-only / Microsoft account),
/// the credential prompt's own successful result for the current user is accepted. Every outcome is logged without any secret.</summary>
static class WinSignIn
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CREDUI_INFO { public int cbSize; public IntPtr hwndParent; public string pszMessageText; public string pszCaptionText; public IntPtr hbmBanner; }
    [DllImport("credui.dll", CharSet = CharSet.Unicode)] static extern int CredUIPromptForWindowsCredentialsW(ref CREDUI_INFO info, int authError, ref uint authPackage, IntPtr inBuffer, uint inSize, out IntPtr outBuffer, out uint outSize, ref bool save, uint flags);
    [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredUnPackAuthenticationBufferW(uint flags, IntPtr buffer, uint size, StringBuilder user, ref int userLen, StringBuilder domain, ref int domainLen, StringBuilder password, ref int passwordLen);
    [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr p);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LogonUserW(string user, string? domain, string password, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    const uint CREDUIWIN_ENUMERATE_CURRENT_USER = 0x200;
    const int LOGON32_LOGON_INTERACTIVE = 2, LOGON32_PROVIDER_DEFAULT = 0;
    const int ERROR_ACCOUNT_RESTRICTION = 1327, ERROR_INVALID_LOGON_HOURS = 1328, ERROR_INVALID_WORKSTATION = 1329, ERROR_LOGON_TYPE_NOT_GRANTED = 1385;

    /// <summary>Shows the Windows prompt owned by the given window. Returns true only if the current Windows user was verified.</summary>
    public static bool Verify(IWin32Window? owner, string reason)
    {
        Diag.Log("passwords", "sign-in prompt shown (" + reason + ")");
        var info = new CREDUI_INFO { cbSize = Marshal.SizeOf(typeof(CREDUI_INFO)), hwndParent = owner?.Handle ?? IntPtr.Zero, pszCaptionText = "Lean Browser - Sign in", pszMessageText = reason };
        uint package = 0; bool save = false;
        IntPtr buf; uint size;
        int rc;
        try { rc = CredUIPromptForWindowsCredentialsW(ref info, 0, ref package, IntPtr.Zero, 0, out buf, out size, ref save, CREDUIWIN_ENUMERATE_CURRENT_USER); }
        catch (Exception ex) { Diag.Log("passwords", "sign-in prompt unavailable: " + ex.GetType().Name + ": " + ex.Message, DiagLevel.Error); return false; }
        if (rc == 1223) { Diag.Log("passwords", "sign-in cancelled", DiagLevel.Warn); return false; }
        if (rc != 0) { Diag.Log("passwords", "sign-in prompt failed, code " + rc, DiagLevel.Error); return false; }
        var user = new StringBuilder(512); var domain = new StringBuilder(512); var pass = new StringBuilder(512);
        try
        {
            int ul = user.Capacity, dl = domain.Capacity, pl = pass.Capacity;
            if (!CredUnPackAuthenticationBufferW(0, buf, size, user, ref ul, domain, ref dl, pass, ref pl))
            { Diag.Log("passwords", "sign-in: couldn't read the credential (Win32 " + Marshal.GetLastWin32Error() + "), e.g. a PIN/Hello credential in a form that can't be unpacked", DiagLevel.Warn); return false; }
            var me = System.Security.Principal.WindowsIdentity.GetCurrent().Name ?? "";
            var entered = (domain.Length > 0 ? domain + "\\" : "") + user;
            bool sameUser = SameAccount(entered, me);
            IntPtr token;
            bool ok = LogonUserW(user.ToString(), domain.Length > 0 ? domain.ToString() : null, pass.ToString(), LOGON32_LOGON_INTERACTIVE, LOGON32_PROVIDER_DEFAULT, out token);
            int err = ok ? 0 : Marshal.GetLastWin32Error();
            if (ok) CloseHandle(token);
            if (ok && sameUser) { Diag.Log("passwords", "sign-in OK (Windows password verified)", DiagLevel.Ok); return true; }
            if (ok && !sameUser) { Diag.Log("passwords", "sign-in refused: the verified account is not the current Windows user", DiagLevel.Warn); return false; }
            if (sameUser && (pass.Length == 0 || err == ERROR_ACCOUNT_RESTRICTION || err == ERROR_LOGON_TYPE_NOT_GRANTED || err == ERROR_INVALID_LOGON_HOURS || err == ERROR_INVALID_WORKSTATION))
            {
                Diag.Log("passwords", "sign-in accepted on the Windows prompt's own verification for the current user (LogonUser " + (pass.Length == 0 ? "not usable: no password" : "refused with code " + err) + ", e.g. PIN-only or Microsoft account)", DiagLevel.Warn);
                return true;
            }
            Diag.Log("passwords", "sign-in failed (LogonUser error " + err + (sameUser ? "" : ", different account") + ")", DiagLevel.Warn);
            return false;
        }
        finally
        {
            for (int i = 0; i < pass.Length; i++) pass[i] = '\0';
            for (int i = 0; i < buf.ToInt64() + size - buf.ToInt64(); i++) Marshal.WriteByte(buf, i, 0);
            CoTaskMemFree(buf);
        }
    }

    static bool SameAccount(string entered, string current)
    {
        string U(string s) { int i = s.LastIndexOf('\\'); return (i >= 0 ? s.Substring(i + 1) : s).Trim().ToLowerInvariant(); }
        return U(entered) == U(current) || entered.Trim().ToLowerInvariant() == current.Trim().ToLowerInvariant();
    }
}
