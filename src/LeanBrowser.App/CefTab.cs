using CefSharp;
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
        _web.Dispose();
        if (IsPrivate) PrivateSession.Release();
    }
    public MainForm Owner => _owner;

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
        return false;
    }
}

sealed class TabResourceHandler : ResourceRequestHandler
{
    readonly CefTab _tab;
    public TabResourceHandler(CefTab tab) { _tab = tab; }

    protected override CefReturnValue OnBeforeResourceLoad(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, IRequestCallback callback)
    {
        var kind = Map(request.ResourceType);
        if (kind == RequestKind.Document) return CefReturnValue.Continue;
        var page = _tab.Url;
        if (!AppState.Sites.IsBlockingEnabled(page)) return CefReturnValue.Continue;
        if (AdBlock.Engine.ShouldBlock(request.Url, page, kind))
        {
            Interlocked.Increment(ref _tab.BlockedCount);
            return CefReturnValue.Cancel;
        }
        return CefReturnValue.Continue;
    }

    static RequestKind Map(ResourceType t) => t switch
    {
        ResourceType.MainFrame => RequestKind.Document,
        ResourceType.SubFrame => RequestKind.Subdocument,
        ResourceType.Script or ResourceType.Worker or ResourceType.SharedWorker or ResourceType.ServiceWorker => RequestKind.Script,
        ResourceType.Stylesheet => RequestKind.Stylesheet,
        ResourceType.Image or ResourceType.Favicon => RequestKind.Image,
        ResourceType.Media => RequestKind.Media,
        ResourceType.FontResource => RequestKind.Font,
        ResourceType.Xhr => RequestKind.Xhr,
        ResourceType.Ping or ResourceType.CspReport => RequestKind.Ping,
        _ => RequestKind.Other,
    };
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
            var css = AdBlock.Engine.CosmeticCss(url, includeGeneric: frame.IsMain);
            if (css.Length > 0) frame.ExecuteJavaScriptAsync(Inject.CosmeticScript(css));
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
