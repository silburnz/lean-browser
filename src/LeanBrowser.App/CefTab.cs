using System.Collections.Concurrent;
using CefSharp;
using CefSharp.DevTools;
using CefSharp.Handler;
using CefSharp.WinForms;
using LeanBrowser.Core;

namespace LeanBrowser.App;

interface IBrowserTab
{
    Control View { get; }
    string Url { get; }
    string Title { get; }
    bool IsIeMode { get; }
    bool IsPrivate { get; }
    void Navigate(string url);
    void GoBack();
    void GoForward();
    void Reload();
    void Close();
    event EventHandler? StateChanged;
}

/// <summary>Normal or private tab on embedded Chromium (CEF via CefSharp).</summary>
sealed class CefTab : IBrowserTab
{
    static int _nextId;
    public readonly string Id = "t" + Interlocked.Increment(ref _nextId);
    readonly ChromiumWebBrowser _web;
    readonly MainForm _owner;
    volatile string _url;
    string _title = "";
    public int BlockedCount;
    // Hosts whose document-start ad-block script is registered in this tab (host -> DevTools script id, "" while pending).
    readonly ConcurrentDictionary<string, string> _abScripts = new(StringComparer.OrdinalIgnoreCase);
    DevToolsClient? _devTools;
    internal readonly ConcurrentDictionary<ulong, string> Redirects = new();
    public readonly AutoRefreshController AutoRefresh;
    public string LastBookApptDiag = "";
    public string LastFiltersChanged = "";
    public event EventHandler? StateChanged;
    public event EventHandler<string>? PickFinished;

    public bool IsPrivate { get; }
    public bool IsIeMode => false;
    public Control View => _web;
    public string Url => _url;
    public string Title => _title.Length > 0 ? _title : _url;
    public bool CanGoBack, CanGoForward, IsLoading;
    public ChromiumWebBrowser Browser => _web;

    public CefTab(MainForm owner, string url, bool isPrivate)
    {
        _owner = owner; IsPrivate = isPrivate; _url = url;
        _web = new ChromiumWebBrowser(url, isPrivate ? PrivateSession.Acquire() : null) { Dock = DockStyle.Fill };
        AutoRefresh = new AutoRefreshController(this);
        _web.RequestHandler = new TabRequestHandler(this);
        _web.LifeSpanHandler = new TabLifeSpanHandler(this);
        _web.RenderProcessMessageHandler = new TabRenderHandler(this);
        _web.MenuHandler = new TabMenuHandler(this);
        _web.DownloadHandler = CefSharp.Fluent.DownloadHandler.AskUser();
        _web.JavascriptMessageReceived += OnJsMessage;
        _web.AddressChanged += (_, e) => { _url = e.Address; UI(Changed); };
        _web.TitleChanged += (_, e) => { _title = e.Title ?? ""; UI(() => { if (!IsPrivate) AppState.AddHistory(_url, _title); Changed(); }); };
        _web.LoadingStateChanged += (_, e) =>
        {
            CanGoBack = e.CanGoBack; CanGoForward = e.CanGoForward; IsLoading = e.IsLoading;
            if (!e.IsLoading && !IsPrivate) UI(() => AppState.AddHistory(_url, _title));
            UI(Changed);
        };
    }

