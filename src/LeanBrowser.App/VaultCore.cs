using System.Text;

namespace LeanBrowser.App;

sealed class VaultEntry
{
    public string Id = Guid.NewGuid().ToString("N");
    public string Host = "";
    public string Username = "";
    public string Password = "";
    public string Updated = "";
}

/// <summary>Pure vault logic (no Windows APIs): host matching, entry merge, JSON and the locked/unlocked session state. Unit-tested.</summary>
static class VaultCore
{
    /// <summary>Host key used for matching: lower case, no leading "www.", no port.</summary>
    public static string HostKey(string urlOrHost)
    {
        var s = (urlOrHost ?? "").Trim();
        if (s.Length == 0) return "";
        if (Uri.TryCreate(s, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host)) s = u.Host;
        else { int i = s.IndexOf('/'); if (i >= 0) s = s.Substring(0, i); int c = s.LastIndexOf(':'); if (c > 0 && s.IndexOf(':') == c) s = s.Substring(0, c); }
        s = s.ToLowerInvariant().TrimEnd('.');
        return s.StartsWith("www.") ? s.Substring(4) : s;
    }

    /// <summary>Entries that may be filled on this page: same host key only (never a parent/child domain).</summary>
    public static List<VaultEntry> Matches(IEnumerable<VaultEntry> entries, string url)
    {
        var k = HostKey(url);
        if (k.Length == 0 || !(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))) return new List<VaultEntry>();
        return entries.Where(e => HostKey(e.Host) == k).ToList();
    }

    /// <summary>Adds or updates the login for host+username. Returns "saved" or "updated".</summary>
    public static string Upsert(List<VaultEntry> entries, string host, string username, string password)
    {
        var k = HostKey(host);
        var e = entries.FirstOrDefault(x => HostKey(x.Host) == k && x.Username == username);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        if (e == null) { entries.Add(new VaultEntry { Host = k, Username = username, Password = password, Updated = stamp }); return "saved"; }
        e.Password = password; e.Updated = stamp; return "updated";
    }

    public static bool Exists(IEnumerable<VaultEntry> entries, string host, string username, string password)
    {
        var k = HostKey(host);
        return entries.Any(x => HostKey(x.Host) == k && x.Username == username && x.Password == password);
    }

    public static string ToJson(List<VaultEntry> entries)
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (i > 0) sb.Append(',');
            sb.Append("{\"id\":").Append(Q(e.Id)).Append(",\"host\":").Append(Q(e.Host)).Append(",\"username\":").Append(Q(e.Username))
              .Append(",\"password\":").Append(Q(e.Password)).Append(",\"updated\":").Append(Q(e.Updated)).Append('}');
        }
        return sb.Append(']').ToString();
    }

    static string Q(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in s ?? "")
        {
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    /// <summary>Reads the array of flat string objects written by ToJson.</summary>
    public static List<VaultEntry> FromJson(string json)
    {
        var list = new List<VaultEntry>();
        int i = 0; json ??= "";
        while (true)
        {
            int open = json.IndexOf('{', i);
            if (open < 0) break;
            var fields = new Dictionary<string, string>();
            i = open + 1;
            while (i < json.Length)
            {
                while (i < json.Length && (json[i] == ',' || char.IsWhiteSpace(json[i]))) i++;
                if (i >= json.Length || json[i] == '}') { i++; break; }
                var key = ReadString(json, ref i);
                while (i < json.Length && (json[i] == ':' || char.IsWhiteSpace(json[i]))) i++;
                var val = i < json.Length && json[i] == '"' ? ReadString(json, ref i) : "";
                fields[key] = val;
            }
            string S(string k) => fields.TryGetValue(k, out var v) ? v : "";
            var e = new VaultEntry { Host = S("host"), Username = S("username"), Password = S("password"), Updated = S("updated") };
            if (S("id").Length > 0) e.Id = S("id");
            list.Add(e);
        }
        return list;
    }

    static string ReadString(string s, ref int i)
    {
        var sb = new StringBuilder();
        if (i >= s.Length || s[i] != '"') return "";
        i++;
        while (i < s.Length && s[i] != '"')
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char c = s[i + 1];
                if (c == 'u' && i + 5 < s.Length) { sb.Append((char)Convert.ToInt32(s.Substring(i + 2, 4), 16)); i += 6; continue; }
                sb.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c); i += 2; continue;
            }
            sb.Append(s[i]); i++;
        }
        i++;
        return sb.ToString();
    }
}

/// <summary>In-memory unlocked state. Locked at start; unlocked only by a successful sign-in; locked again by sign-out or idle timeout.</summary>
sealed class VaultSession
{
    List<VaultEntry>? _entries;
    public bool Unlocked => _entries != null;
    public List<VaultEntry> Entries => _entries ?? throw new InvalidOperationException("The password vault is locked.");
    public DateTime LastActivity = DateTime.Now;
    public event Action? Changed;

    public void Unlock(List<VaultEntry> entries) { _entries = entries; LastActivity = DateTime.Now; Changed?.Invoke(); }
    public void Lock() { if (_entries == null) return; foreach (var e in _entries) e.Password = ""; _entries = null; Changed?.Invoke(); }
    public void Touch() => LastActivity = DateTime.Now;
    /// <summary>True when auto-lock is on (minutes > 0) and the idle time has passed.</summary>
    public bool IdleExpired(DateTime now, int minutes) => Unlocked && minutes > 0 && (now - LastActivity).TotalMinutes >= minutes;
}
