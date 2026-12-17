using System.Text;
using LeanBrowser.Core;
using Microsoft.Win32;

namespace LeanBrowser.App;

/// <summary>Entry point of LeanBrowser.IeHost.exe (32-bit). Started only by Lean Browser; exits when the browser closes its stdin.</summary>
static class HostProgram
{
    static TextWriter? _out;
    static readonly object OutLock = new();

    public static void Send(string cmd, params string[] args)
    {
        try { lock (OutLock) { _out?.WriteLine(IeProtocol.Encode(cmd, args)); _out?.Flush(); } } catch { /* browser gone */ }
    }

    [STAThread]
    static int Main(string[] args)
    {
        _out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        HostEmulation.Enable();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (_, e) => AdLog.Ie("helper ERROR (UI thread): " + e.Exception.GetType().Name + ": " + e.Exception.Message);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AdLog.Ie("helper ERROR (unhandled): " + (e.ExceptionObject as Exception)?.Message);
        var form = new HostForm();
        form.Load += (_, _) =>
        {
            var t = new Thread(() =>
            {
                try { string? line; while ((line = input.ReadLine()) != null) { var l = line; form.BeginInvoke(new Action(() => form.OnCommand(l))); } }
                catch { }
                try { form.BeginInvoke(new Action(() => { form.Quit("the browser closed the connection"); })); } catch { Environment.Exit(0); }
            }) { IsBackground = true, Name = "ie-host-stdin" };
            t.Start();
        };
        Application.Run(form);
        return 0;
    }
}

/// <summary>IE mode log lines go back to the browser, which writes them to ie.log and the diagnostics log.</summary>
static class AdLog
{
    public static void Ie(string line) => HostProgram.Send("log", line);
}

/// <summary>IE11 edge rendering for this exe (per user, no admin). The browser sets the same values for this exe name too.</summary>
static class HostEmulation
{
    const string Key = @"Software\Microsoft\Internet Explorer\Main\FeatureControl\";
    public static void Enable()
    {
        try
        {
            var exe = Path.GetFileName(Application.ExecutablePath);
            Set("FEATURE_BROWSER_EMULATION", exe, 11001);
            Set("FEATURE_GPU_RENDERING", exe, 1);
            Set("FEATURE_ENABLE_CLIPCHILDREN_OPTIMIZATION", exe, 1);
        }
        catch { }
    }
    static void Set(string feature, string exe, int value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key + feature);
        if (k?.GetValue(exe) is int cur && cur == value) return;
        k?.SetValue(exe, value, RegistryValueKind.DWord);
    }
}