    void Changed() => StateChanged?.Invoke(this, EventArgs.Empty);
    internal void UI(Action a)
    {
        if (_web.IsDisposed) return;
        try { if (_owner.InvokeRequired) _owner.BeginInvoke(a); else a(); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
    }

    public void Navigate(string url) => _web.LoadUrl(url);
    public void GoBack() { if (_web.CanGoBack) _web.Back(); }
    public void GoForward() { if (_web.CanGoForward) _web.Forward(); }
    public void Reload() => _web.Reload();
    public void Close()
    {
        AutoRefresh.Stop();
        JobAlertService.OnTabClosed(Id);
        try { _devTools?.Dispose(); } catch { }
        _web.Dispose();
        if (IsPrivate) PrivateSession.Release();
    }
    public MainForm Owner => _owner;

    /// <summary>Registers the ad-block scriptlets/cosmetics for this URL's host with DevTools Page.addScriptToEvaluateOnNewDocument,
    /// so they run at document start, before the site's own scripts. Called from OnBeforeBrowse, i.e. before the request goes out.</summary>
    internal void EnsureAdScript(IBrowser browser, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return;
        if (_abScripts.ContainsKey(u.Host)) return;
        var js = AdBlock.PageScript(url);
        if (js == null) return;
        if (_abScripts.Count >= 40) _ = ResetAdScriptsAsync();
        if (!_abScripts.TryAdd(u.Host, "")) return;
        _ = RegisterAsync(browser, u.Host, js);
    }

    async Task RegisterAsync(IBrowser browser, string host, string js)
    {
        try
        {
            _devTools ??= browser.GetDevToolsClient();
            var r = await _devTools.Page.AddScriptToEvaluateOnNewDocumentAsync(js).ConfigureAwait(false);
            _abScripts[host] = r.Identifier;
        }
        catch { _abScripts.TryRemove(host, out _); /* OnContextCreated still injects, just later */ }
    }

    /// <summary>Removes every registered ad-block script (Shield turned off, engine rebuilt, or too many hosts).</summary>
    internal async Task ResetAdScriptsAsync()
    {
        var ids = _abScripts.ToArray(); _abScripts.Clear();
        if (_devTools == null) return;
        foreach (var kv in ids)
            if (kv.Value.Length > 0) { try { await _devTools.Page.RemoveScriptToEvaluateOnNewDocumentAsync(kv.Value).ConfigureAwait(false); } catch { } }
    }

    /// <summary>Runs a script in every frame (fire and forget).</summary>
    public void RunInAllFrames(string js)
    {
        if (!_web.IsBrowserInitialized) return;
        try { foreach (var f in _web.GetBrowser().GetAllFrames()) if (f.IsValid) f.ExecuteJavaScriptAsync(js); } catch { /* browser closing */ }
    }

    /// <summary>Evaluates a script in every frame and returns the string results (null where nothing answered).</summary>
    public async Task<List<string>> EvalInAllFrames(string js, bool promise = false)
    {
        var results = new List<string>();
        if (!_web.IsBrowserInitialized) return results;
        IFrame[] frames;
        try { frames = _web.GetBrowser().GetAllFrames().Where(f => f.IsValid).ToArray(); } catch { return results; }
        foreach (var f in frames)
        {
            try
            {
                var r = promise ? await f.EvaluateScriptAsPromiseAsync(js, TimeSpan.FromSeconds(20))
                                : await f.EvaluateScriptAsync(js, "about:blank", 1, TimeSpan.FromSeconds(5));
                if (r.Success && r.Result is string s && s.Length > 0) results.Add(s);
            }
            catch { /* frame gone */ }
        }
        return results;
    }

    /// <summary>Sends a chrome.runtime-style message to the ported content scripts in every frame (sync answers).</summary>
    public Task<List<string>> Dispatch(object msg) => EvalInAllFrames("window.__lb ? window.__lb.dispatch(" + Json.Serialize(msg) + ") : null");
    public Task<List<string>> DispatchAsync(object msg) => EvalInAllFrames("return window.__lb ? window.__lb.dispatchAsync(" + Json.Serialize(msg) + ") : null;", promise: true);

    void OnJsMessage(object? sender, JavascriptMessageReceivedEventArgs e)
    {
        if (e.Message is not string raw) return;
        var m = Json.Obj(raw);
        if (m == null || !m.TryGetValue("kind", out var kind)) return;
        var frame = e.Frame;
        if ((string)kind == "ab-hidden")
        {
            // generic class/id hiding (Brave's approach): answer straight from this thread, no UI work involved
            try
            {
                var url = frame.Url ?? "";
                if (!AppState.Sites.IsBlockingEnabled(frame.IsMain ? url : _url)) return;
                var sels = AdBlock.HiddenSelectors(url, m.TryGetValue("classes", out var c) ? c : new object[0], m.TryGetValue("ids", out var i2) ? i2 : new object[0]);
                if (sels.Length > 2 && frame.IsValid) frame.ExecuteJavaScriptAsync("window.__lbAbAdd && window.__lbAbAdd(" + sels + ");");
            }
            catch { }
            return;
        }
        if ((string)kind == "msg" && m.TryGetValue("msg", out var mo) && mo is Dictionary<string, object> msg)
        {
            var id = m.TryGetValue("id", out var i) ? Convert.ToInt32(i) : 0;
            UI(() =>
            {
                object reply = HandlePageMessage(msg, m);
                try { if (frame.IsValid) frame.ExecuteJavaScriptAsync("window.__lb && window.__lb.reply(" + id + "," + Json.Serialize(reply) + ");"); } catch { }
            });
        }
    }

    object HandlePageMessage(Dictionary<string, object> msg, Dictionary<string, object> envelope)
    {
        var type = msg.TryGetValue("type", out var t) ? t as string ?? "" : "";
        switch (type)
        {
            // Job Alert
            case "getState": return JobAlertService.PageState();
            case "scan": JobAlertService.OnScan(Id, msg); return new { ok = true };
            case "markDone": JobAlertService.MarkDone(msg.TryGetValue("jobNumber", out var j) ? j?.ToString() ?? "" : ""); return new { ok = true };
            // Auto Refresh
            case "CONTENT_READY": return new { armed = false, bookApptNewWindow = AppState.BookApptNewWindow };
            case "OPEN_WINDOW":
                if (msg.TryGetValue("url", out var u) && u is string url && (url.StartsWith("http://") || url.StartsWith("https://")))
                    MainForm.OpenNewWindow(url, IsPrivate);
                return new { ok = true };
            case "BOOK_APPT_DIAG": LastBookApptDiag = Json.Serialize(msg); return new { ok = true };
            case "FILTERS_CHANGED": LastFiltersChanged = DateTime.Now.ToString("HH:mm:ss"); AutoRefresh.Note("The filter bar text changed after a refresh. Check your filters."); return new { ok = true };
            case "PICK_DONE":
                var desc = msg.TryGetValue("pickedButton", out var pb) ? Json.Serialize(pb) : "";
                var label = msg.TryGetValue("label", out var lb) ? lb?.ToString() ?? "" : "";
                AutoRefresh.SetPicked(desc, label);
                PickFinished?.Invoke(this, "Picked: " + label);
                return new { ok = true };
            case "PICK_CANCELLED":
                var reason = msg.TryGetValue("reason", out var r) ? r?.ToString() : "";
                PickFinished?.Invoke(this, reason == "unsafe" ? "That control is a booking/allocation control, so it can't be used." : "Pick cancelled.");
                return new { ok = true };
            default: return new { };
        }
    }

    internal void OpenFromPopup(string url) => UI(() => _owner.OpenTab(url, isPrivate: IsPrivate));

    internal void SearchImage(string imageUrl, string engineId) => UI(() =>
    {
        var target = ReverseImageSearch.Build(engineId, imageUrl);
        if (target != null) _owner.OpenTab(target, isPrivate: IsPrivate);
        else MessageBox.Show(_owner, "This image isn't at a public web address (it's a data:, blob:, local or LAN image), so it can't be passed to a search engine by URL.\n\n" +
            "Right-click it, choose Save image as..., then upload the file on the engine's own page (Google Lens, Bing Visual Search, Yandex and TinEye all have an upload button).",
            "Search this image", MessageBoxButtons.OK, MessageBoxIcon.Information);
    });
}

sealed class TabRequestHandler : RequestHandler
{
    readonly CefTab _tab;
    readonly TabResourceHandler _res;
    public TabRequestHandler(CefTab tab) { _tab = tab; _res = new TabResourceHandler(tab); }

