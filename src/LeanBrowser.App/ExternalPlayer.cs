using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;

namespace LeanBrowser.App;

/// <summary>Optional portable mpv + yt-dlp, downloaded on first use into %LOCALAPPDATA%\LeanBrowser\player and checked against
/// the SHA-256 digests GitHub publishes for the release assets. Used for "Play in player" on streaming sites (Kick, Twitch, YouTube live, Rumble, X, TikTok, Vimeo...) and videos this browser can't decode.</summary>
static class ExternalPlayer
{
    public static string Dir { get { var d = Path.Combine(AppPaths.Root, "player"); Directory.CreateDirectory(d); return d; } }
    public static string MpvExe => Path.Combine(Dir, "mpv.exe");
    public static string YtdlpExe => Path.Combine(Dir, "yt-dlp.exe");
    public static bool Installed => File.Exists(MpvExe) && File.Exists(YtdlpExe);

    sealed class Asset { public string Name = "", Url = "", Sha256 = ""; public long Size; }

    static readonly HttpClient Http = CreateHttp();
    static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("LeanBrowser");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    static async Task<Asset> FindAsset(string repo, Func<string, bool> pick)
    {
        var json = await Http.GetStringAsync("https://api.github.com/repos/" + repo + "/releases/latest").ConfigureAwait(false);
        if (Json.Any(json) is not Dictionary<string, object> root || !root.TryGetValue("assets", out var a) || a is not object[] assets)
            throw new InvalidOperationException("GitHub didn't return a release listing for " + repo);
        foreach (var o in assets.OfType<Dictionary<string, object>>())
        {
            var name = o.TryGetValue("name", out var n) ? n?.ToString() ?? "" : "";
            if (!pick(name)) continue;
            var digest = o.TryGetValue("digest", out var d) ? d?.ToString() ?? "" : "";
            if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("GitHub gave no SHA-256 for " + name);
            return new Asset { Name = name, Url = o["browser_download_url"]?.ToString() ?? "", Sha256 = digest.Substring(7).ToLowerInvariant(), Size = Convert.ToInt64(o["size"]) };
        }
        throw new InvalidOperationException("No matching download in the latest " + repo + " release");
    }

    static string Sha256File(string path)
    {
        using var sha = SHA256.Create(); using var fs = File.OpenRead(path);
        return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
    }

