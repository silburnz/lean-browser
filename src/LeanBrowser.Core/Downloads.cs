using System.Globalization;

namespace LeanBrowser.Core;

public enum DownloadState { InProgress, Completed, Cancelled, Failed }

/// <summary>One recent download entry. Private-tab downloads are kept in memory for the session only and never persisted.</summary>
public sealed class DownloadRecord
{
    public string Id { get; set; } = "";
    public string FileName { get; set; } = "";
    public string FullPath { get; set; } = "";
    public string Url { get; set; } = "";
    public long ReceivedBytes { get; set; }
    public long TotalBytes { get; set; }
    public DownloadState State { get; set; } = DownloadState.InProgress;
    public long StartedTicks { get; set; }
    public bool IsPrivate { get; set; }

    public int Percent => TotalBytes > 0 ? (int)Math.Max(0, Math.Min(100, ReceivedBytes * 100L / TotalBytes)) : -1;
}

/// <summary>Recent downloads list (newest first, capped). Private downloads are skipped when saving and cleared on exit.</summary>
public sealed class DownloadStore
{
    readonly List<DownloadRecord> _items = new();
    public int Cap { get; set; } = 50;
    public IReadOnlyList<DownloadRecord> Items => _items;
    public int ActiveCount => _items.Count(i => i.State == DownloadState.InProgress);

    public DownloadRecord Upsert(DownloadRecord rec)
    {
        var existing = _items.FirstOrDefault(i => i.Id == rec.Id);
        if (existing != null)
        {
            if (!string.IsNullOrEmpty(rec.FileName)) existing.FileName = rec.FileName;
            if (!string.IsNullOrEmpty(rec.FullPath)) existing.FullPath = rec.FullPath;
            if (!string.IsNullOrEmpty(rec.Url)) existing.Url = rec.Url;
            existing.ReceivedBytes = rec.ReceivedBytes;
            existing.TotalBytes = rec.TotalBytes;
            existing.State = rec.State;
            return existing;
        }
        _items.Insert(0, rec);
        if (_items.Count > Cap) _items.RemoveRange(Cap, _items.Count - Cap);
        return rec;
    }

    public DownloadRecord? Find(string id) => _items.FirstOrDefault(i => i.Id == id);

    public int ClearCompleted() => _items.RemoveAll(i => i.State != DownloadState.InProgress);

    public int ClearPrivate() => _items.RemoveAll(i => i.IsPrivate);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "0 B";
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024L * 1024) return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("0.##", CultureInfo.InvariantCulture) + " MB";
        return (bytes / (1024.0 * 1024 * 1024)).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
    }

    public static string FormatProgress(DownloadRecord r)
    {
        if (r.State == DownloadState.Completed) return r.TotalBytes > 0 ? FormatBytes(r.TotalBytes) + " - Done" : r.ReceivedBytes > 0 ? FormatBytes(r.ReceivedBytes) + " - Done" : "Done";
        if (r.State == DownloadState.Cancelled) return "Cancelled";
        if (r.State == DownloadState.Failed) return "Failed";
        if (r.TotalBytes > 0) return FormatBytes(r.ReceivedBytes) + " / " + FormatBytes(r.TotalBytes) + " (" + r.Percent + "%)";
        return FormatBytes(r.ReceivedBytes) + " downloading...";
    }

    static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();

    public string Serialize() => string.Join("\n", _items
        .Where(i => !i.IsPrivate && i.State != DownloadState.InProgress)
        .Select(i => i.StartedTicks + "\t" + i.State + "\t" + i.ReceivedBytes + "\t" + i.TotalBytes + "\t" + Clean(i.FileName) + "\t" + Clean(i.FullPath) + "\t" + Clean(i.Url)));

    public static DownloadStore Parse(string text)
    {
        var s = new DownloadStore();
        int n = 0;
        foreach (var line in (text ?? "").Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length < 6) continue;
            if (!long.TryParse(p[0], out var ticks)) continue;
            if (!Enum.TryParse<DownloadState>(p[1], out var st)) st = DownloadState.Completed;
            long.TryParse(p[2], out var recv);
            long.TryParse(p[3], out var tot);
            s._items.Add(new DownloadRecord
            {
                Id = "saved-" + (++n),
                StartedTicks = ticks,
                State = st == DownloadState.InProgress ? DownloadState.Cancelled : st,
                ReceivedBytes = recv,
                TotalBytes = tot,
                FileName = p[4],
                FullPath = p[5],
                Url = p.Length > 6 ? p[6] : "",
                IsPrivate = false
            });
            if (s._items.Count >= s.Cap) break;
        }
        return s;
    }
}