    protected override IResourceRequestHandler GetResourceRequestHandler(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request,
        bool isNavigation, bool isDownload, string requestInitiator, ref bool disableDefaultHandling) => _res;

    protected override bool OnBeforeBrowse(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, bool userGesture, bool isRedirect)
    {
        if (frame.IsMain) Interlocked.Exchange(ref _tab.BlockedCount, 0);
        var page = frame.IsMain ? request.Url : _tab.Url;
        if (AppState.Sites.IsBlockingEnabled(page)) _tab.EnsureAdScript(browser, request.Url);
        else if (frame.IsMain) _ = _tab.ResetAdScriptsAsync();
        return false;
    }
}

sealed class TabResourceHandler : ResourceRequestHandler
{
    readonly CefTab _tab;
    public TabResourceHandler(CefTab tab) { _tab = tab; }

    protected override CefReturnValue OnBeforeResourceLoad(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, IRequestCallback callback)
    {
        if (request.ResourceType == ResourceType.MainFrame) return CefReturnValue.Continue;
        var url = request.Url;
        if (!(url.StartsWith("http://") || url.StartsWith("https://") || url.StartsWith("ws://") || url.StartsWith("wss://"))) return CefReturnValue.Continue;
        var page = _tab.Url;
        if (!AppState.Sites.IsBlockingEnabled(page)) return CefReturnValue.Continue;
        var v = AdBlock.Check(url, page, request.ResourceType);
        if (v.Block)
        {
            Interlocked.Increment(ref _tab.BlockedCount);
            // $redirect / redirect-rule: serve the neutered resource (e.g. noop.js, google-ima.js) instead of failing the request
            if (v.RedirectDataUrl != null) { _tab.Redirects[request.Identifier] = v.RedirectDataUrl; return CefReturnValue.Continue; }
            return CefReturnValue.Cancel;
        }
        if (v.RewrittenUrl != null && v.RewrittenUrl != url) request.Url = v.RewrittenUrl; // $removeparam
        return CefReturnValue.Continue;
    }

    protected override IResourceHandler? GetResourceHandler(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request)
    {
        if (!_tab.Redirects.TryRemove(request.Identifier, out var data)) return null;
        var comma = data.IndexOf(',');
        if (!data.StartsWith("data:") || comma < 0) return null;
        var meta = data.Substring(5, comma - 5);
        var b64 = meta.EndsWith(";base64");
        var mime = b64 ? meta.Substring(0, meta.Length - 7) : meta;
        var body = b64 ? Convert.FromBase64String(data.Substring(comma + 1)) : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(data.Substring(comma + 1)));
        return ResourceHandler.FromByteArray(body, string.IsNullOrEmpty(mime) ? "text/plain" : mime);
    }
}

