using System.Collections.Concurrent;
using System.Diagnostics;
using CefSharp;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Tracks active and recent downloads across all tabs, persists non-private downloads, and provides the toolbar panel.</summary>
static class DownloadManager
{
    public static readonly DownloadStore Store = DownloadStore.Parse(AppPaths.ReadText(AppPaths.Downloads));
    static readonly ConcurrentDictionary<string, IDownloadItemCallback> ActiveCallbacks = new();
    static readonly object LockObj = new();
    static long _lastNotifyTicks;

    public static event Action? Changed;

    public static void Save()
    {
        lock (LockObj) AppPaths.WriteText(AppPaths.Downloads, Store.Serialize());
    }

    public static void ClearPrivateOnExit()
    {
        int removed;
        lock (LockObj) removed = Store.ClearPrivate();
        if (removed > 0) Diag.Log("downloads", "cleared " + removed + " private-tab download(s) on close");
        Save();
    }

    public static IDownloadHandler CreateHandler(bool isPrivate) => new CefDownloadHandler(isPrivate);

    public static void Cancel(string id)
    {
        if (ActiveCallbacks.TryGetValue(id, out var cb))
        {
            try { cb.Cancel(); Diag.Log("downloads", "user cancelled download " + id); }
            catch (Exception ex) { Diag.Log("downloads", "cancel failed: " + ex.Message, DiagLevel.Warn); }
        }
    }

    public static void OpenFile(DownloadRecord r)
    {
        if (string.IsNullOrWhiteSpace(r.FullPath) || !File.Exists(r.FullPath))
        {
            Diag.Log("downloads", "cannot open file (missing): " + r.FileName, DiagLevel.Warn);
            MessageBox.Show("File no longer exists at:\n" + r.FullPath, "Downloads", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(r.FullPath) { UseShellExecute = true });
            Diag.Log("downloads", "opened downloaded file: " + r.FileName);
        }
        catch (Exception ex) { Diag.Log("downloads", "open file failed: " + ex.Message, DiagLevel.Warn); }
    }

    public static void ShowInFolder(DownloadRecord r)
    {
        if (string.IsNullOrWhiteSpace(r.FullPath)) return;
        try
        {
            if (File.Exists(r.FullPath)) ProcessGroup.OpenOutsideJob("explorer.exe", "/select,\"" + r.FullPath + "\"");
            else
            {
                var dir = Path.GetDirectoryName(r.FullPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) ProcessGroup.OpenOutsideJob("explorer.exe", "\"" + dir + "\"");
            }
            Diag.Log("downloads", "showed in folder: " + r.FileName);
        }
        catch (Exception ex) { Diag.Log("downloads", "show in folder failed: " + ex.Message, DiagLevel.Warn); }
    }

    public static void ClearList()
    {
        int n;
        lock (LockObj) n = Store.ClearCompleted();
        Save();
        Diag.Log("downloads", "cleared " + n + " finished download(s) from list");
        Notify(force: true);
    }

    public static List<DownloadRecord> Snapshot()
    {
        lock (LockObj) return Store.Items.ToList();
    }

    public static (int Active, int AvgPercent) ActiveSummary()
    {
        lock (LockObj)
        {
            var act = Store.Items.Where(i => i.State == DownloadState.InProgress).ToList();
            if (act.Count == 0) return (0, -1);
            var known = act.Where(a => a.TotalBytes > 0).ToList();
            if (known.Count == 0) return (act.Count, -1);
            long recv = known.Sum(a => a.ReceivedBytes);
            long tot = known.Sum(a => a.TotalBytes);
            int pct = tot > 0 ? (int)Math.Max(0, Math.Min(100, recv * 100L / tot)) : -1;
            return (act.Count, pct);
        }
    }

    static void Notify(bool force)
    {
        var now = DateTime.UtcNow.Ticks;
        if (!force && (now - Interlocked.Read(ref _lastNotifyTicks)) < TimeSpan.FromMilliseconds(250).Ticks) return;
        Interlocked.Exchange(ref _lastNotifyTicks, now);
        try { Changed?.Invoke(); } catch { }
    }

