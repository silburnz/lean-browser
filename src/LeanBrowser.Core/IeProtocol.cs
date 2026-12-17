namespace LeanBrowser.Core;

/// <summary>
/// Line protocol between Lean Browser (64-bit) and its 32-bit IE mode helper (LeanBrowser.IeHost.exe), over the helper's
/// stdin/stdout. One message per line: a command word, then tab-separated arguments with \ \t \r \n escaped.
/// Browser to helper: nav, back, fwd, reload, fsexit, fsfit, focus, quit. Helper to browser: hwnd, state, loaded, never, fs, key, log.
/// </summary>
public static class IeProtocol
{
    public static string Encode(string cmd, params string[] args)
        => args.Length == 0 ? cmd : cmd + " " + string.Join("\t", args.Select(Escape));

    public static (string Cmd, string[] Args) Decode(string? line)
    {
        if (string.IsNullOrEmpty(line)) return ("", new string[0]);
        var l = line!.TrimEnd('\r');
        int sp = l.IndexOf(' ');
        if (sp < 0) return (l, new string[0]);
        return (l.Substring(0, sp), l.Substring(sp + 1).Split('\t').Select(Unescape).ToArray());
    }

    public static string Escape(string? s) => (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");

    public static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new System.Text.StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '\\' || i == s.Length - 1) { sb.Append(c); continue; }
            char n = s[++i];
            sb.Append(n switch { 't' => '\t', 'r' => '\r', 'n' => '\n', _ => n });
        }
        return sb.ToString();
    }

    /// <summary>Keys the helper hands back to the browser window (as WinForms Keys values) so tab shortcuts still work
    /// while the IE page has the keyboard: Esc, F5, F6, F11, Ctrl+T/W/N/L/Tab/F4, Ctrl+Shift+T/N/Tab.</summary>
    public static bool ForwardKey(int keys)
    {
        const int Ctrl = 0x20000, Shift = 0x10000, Alt = 0x40000;
        int code = keys & 0xFFFF; bool ctrl = (keys & Ctrl) != 0, shift = (keys & Shift) != 0, alt = (keys & Alt) != 0;
        if (alt) return false;
        if (!ctrl && !shift) return code is 0x1B or 0x74 or 0x75 or 0x7A; // Esc, F5, F6, F11
        if (ctrl && !shift) return code is 0x54 or 0x57 or 0x4E or 0x4C or 0x09 or 0x73; // T W N L Tab F4
        if (ctrl && shift) return code is 0x54 or 0x4E or 0x09; // reopen closed tab, private window, previous tab
        return false;
    }
}