sealed class TabLifeSpanHandler : LifeSpanHandler
{
    readonly CefTab _tab;
    public TabLifeSpanHandler(CefTab tab) { _tab = tab; }

    protected override bool OnBeforePopup(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, string targetUrl, string targetFrameName,
        WindowOpenDisposition targetDisposition, bool userGesture, IPopupFeatures popupFeatures, IWindowInfo windowInfo, IBrowserSettings browserSettings,
        ref bool noJavascriptAccess, out IWebBrowser? newBrowser)
    {
        newBrowser = null;
        // Popup blocking: only user-initiated popups open (as a new tab in the same window and same profile).
        if (userGesture && !string.IsNullOrEmpty(targetUrl)) _tab.OpenFromPopup(targetUrl);
        return true;
    }
}

/// <summary>Injects the ported Totalmobile scripts and cosmetic ad-block CSS as each frame's JS context is created.</summary>
sealed class TabRenderHandler : IRenderProcessMessageHandler
{
    readonly CefTab _tab;
    public TabRenderHandler(CefTab tab) { _tab = tab; }

    public void OnContextCreated(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame)
    {
        var url = frame.Url ?? "";
        if (!(url.StartsWith("http://") || url.StartsWith("https://"))) return;
        if (AppState.TotalmobileFeatures)
        {
            var store = Json.Serialize(new Dictionary<string, object> { ["bookApptNewWindow"] = AppState.BookApptNewWindow });
            frame.ExecuteJavaScriptAsync(Inject.TotalmobileBundle(store));
        }
        var page = frame.IsMain ? url : _tab.Url;
        if (AppState.Sites.IsBlockingEnabled(page))
        {
            // Normally already running from the document-start registration (it guards itself with window.__lbAb).
            // This covers frames the early hook doesn't reach, e.g. cross-site iframes in their own process.
            var js = AdBlock.PageScript(url);
            if (js != null) frame.ExecuteJavaScriptAsync(js);
        }
    }

    public void OnContextReleased(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame) { }
    public void OnFocusedNodeChanged(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IDomNode node) { }
    public void OnUncaughtException(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, JavascriptException exception) { }
}

/// <summary>Adds "Search this image" (reverse image search) and "Open link in private tab" to the page menu.</summary>
sealed class TabMenuHandler : ContextMenuHandler
{
    const int CmdImageBase = 26600, CmdPrivateLink = 26650, CmdNewTabLink = 26651, CmdSaveImage = 26652;
    readonly CefTab _tab;
    public TabMenuHandler(CefTab tab) { _tab = tab; }

    protected override void OnBeforeContextMenu(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IContextMenuParams parameters, IMenuModel model)
    {
        if (!string.IsNullOrEmpty(parameters.LinkUrl))
        {
            model.AddSeparator();
            model.AddItem((CefMenuCommand)CmdNewTabLink, "Open link in new tab");
            if (!_tab.IsPrivate) model.AddItem((CefMenuCommand)CmdPrivateLink, "Open link in private tab");
        }
        if (parameters.MediaType == ContextMenuMediaType.Image && !string.IsNullOrEmpty(parameters.SourceUrl))
        {
            model.AddSeparator();
            model.AddItem((CefMenuCommand)CmdSaveImage, "Save image as...");
            for (int i = 0; i < ReverseImageSearch.All.Length; i++)
                model.AddItem((CefMenuCommand)(CmdImageBase + i), "Search this image with " + ReverseImageSearch.All[i].Name);
        }
    }

    protected override bool OnContextMenuCommand(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IContextMenuParams parameters, CefMenuCommand commandId, CefEventFlags eventFlags)
    {
        int id = (int)commandId;
        if (id >= CmdImageBase && id < CmdImageBase + ReverseImageSearch.All.Length)
        {
            var eng = ReverseImageSearch.All[id - CmdImageBase].Id;
            AppState.ReverseImageEngine = eng;
            _tab.SearchImage(parameters.SourceUrl, eng);
            return true;
        }
        if (id == CmdSaveImage) { browser.GetHost().StartDownload(parameters.SourceUrl); return true; } // goes through the AskUser download handler
        if (id == CmdNewTabLink) { var l = parameters.LinkUrl; _tab.UI(() => _tab.Owner.OpenTab(l, isPrivate: _tab.IsPrivate)); return true; }
        if (id == CmdPrivateLink) { var l = parameters.LinkUrl; _tab.UI(() => _tab.Owner.OpenTab(l, isPrivate: true)); return true; }
        return false;
    }
}
