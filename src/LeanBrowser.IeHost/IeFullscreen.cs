using System.Runtime.InteropServices;
using System.Text;

namespace LeanBrowser.App;

/// <summary>
/// Hikvision plugin fullscreen in the IE tab. When a camera is double-clicked the plugin makes a "fullscreen" window but
/// sizes it from the WebBrowser control's area (and, with DPI scaling, sometimes from unscaled pixels), so the video sits
/// small in the top-left of a grey area. We watch our own process's windows (WinEvent hook, out of context, no injection);
/// when a plugin window appears covering most of the IE view we raise Entered, the form goes immersive (toolbars hidden,
/// window covers the monitor), and we stretch that window and its main child to fill. When it shrinks back or hides,
/// Exited restores the form. Everything is logged to ie.log (classes, rectangles, DPI) so Windows-only details can be
/// diagnosed from the log.
/// </summary>
sealed class IeFullscreen : IDisposable
{
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
    [DllImport("user32")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern bool MapWindowPoints(IntPtr from, IntPtr to, ref RECT r, int n);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; public int W => R - L; public int H => B - T; public override string ToString() => $"{L},{T} {W}x{H}"; }

    const uint EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003, EVENT_OBJECT_LOCATIONCHANGE = 0x800B, WINEVENT_OUTOFCONTEXT = 0, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
    static readonly string[] HostClasses = { "Internet Explorer_Server", "Shell DocObject View", "Shell Embedding", "WindowsForms10" };

    readonly Control _view;
    readonly WinEventProc _proc; // kept alive: the hook calls back through it
    readonly IntPtr _hook;
    IntPtr _fs;
    bool _fitting;
    public event Action? Entered, Exited;
    public bool Active => _fs != IntPtr.Zero;

