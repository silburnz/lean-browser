using System.Text.RegularExpressions;

namespace LeanBrowser.Core;

/// <summary>
/// uBO/ABP-syntax filter engine in plain C#. Network rules: ||host^ anchors, |start/end| anchors, * wildcards,
/// ^ separators, /regex/, @@ exceptions, $important, $third-party/$first-party, $domain=, resource types,
/// $document allowlists, $redirect (treated as block). Cosmetic rules: generic ## and site-specific a.com##sel,
/// #@# exceptions, $generichide / $elemhide. Not supported (skipped): scriptlets (##+js), procedural (#?#),
/// $removeparam, $csp, $replace, HTML filters (##^). Rules are bucketed by token so a check is a few lookups.
/// </summary>
public sealed class FilterEngine : IRequestFilter
{
    sealed class Rule
    {
        public string Pattern = "";
        public string Lit = ""; // longest literal run, for a quick IndexOf reject
        public bool HostAnchor, StartAnchor, EndAnchor, Exception, Important, MatchCase;
        public Regex? Re;
        public int ThirdParty; // 0 any, 1 third-party only, -1 first-party only
        public string[]? IncDomains, ExcDomains;
        public uint Types;      // 0 = all non-document types
        public uint NotTypes;
        public bool Document, GenericHide, ElemHide;
    }

    const uint TAll = 0xFFFF;
    static uint TypeBit(RequestKind k) => 1u << (int)k;

    readonly Dictionary<string, List<Rule>> _block = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<Rule>> _allow = new(StringComparer.Ordinal);
    readonly List<Rule> _blockAny = new(), _allowAny = new();
    readonly List<Rule> _docAllow = new();
    readonly HashSet<string> _blockHosts = new(StringComparer.Ordinal); // plain ||host^ rules, the bulk of every list
    readonly HashSet<string> _allowHosts = new(StringComparer.Ordinal);
    public int UntokenizedRuleCount => _blockAny.Count + _allowAny.Count; // @@...$document / $generichide / $elemhide
    readonly HashSet<string> _genericHide = new(StringComparer.Ordinal);
    readonly HashSet<string> _genericExceptions = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<string>> _specificHide = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, HashSet<string>> _specificExceptions = new(StringComparer.OrdinalIgnoreCase);
    public int NetworkRuleCount { get; private set; }
    public int CosmeticRuleCount { get; private set; }

    public void Load(string listText)
    {
        foreach (var raw in (listText ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '!' || line[0] == '[') continue;
            try { AddLine(line); } catch { /* skip malformed rule */ }
        }
    }

    void AddLine(string line)
    {
        int cos = CosmeticSep(line, out int sepLen, out bool exc);
        if (cos == -2) return; // scriptlet / HTML filter: unsupported
        if (cos >= 0) { AddCosmetic(line.Substring(0, cos), line.Substring(cos + sepLen), exc); return; }
        if (line.Contains("#?#") || line.Contains("#$#") || line.Contains("#%#") || line.Contains("#@?#") || line.Contains("#@$#")) return;
        // hosts-file lines
        if (line.StartsWith("0.0.0.0 ") || line.StartsWith("127.0.0.1 "))
        {
            var h = line.Substring(line.IndexOf(' ') + 1).Trim();
            int sp = h.IndexOfAny(new[] { ' ', '\t', '#' }); if (sp > 0) h = h.Substring(0, sp);
            if (h.Contains('.') && h != "localhost") line = "||" + h + "^"; else return;
        }
        AddNetwork(line);
    }

    static int CosmeticSep(string line, out int len, out bool exception)
    {
        exception = false; len = 2;
        int i = line.IndexOf("#@#", StringComparison.Ordinal);
        if (i >= 0) { exception = true; len = 3; return i; }
        i = line.IndexOf("##", StringComparison.Ordinal);
        if (i < 0) return -1;
        // ##+js(...) scriptlets and ##^ HTML filters are not supported
        if (line.Length > i + 2 && (line[i + 2] == '+' || line[i + 2] == '^')) { len = -1; return -2; }
        return i;
    }