    sealed class CefDownloadHandler : IDownloadHandler
    {
        readonly bool _isPrivate;
        public CefDownloadHandler(bool isPrivate) { _isPrivate = isPrivate; }

        public bool CanDownload(IWebBrowser chromiumWebBrowser, IBrowser browser, string url, string requestMethod) => true;

        public bool OnBeforeDownload(IWebBrowser chromiumWebBrowser, IBrowser browser, DownloadItem item, IBeforeDownloadCallback callback)
        {
            if (callback.IsDisposed) return false;
            var id = "dl-" + item.Id;
            var name = string.IsNullOrWhiteSpace(item.SuggestedFileName) ? Path.GetFileName(item.FullPath ?? "download") : item.SuggestedFileName;
            lock (LockObj)
            {
                Store.Upsert(new DownloadRecord
                {
                    Id = id,
                    FileName = name,
                    FullPath = item.FullPath ?? "",
                    Url = _isPrivate ? "" : (item.Url ?? ""),
                    ReceivedBytes = item.ReceivedBytes,
                    TotalBytes = item.TotalBytes,
                    State = DownloadState.InProgress,
                    StartedTicks = DateTime.Now.Ticks,
                    IsPrivate = _isPrivate
                });
            }
            Diag.Log("downloads", "download started" + (_isPrivate ? " (private)" : "") + ": " + name);
            Notify(force: true);
            using (callback) callback.Continue(item.SuggestedFileName, showDialog: true);
            return true;
        }

        public void OnDownloadUpdated(IWebBrowser chromiumWebBrowser, IBrowser browser, DownloadItem item, IDownloadItemCallback callback)
        {
            var id = "dl-" + item.Id;
            if (item.IsInProgress && !callback.IsDisposed) ActiveCallbacks[id] = callback;
            else ActiveCallbacks.TryRemove(id, out _);

            var state = item.IsComplete ? DownloadState.Completed
                      : item.IsCancelled ? DownloadState.Cancelled
                      : item.IsInProgress ? DownloadState.InProgress
                      : DownloadState.Failed;

            var name = !string.IsNullOrWhiteSpace(item.FullPath) ? Path.GetFileName(item.FullPath)
                     : !string.IsNullOrWhiteSpace(item.SuggestedFileName) ? item.SuggestedFileName : "download";

            bool stateChanged = false;
            lock (LockObj)
            {
                var prev = Store.Find(id)?.State;
                stateChanged = prev != state;
                Store.Upsert(new DownloadRecord
                {
                    Id = id,
                    FileName = name,
                    FullPath = item.FullPath ?? "",
                    Url = _isPrivate ? "" : (item.Url ?? ""),
                    ReceivedBytes = item.ReceivedBytes,
                    TotalBytes = item.TotalBytes,
                    State = state,
                    StartedTicks = DateTime.Now.Ticks,
                    IsPrivate = _isPrivate
                });
            }
            if (stateChanged && state != DownloadState.InProgress)
            {
                Diag.Log("downloads", "download " + state.ToString().ToLowerInvariant() + ": " + name + (state == DownloadState.Completed ? " (" + DownloadStore.FormatBytes(item.ReceivedBytes) + ")" : ""),
                    state == DownloadState.Failed ? DiagLevel.Warn : DiagLevel.Ok);
                Save();
            }
            Notify(force: stateChanged);
        }
    }
}

