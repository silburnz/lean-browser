using System.Security.Cryptography;
using System.Text;

namespace LeanBrowser.Core;

/// <summary>Naming and wire format for single-instance Mutex + NamedPipe handoff (fixes CEF profile lock on second launch).</summary>
public static class SingleInstanceProtocol
{
    public static string UserHash(string userName)
    {
        var raw = Encoding.UTF8.GetBytes((userName ?? "default").Trim().ToLowerInvariant());
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(raw);
        var sb = new StringBuilder(16);
        for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
        return sb.ToString();
    }

    public static string MutexName(bool isStandard, string userName)
        => "Local\\LeanBrowser-" + (isStandard ? "Standard" : "Total") + "-" + UserHash(userName);

    public static string PipeName(bool isStandard, string userName)
        => "LeanBrowser-Pipe-" + (isStandard ? "Standard" : "Total") + "-" + UserHash(userName);

    /// <summary>Encodes CLI args for handoff. No URLs -> "new-window" (or "new-private-window").</summary>
    public static string Encode(IEnumerable<string> args)
    {
        var list = (args ?? Array.Empty<string>()).ToList();
        bool priv = list.Any(a => string.Equals(a, "--private", StringComparison.OrdinalIgnoreCase));
        var urls = list.Where(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal))
                       .Select(a => a.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim())
                       .Where(a => a.Length > 0).ToList();
        if (urls.Count == 0) return priv ? "new-private-window" : "new-window";
        return "open\t" + (priv ? "1" : "0") + "\t" + string.Join("\t", urls);
    }

    public static (bool IsPrivate, List<string> Urls) Decode(string? payload)
    {
        var line = (payload ?? "").Trim();
        if (line.Length == 0 || line == "new-window") return (false, new List<string>());
        if (line == "new-private-window") return (true, new List<string>());
        var parts = line.Split('\t');
        if (parts.Length >= 3 && parts[0] == "open")
        {
            bool priv = parts[1] == "1";
            var urls = parts.Skip(2).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
            return (priv, urls);
        }
        return (false, new List<string> { line });
    }
}
