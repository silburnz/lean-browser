using Microsoft.Win32;

namespace LeanBrowser.App;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        IeEmulation.Enable();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm(args.FirstOrDefault()));
    }
}

/// <summary>
/// Makes the legacy WebBrowser control (MSHTML / Trident) render as IE11 edge mode instead of IE7 for this exe.
/// Per-user registry, no admin needed. ActiveX still follows the IE zone settings for the site.
/// </summary>
static class IeEmulation
{
    const string Key = @"Software\Microsoft\Internet Explorer\Main\FeatureControl\";

    public static void Enable()
    {
        try
        {
            var exe = Path.GetFileName(Application.ExecutablePath);
            Set("FEATURE_BROWSER_EMULATION", exe, 11001);
            Set("FEATURE_GPU_RENDERING", exe, 1);
        }
        catch { /* not fatal: the IE tab just renders in an older mode */ }
    }

    static void Set(string feature, string exe, int value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key + feature);
        if (k?.GetValue(exe) is int cur && cur == value) return;
        k?.SetValue(exe, value, RegistryValueKind.DWord);
    }
}
