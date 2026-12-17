using System.Runtime.InteropServices;
using System.Text;

namespace LeanBrowser.App;

/// <summary>P/Invoke wrapper for lbadblock.dll: Brave's adblock-rust (0.13.7) built as a 64-bit Windows DLL from 0.6.0 (x86_64-pc-windows-gnu; cdecl, UTF-8).
/// adblock-rust's engine is not thread-safe, so every call takes the engine's lock.</summary>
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

    IntPtr _h;
    readonly object _lock = new();
    RustEngine(IntPtr h) { _h = h; }

    static byte[] U(string? s) { var b = Encoding.UTF8.GetBytes(s ?? ""); Array.Resize(ref b, b.Length + 1); return b; }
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
        lock (_lock) return _h == IntPtr.Zero ? 0 : lb_should_block(_h, U(url), U(source), U(kind));
    }

    public string CheckJson(string url, string source, string kind) { lock (_lock) return _h == IntPtr.Zero ? "{}" : Take(lb_check(_h, U(url), U(source), U(kind))); }
    public string CosmeticJson(string url) { lock (_lock) return _h == IntPtr.Zero ? "{}" : Take(lb_cosmetic(_h, U(url))); }
    public string HiddenJson(string classesJson, string idsJson, string exceptionsJson)
    {
        lock (_lock) return _h == IntPtr.Zero ? "[]" : Take(lb_hidden_selectors(_h, U(classesJson), U(idsJson), U(exceptionsJson)));
    }

    public void Dispose() { lock (_lock) { if (_h != IntPtr.Zero) { lb_engine_free(_h); _h = IntPtr.Zero; } } }
}
