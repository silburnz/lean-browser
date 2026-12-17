using System.Runtime.InteropServices;
using System.Text;

namespace LeanBrowser.App;

/// <summary>P/Invoke wrapper for lbadblock.dll: Brave's adblock-rust (0.13.7) built as a 64-bit Windows DLL from 0.6.0 (x86_64-pc-windows-gnu; cdecl, UTF-8).
/// adblock-rust's engine is not thread-safe, so every call takes the engine's lock.
/// 0.6.1: ShouldBlock (hot path, called on every network request) reuses per-engine scratch buffers and pre-encoded resource
/// kinds so typical requests do zero managed heap allocations.</summary>
sealed class RustEngine : IDisposable
{
    const string Dll = "lbadblock.dll";
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr lb_version();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr lb_engine_new(byte[] lists);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr lb_engine_deserialize(byte[] data, UIntPtr len);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr lb_engine_serialize(IntPtr e, out UIntPtr len);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void lb_free_bytes(IntPtr p, UIntPtr len);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int lb_engine_use_resources(IntPtr e, byte[] json);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int lb_should_block(IntPtr e, byte[] url, byte[] source, byte[] kind);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr lb_check(IntPtr e, byte[] url, byte[] source, byte[] kind);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr lb_cosmetic(IntPtr e, byte[] url);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr lb_hidden_selectors(IntPtr e, byte[] classes, byte[] ids, byte[] exceptions);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void lb_free_string(IntPtr p);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void lb_engine_free(IntPtr e);

    static readonly Dictionary<string, byte[]> KindCache = new(StringComparer.Ordinal)
    {
        ["document"] = U("document"), ["sub_frame"] = U("sub_frame"), ["script"] = U("script"),
        ["stylesheet"] = U("stylesheet"), ["image"] = U("image"), ["media"] = U("media"),
        ["font"] = U("font"), ["xmlhttprequest"] = U("xmlhttprequest"), ["ping"] = U("ping"),
        ["csp_report"] = U("csp_report"), ["object"] = U("object"), ["other"] = U("other"),
    };
    static readonly byte[] EmptyZ = new byte[] { 0 };

    IntPtr _h;
    readonly object _lock = new();
    byte[] _urlBuf = new byte[1024];
    byte[] _srcBuf = new byte[512];
    RustEngine(IntPtr h) { _h = h; }

    static byte[] U(string? s)
    {
        if (string.IsNullOrEmpty(s)) return EmptyZ;
        int n = Encoding.UTF8.GetByteCount(s!);
        var b = new byte[n + 1];
        Encoding.UTF8.GetBytes(s!, 0, s!.Length, b, 0);
        return b;
    }

    static byte[] Fill(ref byte[] buf, string? s)
    {
        if (string.IsNullOrEmpty(s)) return EmptyZ;
        int max = Encoding.UTF8.GetMaxByteCount(s!.Length) + 1;
        if (max > 4096) return U(s); // don't keep a giant scratch buffer for one huge URL
        if (buf.Length < max) buf = new byte[Math.Max(max, buf.Length * 2)];
        int n = Encoding.UTF8.GetBytes(s, 0, s.Length, buf, 0);
        buf[n] = 0;
        return buf;
    }

    static byte[] KindBytes(string? kind) => kind != null && KindCache.TryGetValue(kind, out var b) ? b : U(kind);

    static string Take(IntPtr p)
    {
        if (p == IntPtr.Zero) return "";
        int n = 0; while (Marshal.ReadByte(p, n) != 0) n++;
        var b = new byte[n]; Marshal.Copy(p, b, 0, n);
        lb_free_string(p);
        return Encoding.UTF8.GetString(b);
    }

    /// <summary>Throws DllNotFoundException / BadImageFormatException / EntryPointNotFoundException if the DLL can't be used.</summary>
    public static string Version() => Take(lb_version());

    public static RustEngine FromLists(string lists) => new(lb_engine_new(U(lists)));

    public static RustEngine? FromSerialized(byte[] data)
    {
        var h = lb_engine_deserialize(data, (UIntPtr)data.Length);
        return h == IntPtr.Zero ? null : new RustEngine(h);
    }

    public byte[] Serialize()
    {
        lock (_lock)
        {
            var p = lb_engine_serialize(_h, out var len);
            var b = new byte[(int)len]; Marshal.Copy(p, b, 0, b.Length);
            lb_free_bytes(p, len);
            return b;
        }
    }

    public int UseResources(string json) { lock (_lock) return lb_engine_use_resources(_h, U(json)); }

    /// <summary>0 allow, 1 block, 2 block with redirect body, 3 allow with rewritten URL.</summary>
    public int ShouldBlock(string url, string source, string kind)
    {
        lock (_lock)
        {
            if (_h == IntPtr.Zero) return 0;
            return lb_should_block(_h, Fill(ref _urlBuf, url), Fill(ref _srcBuf, source), KindBytes(kind));
        }
    }

    public string CheckJson(string url, string source, string kind) { lock (_lock) return _h == IntPtr.Zero ? "{}" : Take(lb_check(_h, Fill(ref _urlBuf, url), Fill(ref _srcBuf, source), KindBytes(kind))); }
    public string CosmeticJson(string url) { lock (_lock) return _h == IntPtr.Zero ? "{}" : Take(lb_cosmetic(_h, Fill(ref _urlBuf, url))); }
    public string HiddenJson(string classesJson, string idsJson, string exceptionsJson)
    {
        lock (_lock) return _h == IntPtr.Zero ? "[]" : Take(lb_hidden_selectors(_h, U(classesJson), U(idsJson), U(exceptionsJson)));
    }

    public void Dispose() { lock (_lock) { if (_h != IntPtr.Zero) { lb_engine_free(_h); _h = IntPtr.Zero; } } }
}
