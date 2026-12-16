using System.Text.RegularExpressions;

namespace LeanBrowser.App;

/// <summary>Removes personal data and secrets from text that goes into a diagnostics export. Same rules as
/// inject/ar/diagnostics.js (order numbers, postcodes, emails, phones, long numbers), plus international (+44) phone numbers written without spaces, URLs (query/hash dropped,
/// credentials hidden), secret-looking key=value pairs, and the Windows user name in paths. Pure: unit-tested.</summary>
static class Redact
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.Compiled;
    static readonly Regex Order = new(@"\b(CPM|ASC|CAMS|JOB|ORD|WO)[- ]?\d{4,}\b", O);
    static readonly Regex Postcode = new(@"\b[A-Z]{1,2}\d[A-Z\d]?\s*\d[A-Z]{2}\b", RegexOptions.Compiled); // upper case, like the JS rule
    static readonly Regex LongNum = new(@"\b\d{6,}\b", RegexOptions.Compiled);
    static readonly Regex Email = new(@"\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", O);
    static readonly Regex Phone = new(@"(?<!\w)(?:\+44|0)\d[\d\s-]{8,}\b", RegexOptions.Compiled);
    static readonly Regex Url = new(@"\b(https?|file)://[^\s""'<>]+", O);
    static readonly Regex Secret = new(@"\b(password|passwd|pwd|pass|token|secret|api[_-]?key|auth|authorization|credential|cookie|session[_-]?id)\b\s*[=:]\s*(""[^""]*""|'[^']*'|[^\s,;&]+)", O);
    static readonly Regex UserPath = new(@"([A-Za-z]:\\Users\\)([^\\\r\n]+)", O);

    /// <summary>Redacts one piece of text (no length limit, unlike the page script's 240-char snapshot).</summary>
    public static string Text(string? s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        var t = s!.Replace('\u00a0', ' ');
        t = Secret.Replace(t, m => m.Groups[1].Value + "=[secret]");
        t = Url.Replace(t, m => UrlText(m.Value));
        t = UserPath.Replace(t, m => m.Groups[1].Value + "[user]");
        return Plain(t);
    }

    static string Plain(string t) => LongNum.Replace(Phone.Replace(Email.Replace(Postcode.Replace(Order.Replace(t, "[order]"), "[postcode]"), "[email]"), "[phone]"), "[number]");

    /// <summary>Scheme + host + redacted path; query and hash removed; user:password@ removed.</summary>
    public static string UrlText(string raw)
    {
        try
        {
            var u = new Uri(raw, UriKind.Absolute);
            if (u.Scheme != "http" && u.Scheme != "https") return "[" + u.Scheme + "]";
            var cred = u.UserInfo.Length > 0 ? "[credentials]@" : "";
            return u.Scheme + "://" + cred + u.Host + (u.IsDefaultPort ? "" : ":" + u.Port) + Plain(u.AbsolutePath) + (u.Query.Length > 0 ? "?[query]" : "") + (u.Fragment.Length > 0 ? "#[hash]" : "");
        }
        catch { return Plain(raw); }
    }

    /// <summary>Settings for export: values of secret-looking keys are replaced, everything else redacted.</summary>
    public static string Settings(string settingsText)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var line in settingsText.Replace("\r", "").Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) { sb.Append(Text(line)).Append('\n'); continue; }
            var key = line.Substring(0, eq); var val = line.Substring(eq + 1);
            bool secret = Regex.IsMatch(key, @"password|passwd|pwd|token|secret|key|auth|credential|cookie|ntfyTopic", RegexOptions.IgnoreCase);
            sb.Append(key).Append('=').Append(secret ? "[secret]" : Text(val)).Append('\n');
        }
        return sb.ToString();
    }
}