    void AddCosmetic(string domains, string selector, bool exception)
    {
        if (selector.Length == 0 || selector.Contains(":-abp-") || selector.Contains(":has-text(") || selector.Contains(":upward(")
            || selector.Contains(":xpath(") || selector.Contains(":matches-") || selector.Contains(":style(") || selector.Contains(":remove(")
            || selector.Contains(":min-text-length(") || selector.Contains(":watch-attr(") || selector.Contains(":others(")) return;
        CosmeticRuleCount++;
        if (domains.Length == 0)
        {
            if (exception) _genericExceptions.Add(selector); else _genericHide.Add(selector);
            return;
        }
        foreach (var d0 in domains.Split(','))
        {
            var d = d0.Trim().ToLowerInvariant();
            if (d.Length == 0) continue;
            if (d[0] == '~') { Add(_specificExceptions, d.Substring(1), selector); continue; }
            if (exception) Add(_specificExceptions, d, selector);
            else
            {
                if (!_specificHide.TryGetValue(d, out var l)) _specificHide[d] = l = new List<string>();
                l.Add(selector);
            }
        }
        static void Add(Dictionary<string, HashSet<string>> map, string d, string s)
        { if (!map.TryGetValue(d, out var set)) map[d] = set = new HashSet<string>(StringComparer.Ordinal); set.Add(s); }
    }

    void AddNetwork(string line)
    {
        var r = new Rule();
        if (line.StartsWith("@@")) { r.Exception = true; line = line.Substring(2); }
        string pattern = line;
        // options
        int dollar = FindOptionsDollar(line);
        if (dollar >= 0)
        {
            pattern = line.Substring(0, dollar);
            foreach (var o0 in line.Substring(dollar + 1).Split(','))
            {
                var o = o0.Trim();
                bool neg = o.StartsWith("~"); var name = neg ? o.Substring(1) : o;
                string? val = null; int eq = name.IndexOf('='); if (eq >= 0) { val = name.Substring(eq + 1); name = name.Substring(0, eq); }
                switch (name)
                {
                    case "third-party": case "3p": r.ThirdParty = neg ? -1 : 1; break;
                    case "first-party": case "1p": r.ThirdParty = neg ? 1 : -1; break;
                    case "important": r.Important = true; break;
                    case "match-case": r.MatchCase = true; break;
                    case "domain": case "from":
                        var inc = new List<string>(); var exc = new List<string>();
                        foreach (var d in (val ?? "").Split('|')) { if (d.StartsWith("~")) exc.Add(d.Substring(1).ToLowerInvariant()); else if (d.Length > 0) inc.Add(d.ToLowerInvariant()); }
                        if (inc.Count > 0) r.IncDomains = inc.ToArray(); if (exc.Count > 0) r.ExcDomains = exc.ToArray();
                        break;
                    case "document": case "doc": if (r.Exception) r.Document = true; else Type(r, RequestKind.Document, neg); break;
                    case "generichide": case "ghide": r.GenericHide = true; break;
                    case "elemhide": case "ehide": r.ElemHide = true; break;
                    case "script": Type(r, RequestKind.Script, neg); break;
                    case "image": Type(r, RequestKind.Image, neg); break;
                    case "stylesheet": case "css": Type(r, RequestKind.Stylesheet, neg); break;
                    case "xmlhttprequest": case "xhr": Type(r, RequestKind.Xhr, neg); break;
                    case "subdocument": case "frame": Type(r, RequestKind.Subdocument, neg); break;
                    case "media": Type(r, RequestKind.Media, neg); break;
                    case "font": Type(r, RequestKind.Font, neg); break;
                    case "ping": case "beacon": Type(r, RequestKind.Ping, neg); break;
                    case "websocket": Type(r, RequestKind.WebSocket, neg); break;
                    case "other": case "object": Type(r, RequestKind.Other, neg); break;
                    case "all": r.Types = TAll; break;
                    case "redirect": case "redirect-rule": case "rewrite": case "empty": case "mp4": break; // block instead of redirect
                    case "popup": case "popunder": return;                     // popups handled elsewhere
                    case "csp": case "removeparam": case "queryprune": case "replace": case "header": case "permissions":
                    case "uritransform": case "urlskip": case "cname": case "badfilter": case "to": case "method": case "denyallow": case "strict1p": case "strict3p":
                        return;                                                // unsupported: skip rule entirely
                    case "elemhide-": case "specifichide": case "shide": case "genericblock": case "content": case "inline-script": case "inline-font":
                        return;
                    default: break;
                }
            }
        }
        if (r.GenericHide || r.ElemHide || r.Document) { if (!r.Exception) return; SetPattern(r, pattern); _docAllow.Add(r); NetworkRuleCount++; return; }
        if (r.Types == 0 && r.NotTypes != 0) r.Types = TAll & ~r.NotTypes;
        else if (r.Types != 0 && r.NotTypes != 0) r.Types &= ~r.NotTypes;
        SetPattern(r, pattern);
        if (r.Pattern.Length == 0 && r.Re == null && r.IncDomains == null) return; // would match everything
        if (dollar < 0 && r.HostAnchor && r.Re == null && !r.EndAnchor && IsPlainHost(r.Pattern))
        {
            (r.Exception ? _allowHosts : _blockHosts).Add(r.Pattern.Substring(0, r.Pattern.Length - 1));
            NetworkRuleCount++;
            return;
        }
        var key = TokenKey(r);
        var map = r.Exception ? _allow : _block;
        if (key == null) (r.Exception ? _allowAny : _blockAny).Add(r);
        else { if (!map.TryGetValue(key, out var l)) map[key] = l = new List<Rule>(); l.Add(r); }
        NetworkRuleCount++;
    }

