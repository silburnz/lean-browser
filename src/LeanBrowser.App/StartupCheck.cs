using System.Reflection;

namespace LeanBrowser.App;

/// <summary>
/// Startup self-check: verifies that every managed assembly and native/helper file Lean Browser relies on can actually load
/// on .NET Framework 4.8 (catching missing transitive DLLs like System.Memory for SharpCompress before the user clicks
/// "Play in player"). Never throws; logs the result to Diagnostics > startup.
/// </summary>
static class StartupCheck
{
    public static readonly string[] RequiredAssemblies =
    {
        "LeanBrowser.Core",
        "SharpCompress",
        "System.Memory",
        "System.Buffers",
        "System.Numerics.Vectors",
        "System.Runtime.CompilerServices.Unsafe",
        "ZstdSharp",
    };

    public static readonly string[] RequiredFiles =
    {
        "lbadblock.dll",
        "adblock-resources.json",
        "LeanBrowser.IeHost.exe",
        "msvcp140.dll",
        "vcruntime140.dll",
        "vcruntime140_1.dll",
    };

    public static string Summary { get; private set; } = "not run yet";

    public static void Run()
    {
        var missing = new List<string>();
        foreach (var name in RequiredAssemblies)
        {
            try { Assembly.Load(name); }
            catch (Exception ex)
            {
                missing.Add(name + " (" + ex.GetType().Name + ": " + ex.Message + ")");
                Diag.Log("startup", "self-check MISSING assembly " + name + ": " + ex.GetType().Name + ": " + ex.Message, DiagLevel.Error);
            }
        }
        var dir = AppDomain.CurrentDomain.BaseDirectory;
        foreach (var f in RequiredFiles)
        {
            if (!File.Exists(Path.Combine(dir, f)))
            {
                missing.Add(f + " (file missing)");
                Diag.Log("startup", "self-check MISSING file " + f + " in " + dir, DiagLevel.Error);
            }
        }
        if (missing.Count == 0)
        {
            Summary = "ok (" + RequiredAssemblies.Length + " assemblies, " + RequiredFiles.Length + " files verified)";
            Diag.Log("startup", "self-check passed: all " + RequiredAssemblies.Length + " required assemblies and " + RequiredFiles.Length + " files present", DiagLevel.Ok);
        }
        else
        {
            Summary = missing.Count + " missing: " + string.Join("; ", missing);
            Diag.Log("startup", "self-check found " + missing.Count + " problem(s); Play in player or ad blocking may fail", DiagLevel.Error);
        }
    }
}
