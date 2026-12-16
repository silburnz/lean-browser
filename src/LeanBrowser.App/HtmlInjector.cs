using System.Text;
using System.Text.RegularExpressions;

namespace LeanBrowser.App;

/// <summary>
/// Streaming HTML rewriter for document-start injection: holds the response bytes only until it finds the page's first
/// script tag (or the end of head), puts our script element there carrying the same CSP nonce, then passes everything
/// else straight through. Byte offsets are found in a Latin-1 view so multi-byte UTF-8 content is never altered.
/// </summary>
sealed class HtmlInjector
{
    const int Limit = 512 * 1024; // give up looking after this much (page passes through unchanged)
    static readonly Encoding Latin1 = Encoding.GetEncoding(28591);
    static readonly Regex FirstScript = new(@"<script(?=[\s>])[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex HeadEnd = new(@"</head\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex BodyStart = new(@"<body(?=[\s>])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Nonce = new(@"\snonce\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Comment = new(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);

    readonly string _js;
    readonly MemoryStream _pending = new();
    readonly MemoryStream _out = new();
    long _outPos;
    bool _decided;
    public string Outcome { get; private set; } = "pending";

    public HtmlInjector(string htmlSafeJs) { _js = htmlSafeJs; }

    public bool HasOutput => _out.Length - _outPos > 0;

    public void Push(byte[] data, int count)
    {
        if (count <= 0) return;
        if (_decided) { Emit(data, 0, count); return; }
        _pending.Write(data, 0, count);
        TryDecide(false);
    }

    public void End() { if (!_decided) TryDecide(true); }

    public int Pull(byte[] buf, int offset, int count)
    {
        var src = _out.GetBuffer();
        int n = (int)Math.Min(count, _out.Length - _outPos);
        Array.Copy(src, _outPos, buf, offset, n);
        _outPos += n;
        if (_outPos == _out.Length) { _out.SetLength(0); _outPos = 0; }
        return n;
    }

    void Emit(byte[] b, int off, int n)
    {
        if (_outPos == _out.Length) { _out.SetLength(0); _outPos = 0; }
        _out.Seek(0, SeekOrigin.End);
        _out.Write(b, off, n);
    }

    void TryDecide(bool final)
    {
        var bytes = _pending.GetBuffer(); int len = (int)_pending.Length;
        var text = Latin1.GetString(bytes, 0, len);
        // blank out comments (same length) so a commented-out script tag isn't used
        var scan = Comment.Replace(text, m => new string(' ', m.Length));
        int open = scan.IndexOf("<!--", StringComparison.Ordinal); // a comment still being received: only look before it
        if (open >= 0) scan = scan.Substring(0, open);
        int at = -1; string nonce = ""; string where = "";
        var sm = FirstScript.Match(scan);
        var hm = HeadEnd.Match(scan);
        if (sm.Success && (!hm.Success || sm.Index < hm.Index))
        {
            at = sm.Index; where = "before the first script";
            var nm = Nonce.Match(sm.Value);
            if (nm.Success) nonce = nm.Groups[1].Success ? nm.Groups[1].Value : nm.Groups[2].Success ? nm.Groups[2].Value : nm.Groups[3].Value;
        }
        else if (hm.Success) { at = hm.Index; where = "before </head>"; }
        else if (final || len > Limit)
        {
            var bm = BodyStart.Match(scan);
            if (bm.Success) { at = bm.Index; where = "before <body>"; }
        }
        if (at < 0 && !final && len <= Limit) return; // keep collecting

        _decided = true;
        if (at < 0) { Outcome = "no insertion point found, page passed through"; Emit(bytes, 0, len); return; }
        // a script tag that would end up inside an unterminated tag/attribute can't happen: 'at' is always at a '<'
        var tag = "<script" + (nonce.Length > 0 ? " nonce=\"" + nonce.Replace("\"", "&quot;") + "\"" : "") + ">" + _js + "</script>";
        var tagBytes = Encoding.UTF8.GetBytes(tag);
        Emit(bytes, 0, at);
        Emit(tagBytes, 0, tagBytes.Length);
        Emit(bytes, at, len - at);
        Outcome = "injected " + where + (nonce.Length > 0 ? " (page's CSP nonce reused)" : "");
        _pending.SetLength(0);
    }

    /// <summary>Makes a script safe to place inside an HTML &lt;script&gt; element of any charset: pure ASCII (\uXXXX escapes are
    /// valid in JS strings, regexes, templates and identifiers), and no "&lt;/script" or "&lt;!--" that would end or confuse the element.</summary>
    public static string ForHtml(string js)
    {
        var sb = new StringBuilder(js.Length + 256);
        foreach (var c in js)
        {
            if (c < 128) sb.Append(c);
            else sb.Append("\\u").Append(((int)c).ToString("x4"));
        }
        return Regex.Replace(Regex.Replace(sb.ToString(), "</(script)", "<\\/$1", RegexOptions.IgnoreCase), "<!--", "<\\!--");
    }
}