    // "example.com^" : host labels then a single trailing separator
    static bool IsPlainHost(string p)
    {
        if (p.Length < 4 || p[p.Length - 1] != '^') return false;
        for (int i = 0; i < p.Length - 1; i++) { char c = p[i]; if (!(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_')) return false; }
        return p.IndexOf('.') > 0;
    }

    static bool HostIn(HashSet<string> set, string host)
    {
        if (set.Count == 0) return false;
        for (var h = host; h.Length > 0;)
        {
            if (set.Contains(h)) return true;
            int d = h.IndexOf('.'); if (d < 0) break; h = h.Substring(d + 1);
        }
        return false;
    }

    static void Type(Rule r, RequestKind k, bool neg) { if (neg) r.NotTypes |= TypeBit(k); else r.Types |= TypeBit(k); }

    static int FindOptionsDollar(string line)
    {
        if (line.StartsWith("/") && line.LastIndexOf('/') > 0)
        {
            int last = line.LastIndexOf("/$", StringComparison.Ordinal);
            return last > 0 ? last + 1 : -1;
        }
        return line.LastIndexOf('$');
    }

    static void SetPattern(Rule r, string p)
    {
        if (p.Length > 2 && p[0] == '/' && p[p.Length - 1] == '/')
        {
            r.Re = new Regex(p.Substring(1, p.Length - 2), (r.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant | RegexOptions.Compiled);
            return;
        }
        if (p.StartsWith("||")) { r.HostAnchor = true; p = p.Substring(2); }
        else if (p.StartsWith("|")) { r.StartAnchor = true; p = p.Substring(1); }
        if (p.EndsWith("|")) { r.EndAnchor = true; p = p.Substring(0, p.Length - 1); }
        while (p.StartsWith("*") && !r.HostAnchor && !r.StartAnchor) p = p.Substring(1);
        while (p.EndsWith("*") && !r.EndAnchor) p = p.Substring(0, p.Length - 1);
        r.Pattern = r.MatchCase ? p : p.ToLowerInvariant();
        string best = ""; int st = 0;
        for (int i = 0; i <= r.Pattern.Length; i++)
        {
            if (i == r.Pattern.Length || r.Pattern[i] == '*' || r.Pattern[i] == '^')
            { if (i - st > best.Length) best = r.Pattern.Substring(st, i - st); st = i + 1; }
        }
        r.Lit = best;
    }

    // Alphanumeric runs (>=3 chars) not next to a wildcard; the rarest one so far is used as the bucket key.
    string? TokenKey(Rule r)
    {
        if (r.Re != null) return null;
        var p = r.Pattern; int i = 0; var map = r.Exception ? _allow : _block;
        string? best = null; int bestCount = int.MaxValue;
        void Consider(string t)
        {
            if (r.MatchCase) t = t.ToLowerInvariant();
            int n = map.TryGetValue(t, out var l) ? l.Count : 0;
            if (CommonTokens.Contains(t)) n += 100000;
            if (n < bestCount || (n == bestCount && t.Length > best!.Length)) { best = t; bestCount = n; }
        }
        while (i < p.Length)
        {
            if (!IsTokChar(p[i])) { i++; continue; }
            int s = i; while (i < p.Length && IsTokChar(p[i])) i++;
            bool starBefore = s > 0 && p[s - 1] == '*'; bool starAfter = i < p.Length && p[i] == '*';
            bool atStartUnanchored = s == 0 && !r.HostAnchor && !r.StartAnchor;
            bool atEndUnanchored = i == p.Length && !r.EndAnchor;
            if (starBefore || starAfter || atStartUnanchored || atEndUnanchored || i - s < 3) continue;
            Consider(p.Substring(s, i - s));
        }
        // Host-anchored rules: the host label at pattern start is a full token at a '.' boundary, so it's safe too.
        if (best == null && r.HostAnchor)
        {
            int e = 0; while (e < p.Length && IsTokChar(p[e])) e++;
            if (e >= 3 && e < p.Length && p[e] != '*') Consider(p.Substring(0, e));
        }
        return best;
    }

    static readonly HashSet<string> CommonTokens = new(StringComparer.Ordinal) { "http", "https", "www", "com", "net", "org", "html", "php", "githubusercontent", "raw", "refs", "heads", "main", "master", "blob", "download", "releases" };

    static bool IsTokChar(char c) => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '%' || (c >= 'A' && c <= 'Z');

    static IEnumerable<string> UrlTokens(string lowerUrl)
    {
        int i = 0;
        while (i < lowerUrl.Length)
        {
            if (!IsTokChar(lowerUrl[i])) { i++; continue; }
            int s = i; while (i < lowerUrl.Length && IsTokChar(lowerUrl[i])) i++;
            if (i - s >= 3) yield return lowerUrl.Substring(s, i - s);
        }
    }

    public bool ShouldBlock(string url, string sourceUrl, RequestKind kind) => Check(url, sourceUrl, kind) == Verdict.Block;

    public enum Verdict { Allow, Block, Exception }

    public Verdict Check(string url, string sourceUrl, RequestKind kind)
    {
        if (kind == RequestKind.Document) return Verdict.Allow;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https" && u.Scheme != "ws" && u.Scheme != "wss")) return Verdict.Allow;
        string srcHost = Uri.TryCreate(sourceUrl ?? "", UriKind.Absolute, out var su) ? su.Host.ToLowerInvariant() : "";
        if (srcHost.Length > 0 && IsPageAllowlisted(sourceUrl!)) return Verdict.Exception;
        var lower = url.ToLowerInvariant();
        var host = u.Host.ToLowerInvariant();
        int hostStart = lower.IndexOf("://", StringComparison.Ordinal) + 3;
        bool third = srcHost.Length > 0 && BaseDomain(srcHost) != BaseDomain(host);
        var ctx = new Ctx(url, lower, host, hostStart, srcHost, third, TypeBit(kind));

        Rule? block = FindMatch(_block, _blockAny, ctx, importantOnly: false);
        bool hostBlock = block == null && HostIn(_blockHosts, host);
        if (block == null && !hostBlock) return Verdict.Allow;
        if (block != null && block.Important) return Verdict.Block;
        if (HostIn(_allowHosts, host)) return Verdict.Exception;
        var allow = FindMatch(_allow, _allowAny, ctx, importantOnly: false);
        if (allow != null) return Verdict.Exception;
        // an $important block elsewhere still wins over exceptions
        return Verdict.Block;
    }

    readonly struct Ctx
    {
        public readonly string Url, Lower, Host, SrcHost; public readonly int HostStart; public readonly bool Third; public readonly uint Type;
        public Ctx(string url, string lower, string host, int hostStart, string src, bool third, uint type)
        { Url = url; Lower = lower; Host = host; HostStart = hostStart; SrcHost = src; Third = third; Type = type; }
    }

    Rule? FindMatch(Dictionary<string, List<Rule>> map, List<Rule> any, in Ctx c, bool importantOnly)
    {
        Rule? found = null;
        foreach (var t in UrlTokens(c.Lower))
        {
            if (!map.TryGetValue(t, out var list)) continue;
            foreach (var r in list) if (Matches(r, c)) { if (r.Important) return r; found ??= r; }
        }
        foreach (var r in any) if (Matches(r, c)) { if (r.Important) return r; found ??= r; }
        return found;
    }

    static bool Matches(Rule r, in Ctx c)
    {
        uint types = r.Types == 0 ? TAll & ~TypeBit(RequestKind.Document) : r.Types;
        if ((types & c.Type) == 0) return false;
        if (r.ThirdParty == 1 && !c.Third) return false;
        if (r.ThirdParty == -1 && c.Third) return false;
        if (r.IncDomains != null && !DomainIn(c.SrcHost, r.IncDomains)) return false;
        if (r.ExcDomains != null && DomainIn(c.SrcHost, r.ExcDomains)) return false;
        if (r.Re != null) return r.Re.IsMatch(c.Url);
        var s = r.MatchCase ? c.Url : c.Lower;
        if (r.Lit.Length > 0 && s.IndexOf(r.Lit, StringComparison.Ordinal) < 0) return false;
        if (r.StartAnchor) return MatchAt(r.Pattern, 0, s, 0, r.EndAnchor);
        if (r.HostAnchor)
        {
            int hostEnd = c.HostStart + c.Host.Length;
            for (int p = c.HostStart; p < hostEnd; p++)
                if ((p == c.HostStart || s[p - 1] == '.') && MatchAt(r.Pattern, 0, s, p, r.EndAnchor)) return true;
            return false;
        }
        for (int p = 0; p < s.Length; p++) if (MatchAt(r.Pattern, 0, s, p, r.EndAnchor)) return true;
        return r.Pattern.Length == 0;
    }

    static bool IsSep(char ch) => !(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.' || ch == '%');

    /// <summary>Match pattern[pi..] against s[si..]; '*' any run, '^' a separator or end of string.</summary>
    static bool MatchAt(string pat, int pi, string s, int si, bool endAnchor)
    {
        while (pi < pat.Length)
        {
            char pc = pat[pi];
            if (pc == '*')
            {
                pi++;
                if (pi == pat.Length) return true;
                for (int k = si; k <= s.Length; k++) if (MatchAt(pat, pi, s, k, endAnchor)) return true;
                return false;
            }
            if (pc == '^')
            {
                if (si == s.Length) { pi++; continue; }
                if (!IsSep(s[si])) return false;
                pi++; si++; continue;
            }
            if (si >= s.Length || s[si] != pc) return false;
            pi++; si++;
        }
        return !endAnchor || si == s.Length;
    }

    static bool DomainIn(string host, string[] domains)
    {
        if (host.Length == 0) return false;
        foreach (var d in domains)
            if (host == d || host.EndsWith("." + d, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Rough registrable domain (last two labels, three for common 2nd-level ccTLDs such as co.uk).</summary>
    public static string BaseDomain(string host)
    {
        var parts = host.Split('.');
        if (parts.Length <= 2) return host;
        var sl = parts[parts.Length - 2];
        bool cc = parts[parts.Length - 1].Length == 2 && (sl == "co" || sl == "com" || sl == "org" || sl == "net" || sl == "ac" || sl == "gov" || sl == "ltd" || sl == "plc" || sl == "me" || sl == "nhs" || sl == "sch");
        int keep = cc ? 3 : 2;
        return string.Join(".", parts, parts.Length - keep, keep);
    }

    bool IsPageAllowlisted(string pageUrl) => DocRule(pageUrl, r => r.Document);

    bool DocRule(string pageUrl, Func<Rule, bool> which)
    {
        if (_docAllow.Count == 0 || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var u)) return false;
        var lower = pageUrl.ToLowerInvariant(); var host = u.Host.ToLowerInvariant();
        var c = new Ctx(pageUrl, lower, host, lower.IndexOf("://", StringComparison.Ordinal) + 3, host, false, TAll);
        foreach (var r in _docAllow)
        {
            if (!which(r)) continue;
            if (r.IncDomains != null && !DomainIn(host, r.IncDomains)) continue;
            if (r.Re != null ? r.Re.IsMatch(pageUrl) : MatchUrlOnly(r, c)) return true;
        }
        return false;
    }

    static bool MatchUrlOnly(Rule r, in Ctx c)
    {
        var s = c.Lower;
        if (r.StartAnchor) return MatchAt(r.Pattern, 0, s, 0, r.EndAnchor);
        if (r.HostAnchor)
        {
            int hostEnd = c.HostStart + c.Host.Length;
            for (int p = c.HostStart; p < hostEnd; p++)
                if ((p == c.HostStart || s[p - 1] == '.') && MatchAt(r.Pattern, 0, s, p, r.EndAnchor)) return true;
            return false;
        }
        for (int p = 0; p < s.Length; p++) if (MatchAt(r.Pattern, 0, s, p, r.EndAnchor)) return true;
        return false;
    }

    /// <summary>CSS to inject for a page: site-specific selectors, plus generic ones unless $generichide applies.</summary>
    public string CosmeticCss(string pageUrl, bool includeGeneric)
    {
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var u)) return "";
        if (DocRule(pageUrl, r => r.ElemHide) || IsPageAllowlisted(pageUrl)) return "";
        var host = u.Host.ToLowerInvariant();
        var exceptions = new HashSet<string>(_genericExceptions, StringComparer.Ordinal);
        var selectors = new List<string>();
        for (var h = host; h.Length > 0;)
        {
            if (_specificExceptions.TryGetValue(h, out var ex)) exceptions.UnionWith(ex);
            int d = h.IndexOf('.'); if (d < 0) break; h = h.Substring(d + 1);
        }
        for (var h = host; h.Length > 0;)
        {
            if (_specificHide.TryGetValue(h, out var l)) foreach (var s in l) if (!exceptions.Contains(s)) selectors.Add(s);
            int d = h.IndexOf('.'); if (d < 0) break; h = h.Substring(d + 1);
        }
        if (includeGeneric && !DocRule(pageUrl, r => r.GenericHide))
            foreach (var s in _genericHide) if (!exceptions.Contains(s)) selectors.Add(s);
        if (selectors.Count == 0) return "";
        // One rule per selector, so a selector Chromium doesn't understand only drops itself.
        var sb = new System.Text.StringBuilder(selectors.Count * 40);
        foreach (var s in selectors) sb.Append(s).Append("{display:none!important}\n");
        return sb.ToString();
    }
}