    public IeFullscreen(Control view)
    {
        _view = view;
        _proc = OnEvent;
        try
        {
            _hook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _proc, (uint)System.Diagnostics.Process.GetCurrentProcess().Id, 0, WINEVENT_OUTOFCONTEXT);
            AdLog.Ie("fullscreen watcher " + (_hook != IntPtr.Zero ? "on" : "FAILED to start") + "; process DPI awareness " + Dpi.ProcessAwareness() + ", system DPI " + Dpi.System());
        }
        catch (Exception ex) { AdLog.Ie("fullscreen watcher failed: " + ex.Message); }
    }

    static string Cls(IntPtr h) { var sb = new StringBuilder(128); GetClassNameW(h, sb, 128); return sb.ToString(); }
    static bool IsHost(IntPtr h) { var c = Cls(h); return HostClasses.Any(x => c.StartsWith(x, StringComparison.Ordinal)); }
    static RECT Rect(IntPtr h) { GetWindowRect(h, out var r); return r; }

    void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero || _fitting || _view.IsDisposed || !_view.IsHandleCreated) return;
        try
        {
            if (_fs != IntPtr.Zero)
            {
                if (hwnd != _fs) return;
                if (ev == EVENT_OBJECT_HIDE || !IsWindowVisible(_fs)) { Leave("plugin window hidden"); return; }
                var r = Rect(_fs); var v = Rect(_view.Handle);
                if (ev == EVENT_OBJECT_LOCATIONCHANGE && (long)r.W * r.H < (long)v.W * v.H * 6 / 10) { Leave("plugin window shrank to " + r); return; }
                return;
            }
            if (ev == EVENT_OBJECT_HIDE || !IsWindowVisible(hwnd) || Control.FromHandle(hwnd) != null || IsHost(hwnd)) return;
            var view = _view.Handle;
            bool inside = IsChild(view, hwnd);
            bool topLevelOurs = !inside && GetParent(hwnd) == IntPtr.Zero;
            if (!inside && !topLevelOurs) return;
            var wr = Rect(hwnd); var vr = Rect(view);
            if (vr.W <= 0 || vr.H <= 0) return;
            // fullscreen = a plugin window covering (nearly) all of the IE view; the normal camera grid leaves page margins
            bool covers = wr.W >= vr.W * 95 / 100 && wr.H >= vr.H * 90 / 100;
            if (!covers) return;
            _fs = hwnd;
            AdLog.Ie($"fullscreen ENTER: {Cls(hwnd)} {(inside ? "child" : "top-level")} rect {wr} view {vr} windowDPI {Dpi.Window(hwnd)} viewDPI {Dpi.Window(view)}");
            LogTree(hwnd, 1);
            Entered?.Invoke();
            _view.BeginInvoke(new Action(() => Fit("enter")));
            var t = new System.Windows.Forms.Timer { Interval = 600 };
            t.Tick += (_, _) => { t.Dispose(); Fit("settle"); };
            t.Start();
        }
        catch (Exception ex) { AdLog.Ie("fullscreen event error: " + ex.Message); }
    }

    /// <summary>Stretches the plugin's fullscreen window over the IE view (now the whole monitor) and its largest visible
    /// child over that, then nudges the view so the plugin re-lays-out its video.</summary>
    public void Fit(string why)
    {
        if (_fs == IntPtr.Zero || _view.IsDisposed) return;
        _fitting = true;
        try
        {
            var parent = GetParent(_fs);
            var vr = Rect(_view.Handle);
            RECT target = vr;
            if (parent != IntPtr.Zero) { GetClientRect(parent, out target); }
            else target = vr;
            SetWindowPos(_fs, IntPtr.Zero, target.L, target.T, target.W, target.H, SWP_NOZORDER | SWP_NOACTIVATE);
            GetClientRect(_fs, out var fc);
            IntPtr best = IntPtr.Zero; long bestArea = 0;
            EnumChildWindows(_fs, (h, _) =>
            {
                if (GetParent(h) == _fs && IsWindowVisible(h)) { var r = Rect(h); long a = (long)r.W * r.H; if (a > bestArea) { bestArea = a; best = h; } }
                return true;
            }, IntPtr.Zero);
            if (best != IntPtr.Zero) SetWindowPos(best, IntPtr.Zero, 0, 0, fc.W, fc.H, SWP_NOZORDER | SWP_NOACTIVATE);
            AdLog.Ie($"fullscreen fit ({why}): window now {Rect(_fs)}" + (best != IntPtr.Zero ? $", video child {Cls(best)} now {Rect(best)}" : ", no child window (plugin draws itself)"));
        }
        catch (Exception ex) { AdLog.Ie("fullscreen fit error: " + ex.Message); }
        finally { _fitting = false; }
    }

    /// <summary>Esc from the form: ask the plugin to leave fullscreen too, then restore.</summary>
    public void RequestExit()
    {
        if (_fs == IntPtr.Zero) return;
        PostMessageW(_fs, 0x0100 /*WM_KEYDOWN*/, (IntPtr)0x1B, IntPtr.Zero);
        PostMessageW(_fs, 0x0101 /*WM_KEYUP*/, (IntPtr)0x1B, (IntPtr)unchecked((int)0xC0000001));
        Leave("Esc");
    }

    void Leave(string why)
    {
        if (_fs == IntPtr.Zero) return;
        AdLog.Ie("fullscreen EXIT: " + why);
        _fs = IntPtr.Zero;
        Exited?.Invoke();
    }

    void LogTree(IntPtr h, int depth)
    {
        if (depth > 3) return;
        EnumChildWindows(h, (c, _) =>
        {
            if (GetParent(c) != h) return true;
            AdLog.Ie(new string(' ', depth * 2) + $"{Cls(c)} {Rect(c)} visible={IsWindowVisible(c)} dpi={Dpi.Window(c)}");
            LogTree(c, depth + 1);
            return true;
        }, IntPtr.Zero);
    }

    public void Dispose() { if (_hook != IntPtr.Zero) UnhookWinEvent(_hook); }
}

static class Dpi
{
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32")] static extern uint GetDpiForSystem();
    [DllImport("shcore")] static extern int GetProcessDpiAwareness(IntPtr proc, out int value);
    public static string Window(IntPtr h) { try { return GetDpiForWindow(h).ToString(); } catch { return "?"; } }
    public static string System() { try { return GetDpiForSystem().ToString(); } catch { return "?"; } }
    public static string ProcessAwareness() { try { GetProcessDpiAwareness(IntPtr.Zero, out var v); return v switch { 0 => "unaware", 1 => "system", 2 => "per-monitor", _ => v.ToString() }; } catch { return "?"; } }
}