    static async Task<string> Download(Asset a, Action<string> progress)
    {
        var tmp = Path.Combine(Dir, a.Name + ".part");
        progress("Downloading " + a.Name + " (" + (a.Size / 1048576.0).ToString("0") + " MB)...");
        using (var resp = await Http.GetAsync(a.Url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            using var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var dst = File.Create(tmp);
            await src.CopyToAsync(dst).ConfigureAwait(false);
        }
        var got = Sha256File(tmp);
        if (got != a.Sha256)
        {
            try { File.Delete(tmp); } catch { }
            Diag.Log("player", "download of " + a.Name + " failed verification (SHA-256 mismatch), deleted", DiagLevel.Error);
            throw new InvalidOperationException(a.Name + " didn't match its published SHA-256, so it was deleted and not used.");
        }
        Diag.Log("player", "downloaded and verified " + a.Name + " (SHA-256 matches GitHub)", DiagLevel.Ok);
        return tmp;
    }

    /// <summary>Downloads whatever is missing. Throws with a clear message on failure.</summary>
    public static async Task EnsureInstalled(Action<string> progress)
    {
        if (!File.Exists(YtdlpExe))
        {
            var a = await FindAsset("yt-dlp/yt-dlp", n => n == "yt-dlp.exe").ConfigureAwait(false);
            var f = await Download(a, progress).ConfigureAwait(false);
            if (File.Exists(YtdlpExe)) File.Delete(YtdlpExe);
            File.Move(f, YtdlpExe);
        }
        if (!File.Exists(MpvExe))
        {
            bool x64 = Environment.Is64BitOperatingSystem;
            var a = await FindAsset("shinchiro/mpv-winbuild-cmake", n => n.StartsWith(x64 ? "mpv-x86_64-2" : "mpv-i686-2", StringComparison.Ordinal) && n.EndsWith(".7z", StringComparison.Ordinal)).ConfigureAwait(false);
            var f = await Download(a, progress).ConfigureAwait(false);
            progress("Unpacking mpv...");
            await Task.Run(() =>
            {
                using var arc = SevenZipArchive.Open(f);
                foreach (var e in arc.Entries)
                {
                    if (e.IsDirectory) continue;
                    var key = (e.Key ?? "").Replace('\\', '/');
                    var leaf = Path.GetFileName(key);
                    if (leaf == "mpv.exe" || leaf == "d3dcompiler_43.dll" || key == "mpv/fonts.conf")
                    {
                        var dest = key == "mpv/fonts.conf" ? Path.Combine(Dir, "mpv", "fonts.conf") : Path.Combine(Dir, leaf);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        e.WriteToFile(dest, new ExtractionOptions { Overwrite = true });
                    }
                }
            }).ConfigureAwait(false);
            try { File.Delete(f); } catch { }
            if (!File.Exists(MpvExe)) throw new InvalidOperationException("The mpv download didn't contain mpv.exe.");
            Diag.Log("player", "mpv unpacked into the player folder", DiagLevel.Ok);
        }
    }

    /// <summary>Opens a URL in its own mpv window. mpv uses yt-dlp (next to it / via --script-opts path) for YouTube.</summary>
    public static void Play(string url, string title, string site = "")
    {
        var psi = new System.Diagnostics.ProcessStartInfo(MpvExe) { UseShellExecute = false, WorkingDirectory = Dir };
        var args = new List<string>
        {
            "--force-window=yes", "--ytdl=yes",
            "--ytdl-format=" + "bestvideo[height<=?1080]+bestaudio/best[height<=?1080]/best",
            "--script-opts=ytdl_hook-ytdl_path=" + YtdlpExe,
            "--title=" + (string.IsNullOrWhiteSpace(title) ? "Lean Browser player" : title),
            "--", url,
        };
        psi.Arguments = string.Join(" ", args.Select(Quote));
        var oldPath = Environment.GetEnvironmentVariable("PATH");
        System.Diagnostics.Process? p;
        try { Environment.SetEnvironmentVariable("PATH", Dir + ";" + (oldPath ?? "")); p = ProcessGroup.StartOutsideJob(MpvExe, psi.Arguments); }
        finally { Environment.SetEnvironmentVariable("PATH", oldPath); }
        var host = site.Length > 0 ? site : Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "?";
        Diag.Log("player", p != null ? "mpv started for " + host + " (own window, best quality up to 1080p)" : "mpv failed to start for " + host, p != null ? DiagLevel.Ok : DiagLevel.Error);
        if (p == null) throw new InvalidOperationException("mpv couldn't be started.");
        WatchResult(p, host);
    }

    /// <summary>Logs how mpv finished: exit code 0 = played and closed normally, 2 = couldn't open the stream (yt-dlp/extractor or
    /// network), 1/other = error; a quick exit usually means it never played.</summary>
    static void WatchResult(System.Diagnostics.Process p, string host)
    {
        var started = DateTime.Now;
        try
        {
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) =>
            {
                int code = -1; try { code = p.ExitCode; } catch { }
                var secs = (int)(DateTime.Now - started).TotalSeconds;
                var what = code == 0 ? "closed normally" : code == 2 ? "couldn't open the stream (yt-dlp found nothing playable, or the site refused)" : code == 4 ? "was closed (quit signal)" : "stopped with an error";
                Diag.Log("player", "mpv for " + host + " " + what + " after " + secs + " s (exit code " + code + ")", code == 0 || code == 4 ? DiagLevel.Ok : DiagLevel.Warn);
            };
        }
        catch (Exception ex) { Diag.Log("player", "can't follow mpv's result for " + host + ": " + ex.Message); }
    }

    static string Quote(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";
}
