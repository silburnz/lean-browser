using CefSharp;
using CefSharp.WinForms;
using Microsoft.Win32;

namespace LeanBrowser.App;

static class Program
{
    internal static bool DiagnosticsOnly;
    [STAThread]
    static int Main(string[] args)
    {
        // CEF helper processes (renderer, GPU, utility) are LeanBrowser.exe itself: CEF passes --type=... to them.
        if (args.Any(a => a.StartsWith("--type=", StringComparison.Ordinal)))
            return CefSharp.BrowserSubprocess.WcfBrowserSubprocessExecutable.MainSelfHost(args);
        Diag.Startup(args);
        DiagnosticsOnly = args.Contains("--diagnostics");
        ProcessGroup.Setup();
        if (DiagnosticsOnly)
        {
            // test hook: opens only the Diagnostics window (no CEF), used to check it under Wine on the build box
            Application.EnableVisualStyles();
        Theme.Init();
            Diag.Log("menus", "Diagnostics window opened (--diagnostics)");
            Application.Run(new DiagnosticsForm(exportNow: args.Contains("--export")));
            return 0;
        }
        Application.ThreadException += (_, e) => { Diag.Log("crash", "UI thread exception", DiagLevel.Error); AppState.LogCrash(e.Exception); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Diag.Log("crash", "background task exception: " + e.Exception.GetBaseException().Message, DiagLevel.Error); e.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) AppState.LogCrash(ex); };
        IeEmulation.Enable();
        Application.EnableVisualStyles();
        Theme.Init();
        Application.SetCompatibleTextRenderingDefault(false);

        try { CefSetup.Initialize(); Diag.EngineStarted(); }
        catch (Exception ex)
        {
            AppState.LogCrash(ex);
            MessageBox.Show("The browser engine could not start:\n\n" + ex.Message + "\n\nIf this mentions a missing DLL, install the Microsoft Visual C++ 2015-2022 Redistributable (x86).",
                "Lean Browser", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        AdBlock.StartBackgroundUpdate();
#if !STANDARD
        JobAlertService.Start();
#endif

        var startUrls = args.Where(a => !a.StartsWith("--")).ToList();
        var first = new MainForm(isPrivate: args.Contains("--private"));
        if (startUrls.Count > 0) foreach (var u in startUrls) first.OpenTab(u);
        else first.RestoreSessionOrHome();
        Application.Run(new MultiWindowContext(first));

        AppState.SaveHistory();
#if !STANDARD
        JobAlertService.Stop();
#endif
        Cef.Shutdown();
        Diag.Log("startup", "Lean Browser closed");
        return 0;
    }
}

/// <summary>Keeps the app alive until the last browser window closes.</summary>
sealed class MultiWindowContext : ApplicationContext
{
    public MultiWindowContext(MainForm first) { Track(first); first.Show(); LeanBrowser.App.MainForm.WindowCreated += (_, f) => Track(f); }
    void Track(MainForm f) { f.FormClosed += (_, _) => { if (AppState.Windows.Count == 0) ExitThread(); }; }
}

static class CefSetup
{
    public static void Initialize()
    {
        var s = new CefSettings
        {
            RootCachePath = AppPaths.Cef,
            CachePath = Path.Combine(AppPaths.Cef, "Default"),
            LogSeverity = LogSeverity.Disable,
            PersistSessionCookies = true,
            // Self-hosted helpers: CEF starts LeanBrowser.exe (with --type=...) instead of CefSharp.BrowserSubprocess.exe,
            // so every helper shows as Lean Browser in Task Manager.
            BrowserSubprocessPath = System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName!,
            AcceptLanguageList = "en-GB,en",
        };
        // No crash reporting: CEF only enables its crash reporter when crash_reporter.cfg ships next to the exe; we never ship one.
        // No Google API keys are compiled into CEF builds, so sign-in, sync, Safe Browsing lookups and translate can't reach Google.
        foreach (var a in new[]
        {
            "disable-background-networking", "disable-component-update", "disable-domain-reliability", "disable-sync",
            "no-pings", "no-first-run", "no-default-browser-check", "disable-client-side-phishing-detection",
            "disable-breakpad", "disable-crash-reporter", "disable-spell-checking", "safebrowsing-disable-auto-update",
            "disable-default-apps", "disable-extensions",
            // 0.4.0: Chromium's background throttling is left ON (it was disabled up to 0.3.x) so hidden/background tabs use less CPU.
            // Auto Refresh's countdown runs on the host side (WinForms timer), so it isn't affected.
        }) s.CefCommandLineArgs[a] = "1";
        s.CefCommandLineArgs["disable-features"] = "OptimizationHints,OptimizationGuideModelDownloading,MediaRouter,Translate,AutofillServerCommunication," +
            "CertificateTransparencyComponentUpdater,SafeBrowsingEnhancedProtection,SpellcheckService,IntensiveWakeUpThrottling,InterestFeedContentSuggestions,PrivacySandboxSettings4";
        s.CefCommandLineArgs["autoplay-policy"] = "no-user-gesture-required";
        // Test hook (used to run the app under Wine on the build box): extra Chromium switches, e.g. "disable-gpu;in-process-gpu".
        foreach (var a in (Environment.GetEnvironmentVariable("LEANBROWSER_CEF_ARGS") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        { var kv = a.Split(new[] { '=' }, 2); s.CefCommandLineArgs[kv[0].Trim()] = kv.Length > 1 ? kv[1] : "1"; }
        if (!Cef.Initialize(s, performDependencyCheck: false, browserProcessHandler: null))
            throw new InvalidOperationException("Cef.Initialize returned false.");
        Cef.UIThreadTaskFactory.StartNew(() => ApplyPrivacyPreferences(Cef.GetGlobalRequestContext()));
    }

    /// <summary>Per-context preferences: no spell-check dictionary downloads, no password/autofill, no Safe Browsing.</summary>
    public static void ApplyPrivacyPreferences(IRequestContext ctx)
    {
        void Run()
        {
            foreach (var (k, v) in new (string, object)[]
            {
                ("browser.enable_spellchecking", false), ("spellcheck.use_spelling_service", false),
                ("safebrowsing.enabled", false), ("credentials_enable_service", false), ("autofill.profile_enabled", false),
                ("autofill.credit_card_enabled", false), ("search.suggest_enabled", false), ("translate.enabled", false),
                ("alternate_error_pages.enabled", false), ("net.network_prediction_options", 2),
            })
            {
                try { if (ctx.CanSetPreference(k)) ctx.SetPreference(k, v, out _); } catch { /* not in this CEF build */ }
            }
        }
        if (Cef.CurrentlyOnThread(CefThreadIds.TID_UI)) Run(); else Cef.UIThreadTaskFactory.StartNew(Run);
    }
}

/// <summary>Makes the WebBrowser control (MSHTML) render as IE11 edge mode for this exe. Per-user, no admin.</summary>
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
            Set("FEATURE_ENABLE_CLIPCHILDREN_OPTIMIZATION", exe, 1);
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
