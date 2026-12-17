using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace LeanBrowser.App;

/// <summary>App-wide diagnostics: one local log, %LOCALAPPDATA%\LeanBrowser\diagnostics.log (2 MB, one .old kept), with
/// timestamped lines tagged by area. adblock.log, ie.log and crash.log stay as they are and are mirrored here. Recent events
/// and per-feature status feed the Diagnostics window. Nothing is ever sent anywhere.</summary>
static class Diag
{
    static RotatingLog? _log;
    public static readonly DiagStatus Status = new();
    public static string LogPath => Path.Combine(AppPaths.Root, "diagnostics.log");

    static string Meta(string key) => typeof(Diag).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value ?? "";
    public static string BuildStamp => Meta("BuildStamp");
    public static string BuildTime => Meta("BuildTime");
    public static string VersionShort { get { var v = typeof(Diag).Assembly.GetName().Version; return v == null ? "0.6.1" : $"{v.Major}.{v.Minor}.{v.Build}"; } }
    public static string VersionLabel => BuildTime.Length > 0 ? $"{VersionShort} ({BuildTime})" : VersionShort;

    public static void Log(string area, string message, DiagLevel level = DiagLevel.Info)
    {
        try
        {
            var e = new DiagEvent { Time = DateTime.Now, Area = area, Level = level, Message = (message ?? "").Replace("\r", " ").Replace("\n", " ") };
            Status.Add(e);
            (_log ??= new RotatingLog(LogPath, 2 * 1024 * 1024)).Append(e.Line);
        }
        catch { }
    }

    public static void Startup(string[] args)
    {
        try
        {
            Log("startup", "Lean Browser " + VersionLabel + " starting" + (args.Contains("--private") ? " (private window)" : "") + ", " + (Environment.Is64BitProcess ? "64" : "32") + "-bit process");
            Log("startup", "OS " + Environment.OSVersion.VersionString + ", .NET CLR " + Environment.Version + ", " + Environment.ProcessorCount + " CPUs");
            Log("startup", "paths: app " + AppDomain.CurrentDomain.BaseDirectory + ", data " + AppPaths.Root);
            Log("settings", "settings loaded: " + Count(AppPaths.Settings) + " setting(s), site rules " + AppState.Sites.All.Count + ", bookmarks " + AppState.Bookmarks.Items.Count +
                "; search engine " + AppState.SearchEngine + ", images mode " + OnOff(AppState.ImagesMode) + ", " +
#if STANDARD
                "page scripts "
#else
                "Totalmobile features "
#endif
                + OnOff(AppState.PageScriptsEnabled) + ", YouTube dislikes " + OnOff(AppState.ShowDislikes));
        }
        catch (Exception ex) { Log("startup", "startup info failed: " + ex.Message, DiagLevel.Warn); }
    }

    static string OnOff(bool b) => b ? "on" : "off";
    static int Count(string p) => AppPaths.ReadText(p).Split('\n').Count(l => l.Contains("="));

    public static void EngineStarted()
    {
        try { Log("startup", "CEF initialised: Chromium " + CefSharp.Cef.ChromiumVersion + ", CEF " + CefSharp.Cef.CefVersion + ", CefSharp " + typeof(CefSharp.Cef).Assembly.GetName().Version); }
        catch (Exception ex) { Log("startup", "CEF version unavailable: " + ex.Message, DiagLevel.Warn); }
    }

    /// <summary>Writes LeanBrowser-diagnostics-yyyyMMdd-HHmmss.zip to the Desktop. Returns the path.</summary>
    /// <summary>Per-tab volume/mute lines for the diagnostics report and export (set by the windows).</summary>
    public static Func<string>? TabAudioSummary;

    public static string Export()
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = AppPaths.Root;
        var zipPath = Path.Combine(dir, "LeanBrowser-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
        Log("menus", "diagnostics export started");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "diagnostics.log", "diagnostics.log.old", "adblock.log", "adblock.log.old", "ie.log", "ie.log.old", "crash.log" })
            {
                var p = Path.Combine(AppPaths.Root, name);
                if (File.Exists(p)) AddText(zip, "logs/" + name, Redact.Text(ReadShared(p)));
            }
            AddText(zip, "status.txt", Redact.Text(Status.Summary(DateTime.Now)));
            AddText(zip, "settings-redacted.txt", "# settings (secrets removed, personal data redacted)\n" + Redact.Settings(AppPaths.ReadText(AppPaths.Settings)) +
                "\n# per-site rules\n" + Redact.Text(AppPaths.ReadText(AppPaths.SiteRules)));
            AddText(zip, "version.txt", VersionInfo());
            AddText(zip, "README.txt", "Lean Browser diagnostics export. Everything here was written on this PC and redacted (order numbers, postcodes, emails, phone numbers,\n" +
                "long numbers, URL queries, secrets). Cookies, passwords, browsing history, bookmarks and CCTV/NVR credentials are never included.\n" +
                "Lean Browser sends no telemetry.\n");
        }
        Log("menus", "diagnostics export written: " + zipPath, DiagLevel.Ok);
        return zipPath;
    }

    static string VersionInfo()
    {
        var sb = new StringBuilder();
        sb.Append("Lean Browser ").Append(VersionLabel).Append("\r\n");
        try { sb.Append("Chromium ").Append(CefSharp.Cef.ChromiumVersion).Append(", CEF ").Append(CefSharp.Cef.CefVersion).Append("\r\n"); } catch { }
        try { sb.Append("Ad blocking: ").Append(AdBlock.Status).Append("\r\n"); } catch { }
        sb.Append("OS ").Append(Environment.OSVersion.VersionString).Append(", CLR ").Append(Environment.Version).Append(", ").Append(Environment.Is64BitProcess ? 64 : 32).Append("-bit\r\n");
        try { sb.Append("Self-check: ").Append(StartupCheck.Summary).Append("\r\n"); } catch { }
        try { var ih = IeTab.HelperPath; sb.Append("IE mode helper: ").Append(File.Exists(ih) ? IeTab.HelperExe + " present (32-bit, for the Hikvision plugin)" : IeTab.HelperExe + " MISSING").Append("; job object: ").Append(ProcessGroup.Status).Append("\r\n"); } catch { }
        try { if (TabAudioSummary != null) sb.Append("Tab audio (per tab, this session):\r\n").Append(TabAudioSummary()).Append("\r\n"); } catch (Exception ex) { sb.Append("Tab audio: unavailable (").Append(ex.Message).Append(")\r\n"); }
        sb.Append("Exported ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(" (local time)\r\n");
        return sb.ToString();
    }

    static string ReadShared(string p)
    {
        using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    static void AddText(ZipArchive zip, string name, string text)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(text);
    }
}
