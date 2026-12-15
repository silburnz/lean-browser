using LeanBrowser.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LeanBrowser.App;

/// <summary>Normal tab on the system Edge WebView2 runtime (Chromium engine, proprietary codecs included).</summary>
sealed class WebViewTab : IBrowserTab
{
    readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    readonly SiteRules _rules;
    readonly IRequestFilter _filter;
    string? _pending;
    public event EventHandler? StateChanged;
    public event EventHandler<string>? NewTabRequested;

    public WebViewTab(SiteRules rules, IRequestFilter filter, string? url)
    {
        _rules = rules; _filter = filter; _pending = url;
        _ = InitAsync();
    }

    async Task InitAsync()
    {
        try
        {
            var env = await BrowserEnvironment.GetAsync();
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            Privacy.Apply(core);

            core.DocumentTitleChanged += (_, _) => Changed();
            core.SourceChanged += (_, _) => Changed();
            core.NavigationCompleted += (_, _) => Changed();
            core.NewWindowRequested += (_, e) => { e.Handled = true; NewTabRequested?.Invoke(this, e.Uri); };

            // Network ad/tracker blocking. Phase 2 replaces HostListFilter with adblock-rust behind IRequestFilter.
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                var page = core.Source ?? "";
                if (!_rules.IsBlockingEnabled(page)) return;
                if (_filter.ShouldBlock(e.Request.Uri, page, Map(e.ResourceContext)))
                    e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "");
            };

            if (_pending != null) { core.Navigate(_pending); _pending = null; }
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("The Microsoft Edge WebView2 Runtime is not installed. It ships with Windows 10/11 updates and Edge; install the Evergreen runtime from Microsoft to use Lean Browser.",
                "Lean Browser", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static RequestKind Map(CoreWebView2WebResourceContext c) => c switch
    {
        CoreWebView2WebResourceContext.Document => RequestKind.Document,
        CoreWebView2WebResourceContext.Script => RequestKind.Script,
        CoreWebView2WebResourceContext.Stylesheet => RequestKind.Stylesheet,
        CoreWebView2WebResourceContext.Image => RequestKind.Image,
        CoreWebView2WebResourceContext.Media => RequestKind.Media,
        CoreWebView2WebResourceContext.Font => RequestKind.Font,
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch => RequestKind.Xhr,
        CoreWebView2WebResourceContext.Ping => RequestKind.Ping,
        CoreWebView2WebResourceContext.Websocket => RequestKind.WebSocket,
        _ => RequestKind.Other,
    };

    void Changed() => StateChanged?.Invoke(this, EventArgs.Empty);

    public Control View => _web;
    public string Url => _web.CoreWebView2?.Source ?? _pending ?? "";
    public string Title => _web.CoreWebView2?.DocumentTitle is { Length: > 0 } t ? t : Url;
    public bool IsIeMode => false;
    public void Navigate(string url) { if (_web.CoreWebView2 != null) _web.CoreWebView2.Navigate(url); else _pending = url; }
    public void GoBack() { if (_web.CanGoBack) _web.GoBack(); }
    public void GoForward() { if (_web.CanGoForward) _web.GoForward(); }
    public void Reload() => _web.Reload();
}

static class BrowserEnvironment
{
    static Task<CoreWebView2Environment>? _env;

    public static Task<CoreWebView2Environment> GetAsync() => _env ??= Create();

    static Task<CoreWebView2Environment> Create()
    {
        var opts = new CoreWebView2EnvironmentOptions
        {
            // Chromium switches that cut background traffic. WebView2 honours most; see ARCHITECTURE.md "Privacy".
            AdditionalBrowserArguments = string.Join(" ", new[]
            {
                "--no-first-run", "--no-default-browser-check", "--disable-sync", "--disable-domain-reliability",
                "--disable-background-networking", "--disable-component-update", "--disable-breakpad",
                "--disable-features=msSmartScreenProtection,AutofillServerCommunication,OptimizationHints,MediaRouter",
            }),
            EnableTrackingPrevention = true,
        };
        return CoreWebView2Environment.CreateAsync(null, AppPaths.UserData, opts);
    }
}

static class Privacy
{
    public static void Apply(CoreWebView2 core)
    {
        var s = core.Settings;
        s.IsPasswordAutosaveEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.IsReputationCheckingRequired = false; // SmartScreen URL lookups to Microsoft
        s.IsStatusBarEnabled = true;
        core.Profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Strict;
    }
}
