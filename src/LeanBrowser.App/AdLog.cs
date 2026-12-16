using System.Text;

namespace LeanBrowser.App;

/// <summary>Plain-text diagnostics logs in %LOCALAPPDATA%\LeanBrowser (adblock.log, ie.log). Capped at 2 MB, then the
/// file is renamed to .old (only our own log is replaced). Never throws.</summary>
static class AdLog
{
    static readonly object Lock = new();
    public static string AdblockPath => Path.Combine(AppPaths.Root, "adblock.log");
    public static string IePath => Path.Combine(AppPaths.Root, "ie.log");

    public static void Write(string line) => Append(AdblockPath, line);
    public static void Ie(string line) => Append(IePath, line);

    static void Append(string path, string line)
    {
        try
        {
            lock (Lock)
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024) { var old = path + ".old"; if (File.Exists(old)) File.Delete(old); File.Move(path, old); }
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + line.Replace("\r", " ").Replace("\n", " ") + "\r\n", Encoding.UTF8);
            }
        }
        catch { }
    }
}