/// <summary>Themed panel shown inside the toolbar Downloads dropdown. Static UI, no flashing.</summary>
sealed class DownloadsPanel : Panel
{
    readonly Panel _list = new() { Dock = DockStyle.Fill, AutoScroll = true };
    readonly Label _title = new() { Text = "Recent downloads", AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold), Location = new Point(10, 8) };
    readonly Button _clearBtn = new() { Text = "Clear list", AutoSize = true, FlatStyle = FlatStyle.Flat, Anchor = AnchorStyles.Top | AnchorStyles.Right };

    public DownloadsPanel()
    {
        Width = 420; Height = 340;
        var header = new Panel { Dock = DockStyle.Top, Height = 36 };
        _clearBtn.Location = new Point(Width - 88, 5);
        _clearBtn.Click += (_, _) => { DownloadManager.ClearList(); RefreshList(); };
        header.Controls.Add(_title);
        header.Controls.Add(_clearBtn);
        Controls.Add(_list);
        Controls.Add(header);
        RefreshList();
    }

    public void RefreshList()
    {
        var p = Theme.Current;
        BackColor = p.MenuBack; ForeColor = p.MenuText;
        _list.BackColor = p.MenuBack; _list.ForeColor = p.MenuText;
        _title.ForeColor = p.Header;
        _clearBtn.BackColor = p.Button; _clearBtn.ForeColor = p.Text; _clearBtn.FlatAppearance.BorderColor = p.ButtonBorder;

        _list.SuspendLayout();
        _list.Controls.Clear();
        var items = DownloadManager.Snapshot();
        if (items.Count == 0)
        {
            _list.Controls.Add(new Label
            {
                Text = "No recent downloads.",
                ForeColor = p.DimText,
                AutoSize = true,
                Location = new Point(12, 16)
            });
            _list.ResumeLayout();
            return;
        }

        int y = 4;
        foreach (var rec in items.Take(30))
        {
            var r = rec;
            var card = new Panel { Location = new Point(8, y), Width = Width - 34, Height = r.State == DownloadState.InProgress ? 78 : 66, BackColor = p.Panel };
            card.Paint += (_, e) => { using var pen = new Pen(p.Border); e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1); };

            var nameLbl = new Label
            {
                Text = (r.IsPrivate ? "[Private] " : "") + r.FileName,
                Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold),
                ForeColor = p.Text,
                AutoEllipsis = true,
                Location = new Point(8, 6),
                Size = new Size(card.Width - 16, 18)
            };
            var statusLbl = new Label
            {
                Text = DownloadStore.FormatProgress(r),
                ForeColor = p.DimText,
                AutoEllipsis = true,
                Location = new Point(8, 24),
                Size = new Size(card.Width - 16, 16)
            };
            card.Controls.Add(nameLbl);
            card.Controls.Add(statusLbl);

            int btnY = 41;
            if (r.State == DownloadState.InProgress)
            {
                var barBg = new Panel { Location = new Point(8, 42), Size = new Size(card.Width - 16, 6), BackColor = p.Border };
                int pct = r.Percent >= 0 ? r.Percent : 30;
                var barFill = new Panel { Location = new Point(0, 0), Size = new Size(Math.Max(4, (card.Width - 16) * pct / 100), 6), BackColor = p.Accent };
                barBg.Controls.Add(barFill);
                card.Controls.Add(barBg);
                btnY = 51;
            }

            int bx = 8;
            Button MakeBtn(string text, Action onClick)
            {
                var b = new Button
                {
                    Text = text, AutoSize = true, Height = 22, Location = new Point(bx, btnY),
                    FlatStyle = FlatStyle.Flat, BackColor = p.Button, ForeColor = p.Text,
                    Font = new Font(SystemFonts.MessageBoxFont!.FontFamily, 8f)
                };
                b.FlatAppearance.BorderColor = p.ButtonBorder;
                b.Click += (_, _) => onClick();
                bx += b.PreferredSize.Width + 6;
                return b;
            }

            if (r.State == DownloadState.InProgress)
            {
                card.Controls.Add(MakeBtn("Cancel", () => { DownloadManager.Cancel(r.Id); RefreshList(); }));
            }
            else if (r.State == DownloadState.Completed)
            {
                card.Controls.Add(MakeBtn("Open file", () => DownloadManager.OpenFile(r)));
                card.Controls.Add(MakeBtn("Show in folder", () => DownloadManager.ShowInFolder(r)));
            }
            else if (!string.IsNullOrEmpty(r.FullPath))
            {
                card.Controls.Add(MakeBtn("Show in folder", () => DownloadManager.ShowInFolder(r)));
            }

            _list.Controls.Add(card);
            y += card.Height + 6;
        }
        _list.ResumeLayout();
    }
}
