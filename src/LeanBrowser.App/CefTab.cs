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

/// <summary>Test hook only (--ui-preview, used to screenshot the header under Wine on the build box, where CEF windows don't run):
/// a placeholder tab with no engine.</summary>
sealed class PreviewTab : IBrowserTab
{
    readonly Label _view;
    public PreviewTab(string url, bool priv) { Url = url; IsPrivate = priv; _view = new Label { Dock = DockStyle.Fill, Text = "  (preview: " + url + ")", TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.White }; }
    public Control View => _view;
    public string Url { get; private set; }
    public string Title => NewTabPage.IsNewTab(Url) ? "New tab" : HostPatterns.HostOf(Url) is var h && h.Length > 0 ? char.ToUpperInvariant(h[0]) + h.Substring(1) + " - page title" : Url;
    public bool IsIeMode => false;
    public bool IsPrivate { get; }
    public void Navigate(string url) { Url = url; StateChanged?.Invoke(this, EventArgs.Empty); }
    public void GoBack() { } public void GoForward() { } public void Reload() { } public void Close() { _view.Dispose(); }
    public event EventHandler? StateChanged;
}

/// <summary>Placeholder for a long-idle background tab that was put to sleep to free its Chromium renderer process and RAM.
/// Clicking the tab wakes it immediately (fresh CefTab at the saved URL, restoring volume/mute and zoom).</summary>
sealed class DiscardedTab : IBrowserTab
{
    readonly Panel _view = new() { Dock = DockStyle.Fill };
    public DiscardedTab(string url, string title, TabAudio audio, int zoom)
    {
        Url = url; Title = string.IsNullOrWhiteSpace(title) ? url : title;
        SavedAudio = audio.Copy(); SavedZoom = zoom; SleptAt = DateTime.Now;
    }
    public Control View => _view;
    public string Url { get; private set; }
    public string Title { get; }
    public TabAudio SavedAudio { get; }
    public int SavedZoom { get; }
    public DateTime SleptAt { get; }
    public bool IsIeMode => false;
    public bool IsPrivate => false;
    public void Navigate(string url) { Url = url; StateChanged?.Invoke(this, EventArgs.Empty); }
    public void GoBack() { } public void GoForward() { } public void Reload() { }
    public void Close() { _view.Dispose(); }
    public event EventHandler? StateChanged;
}

/// <summary>Normal or private tab on embedded Chromium (CEF via CefSharp).</summary>
sealed class CefTab : IBrowserTab
{
    static int _nextId;
    public readonly string Id = "t" + Interlocked.Increment(ref _nextId);
    readonly ChromiumWebBrowser _web;
    MainForm _owner;
    public void RebindOwner(MainForm newOwner) => _owner = newOwner;
    volatile string _url;
    string _title = "";
    public int BlockedCount;
    readonly List<System.Threading.Timer> _diagTimers = new();
    // Hosts whose document-start ad-block script is registered in this tab (host -> DevTools script id, "" while pending).
    readonly ConcurrentDictionary<string, string> _abScripts = new(StringComparer.OrdinalIgnoreCase);
    DevToolsClient? _devTools;
    internal readonly ConcurrentDictionary<ulong, string> Redirects = new();
    // Per-page ad-block diagnostics for the Shield menu (reset on each top-level navigation).
    public volatile string AbVia = "", AbHtml = "", AbDevTools = "", AbError = "";
    public int AbScriptlets, AbHide, AbProc, AbFrames, YtAds = -2;
    bool _pageEnabled;
    public readonly AutoRefreshController AutoRefresh;
    public string LastApptLinkDiag = "";
    public string LastFiltersChanged = "";
    public event EventHandler? StateChanged;
    public event EventHandler<string>? PickFinished;

    public bool IsPrivate { get; }
    public bool IsIeMode => false;

    internal bool PasswordsAllowed => PasswordManager.Enabled && !IsPrivate;

    /// <summary>Messages from inject/passwords.js. Private tabs never save or fill. Diagnostics record hosts only.</summary>
    internal void OnPasswordMessage(string op, string host, string user, string pass, IFrame frame)
    {
        if (!PasswordsAllowed) return;
        var key = VaultCore.HostKey(host.Length > 0 ? host : Url);
        switch (op)
        {
            case "ready":
                SendPasswordState(frame, key);
                break;
            case "user-step":
                _pwPendingUser = user;
                break;
            case "submit":
                if (user.Length == 0) user = _pwPendingUser;
                _pwPendingUser = "";
                if (pass.Length == 0) return;
                if (PasswordManager.NeverSave(key)) { Diag.Log("passwords", "login submitted on " + key + ": not offered (Never for this site)"); return; }
                if (PasswordManager.Session.Unlocked && VaultCore.Exists(PasswordManager.Session.Entries, key, user, pass)) return;
                bool update = PasswordManager.Session.Unlocked && PasswordManager.Session.Entries.Any(e => VaultCore.HostKey(e.Host) == key && e.Username == user);
                Diag.Log("passwords", "login submitted on " + key + ": offering to " + (update ? "update" : "save") + " it");
                Owner.OfferSaveLogin(key, user, pass, update);
                break;
            case "pick":
                Owner.PickLogin(this, frame, key);
                break;
            case "filled":
                Diag.Log("passwords", "filled a saved login on " + key, DiagLevel.Ok);
                break;
        }
    }
    string _pwPendingUser = "";

    internal void SendPasswordState(IFrame frame, string key)
    {
        try
        {
            bool un = PasswordManager.Session.Unlocked;
            int n = un ? VaultCore.Matches(PasswordManager.Session.Entries, "https://" + key + "/").Count : 0;
            if (frame.IsValid) frame.ExecuteJavaScriptAsync("window.__lbPwState && window.__lbPwState(" + Json.Serialize(new Dictionary<string, object> { ["unlocked"] = un, ["count"] = n }) + ");");
        }
        catch { }
    }

    internal void FillLogin(IFrame frame, VaultEntry e)
    {
        try { if (frame.IsValid) frame.ExecuteJavaScriptAsync("window.__lbPwFill && window.__lbPwFill(" + Json.Serialize(e.Username) + "," + Json.Serialize(e.Password) + ");"); } catch { }
    }

    internal void RefreshPasswordState()
    {
        try { if (PasswordsAllowed && _web.IsBrowserInitialized) foreach (var f in _web.GetBrowser().GetAllFrames()) if (f.IsValid) SendPasswordState(f, VaultCore.HostKey(f.Url ?? "")); } catch { }
    }

    /// <summary>Menu toggle: start or stop the dislike counts on the current page without a reload.</summary>
    public void SetDislikes(bool on)
    {
        try
        {
            if (!_web.IsBrowserInitialized) return;
            var f = _web.GetMainFrame();
            if (on) { if (TabRenderHandler.IsYouTube(Url)) f.ExecuteJavaScriptAsync(Inject.Resource("inject/ryd.js")); }
            else f.ExecuteJavaScriptAsync("window.__lbRydStop && window.__lbRydStop()");
        }
        catch { }
    }
    public Control View => _web;
    /// <summary>While the crashed-tab page shows, the tab still reports the page that crashed (address bar, session, history).</summary>
    public string Url => CrashedPage.IsCrashed(_url) && _crashedUrl.Length > 0 ? _crashedUrl : _url;
    public string Title => CrashedPage.IsCrashed(_url) ? "This tab crashed" : _title.Length > 0 ? _title : _url;
    readonly TabCrashPolicy _crash = new();
    volatile string _crashedUrl = "";

    /// <summary>The renderer for this tab stopped (out of memory, killed, crashed): reload once by itself, and if it crashes
    /// again within two minutes show the "This tab crashed" page with a Reload button instead of a blank white page.</summary>
    internal void OnRendererCrashed(string status, int code) => UI(() =>
    {
        var url = Url;
        var why = TabCrashPolicy.Describe(status, code);
        var where = IsPrivate ? "a private tab" : (HostPatterns.HostOf(url) is var h && h.Length > 0 ? h : url);
        bool auto = _crash.OnCrash(DateTime.Now) && (url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || NewTabPage.IsNewTab(url));
        Diag.Log("crash", "tab crashed on " + where + ": " + why + " (status " + status + ", code " + code + "); " +
            (auto ? "reloading it once automatically" : "showing the crashed-tab page with Reload (crash " + _crash.Crashes + ", auto-reloads so far " + _crash.AutoReloads + ")"), DiagLevel.Error);
        try
        {
            if (auto) { _crashedUrl = ""; _web.Load(url); }
            else { _crashedUrl = url; _web.Load(CrashedPage.For(url, why, _crash.AutoReloads > 0)); }
        }
        catch (Exception ex) { Diag.Log("crash", "couldn't reload or show the crashed-tab page: " + ex.Message, DiagLevel.Error); }
    });

    /// <summary>Reload pressed on the crashed-tab page (the link goes back to the page): the next crash may auto-reload again.</summary>
    internal void NoteLeavingCrashedPage(string target)
    {
        if (!CrashedPage.IsCrashed(_url)) return;
        bool reload = _crashedUrl.Length > 0 && string.Equals(target, _crashedUrl, StringComparison.Ordinal);
        if (reload) _crash.OnManualReload();
        Diag.Log("crash", reload ? "Reload pressed on the crashed-tab page" : "left the crashed-tab page");
    }
    public bool CanGoBack, CanGoForward, IsLoading;
    public ChromiumWebBrowser Browser => _web;
    /// <summary>YouTube live stream / premiere / "can't play" detected on this tab (inject/live.js).</summary>
    public volatile bool YtLiveOffer;
    public volatile string LiveUrl = "", LiveTitle = "";
    /// <summary>A video/audio on this page failed to decode (inject/media.js): offer Play in player on any site.</summary>
    public volatile bool DecodeFailed;
    public volatile string DecodeUrl = "";
    /// <summary>Show "Play in player": YouTube live/premiere/can't play, any page on a streaming site (Kick, Twitch, Rumble...),
    /// or any page whose video couldn't be decoded.</summary>
    public DateTime LastActive { get; set; } = DateTime.Now;
    public volatile string PlayerBarDismissedUrl = "";
    public bool LiveOffer => StreamSites.Offer(Url, YtLiveOffer, DecodeFailed);
    public bool ShowPlayerBar => LiveOffer && !string.Equals(PlayerBarDismissedUrl, Url, StringComparison.Ordinal);
    /// <summary>What to hand mpv.</summary>
    public string PlayerUrl => DecodeFailed && DecodeUrl.Length > 0 ? DecodeUrl : YtLiveOffer && LiveUrl.Length > 0 ? LiveUrl : Url;
    /// <summary>Why the button shows, for the log and tooltip.</summary>
    public string PlayerReason
    {
        get
        {
            if (DecodeFailed) return "video couldn't be played here";
            var site = StreamSites.StreamSiteOf(Url);
            if (site == "YouTube") return "YouTube live stream, premiere or can't-play video";
            return site.Length > 0 ? site + " stream or video" : "";
        }
    }
    /// <summary>Hidden tabs: tell CEF the browser is hidden (background throttling). Auto Refresh still runs from the host timer.</summary>
    public void SetHidden(bool hidden)
    {
        try { _web.GetBrowserHost()?.WasHidden(hidden); Diag.Log("tabs", (hidden ? "hidden" : "shown") + " tab marked " + (hidden ? "hidden" : "visible") + " to the engine"); }
        catch (Exception ex) { Diag.Log("tabs", "couldn't mark tab visibility: " + ex.Message, DiagLevel.Warn); }
    }

    /// <summary>Tells Chromium when a tab is unselected so its compositor frees GPU/tile surfaces and throttles visual frames
    /// without stopping audio or host-side Auto Refresh.</summary>
    internal void SetBackground(bool background)
    {
        try { if (_web.IsBrowserInitialized) _web.GetBrowserHost()?.WasHidden(background); } catch { }
    }

    /// <summary>What a strict bot-protection site sees: UA, client-hint brands, webdriver, CefSharp globals, cookies. Read-only property reads.</summary>
    async void LogFingerprint(IFrame frame, string url, int status)
    {
        try
        {
            const string js = "(async function(){var d=navigator.userAgentData,b=d?d.brands.map(function(x){return x.brand+' '+x.version}).join(', '):'none';" +
                "var hi={};try{hi=d?await d.getHighEntropyValues(['platform','platformVersion','architecture','bitness','uaFullVersion']):{}}catch(e){}" +
                "" +
                "return 'ua='+navigator.userAgent+' | brands='+b+' | platform='+(hi.platform||'')+' '+(hi.platformVersion||'')+' '+(hi.architecture||'')+' '+(hi.bitness||'')+' | webdriver='+navigator.webdriver+" +
                "' | CefSharp global='+(typeof window.CefSharp!=='undefined'||typeof window.cefSharp!=='undefined')+' | cookies='+navigator.cookieEnabled})()";
            var r = await frame.EvaluateScriptAsPromiseAsync("return " + js + ";", TimeSpan.FromSeconds(10), Inject.BridgeName);
            Diag.Log("compat", BotProtection.StrictSiteOf(url) + ": page loaded (HTTP " + status + ") " + (r.Success ? r.Result as string : "fingerprint check failed: " + r.Message));
        }
        catch (Exception ex) { Diag.Log("compat", "fingerprint check failed: " + ex.Message, DiagLevel.Warn); }
    }

    public CefTab(MainForm owner, string url, bool isPrivate)
    {
        _owner = owner; IsPrivate = isPrivate; _url = url;
        _web = new ChromiumWebBrowser(url, isPrivate ? PrivateSession.Acquire() : null) { Dock = DockStyle.Fill };
        AutoRefresh = new AutoRefreshController(this);
        _web.RequestHandler = new TabRequestHandler(this);
        _web.LifeSpanHandler = new TabLifeSpanHandler(this);
        _web.RenderProcessMessageHandler = new TabRenderHandler(this);
        _web.MenuHandler = new TabMenuHandler(this);
        _web.KeyboardHandler = new TabKeyHandler(this);
        _web.FindHandler = new TabFindHandler(this);
        _web.JavascriptObjectRepository.Settings.JavascriptBindingApiGlobalObjectName = Inject.BridgeName; // no window.CefSharp
        ZoomPercent = AppState.DefaultZoom;
        _web.IsBrowserInitializedChanged += (_, _) => { ApplyZoom(); ApplyAudio(); };
        _web.FrameLoadStart += (_, e) =>
        {
            if (!e.Frame.IsMain) return;
            ApplyZoom();
            bool was;
            lock (_audioFrames) { was = _audioFrames.Count > 0; _audioFrames.Clear(); }
            if (was) UI(() => AudioChanged?.Invoke(this, EventArgs.Empty));
        };
        _web.LoadError += (_, e) =>
        {
            if (e.ErrorCode == CefErrorCode.Aborted) return; // normal when a load is replaced by another
            Diag.Log("navigation", (e.Frame?.IsMain == false ? "frame" : "page") + " failed to load: " + e.ErrorCode + " " + (e.ErrorText ?? "") + " " + (IsPrivate ? "(private tab)" : e.FailedUrl ?? ""), DiagLevel.Error);
        };
        _web.FrameLoadEnd += (_, e) =>
        {
            if (e.Frame.IsMain && BotProtection.IsStrictSite(e.Url)) LogFingerprint(e.Frame, e.Url, e.HttpStatusCode);
            if (!e.Frame.IsMain || !e.Url.StartsWith("http")) return;
            if (!AppState.Sites.IsBlockingEnabled(e.Url)) { Diag.Log("adblock", "Shield off for this site: " + e.Url); return; }
            var blocked = BlockedCount;
            System.Threading.Timer? t = null;
            t = new System.Threading.Timer(_ =>
            {
                Diag.Log("adblock", "page loaded " + e.Url + ": " + blocked + " request(s) blocked" +
                    (AbVia.Length > 0 ? ", " + AbScriptlets + " scriptlet(s) via " + AbVia + ", " + AbHide + " hide rule(s)" : ", page script not reported") +
                    (AbError.Length > 0 ? ", scriptlet error: " + AbError : "") + (YtAds >= 0 ? ", YouTube ad data left: " + YtAds : ""),
                    AbError.Length > 0 ? DiagLevel.Warn : DiagLevel.Info);
                lock (_diagTimers) { if (t != null) { _diagTimers.Remove(t); t.Dispose(); } }
            }, null, 2500, System.Threading.Timeout.Infinite);
            lock (_diagTimers) { if (_diagTimers.Count > 20) { _diagTimers[0].Dispose(); _diagTimers.RemoveAt(0); } _diagTimers.Add(t); }
        };
        _web.DownloadHandler = DownloadManager.CreateHandler(isPrivate);
        _web.JavascriptMessageReceived += OnJsMessage;
        _web.AddressChanged += (_, e) => { _url = e.Address; OnAudioAddressChanged(e.Address); UI(Changed); };
        _web.TitleChanged += (_, e) => { _title = e.Title ?? ""; UI(() => { if (!IsPrivate) AppState.AddHistory(_url, _title); Changed(); }); };
        _web.LoadingStateChanged += (_, e) =>
        {
            CanGoBack = e.CanGoBack; CanGoForward = e.CanGoForward; IsLoading = e.IsLoading;
            if (!e.IsLoading && !IsPrivate) UI(() => { AppState.AddHistory(_url, _title); AppState.AddVisit(_url, _title); });
            if (!e.IsLoading) ApplyZoom();
            UI(Changed);
        };
    }

    void Changed() => StateChanged?.Invoke(this, EventArgs.Empty);

    // ----- page zoom: per tab (Neil, Dec 16 2026). A new tab starts at the global default; changes affect only this tab. -----
    /// <summary>This tab's page zoom in percent.</summary>
    public int ZoomPercent { get; private set; } = 100;

    /// <summary>Applies this tab's zoom to the engine. Chromium keeps zoom per host internally, so it is re-applied whenever this
    /// tab loads a page or is selected; that keeps two tabs on the same site at their own zoom.</summary>
    // ----- per-tab volume and mute (0.5.1): session only, never per site -----
    public readonly TabAudio Audio = new();
    /// <summary>Frames (by identifier) that reported playing sound.</summary>
    readonly HashSet<string> _audioFrames = new();
    public bool AudioPlaying { get { lock (_audioFrames) return _audioFrames.Count > 0; } }
    public event EventHandler? AudioChanged;

    string AudioLabel() { try { return HostPatterns.HostOf(Url) is var h && h.Length > 0 ? h : "(no page)"; } catch { return "(no page)"; } }

    /// <summary>Sets this tab's volume (0-100) and mute. Mute also uses CEF's own audio mute, which silences everything the
    /// tab plays (including sound the page script can't reach).</summary>
    public void SetAudio(int volume, bool muted, string how)
    {
        var next = Audio.Copy();
        next.Volume = volume; next.Muted = muted;
        SetAudioState(next, how);
    }

    public void SetAudioState(TabAudio state, string how)
    {
        var before = Audio.Describe();
        Audio.Volume = state.Volume;
        Audio.Muted = state.Muted;
        Audio.Rate = state.Rate;
        Audio.SetLoop(state.LoopA, state.LoopB, state.LoopEnabled);
        Audio.Rev++;
        ApplyAudio();
        var after = Audio.Describe();
        if (before != after)
            Diag.Log("audio", "tab " + AudioLabel() + ": " + before + " -> " + after + " (" + how + ")");
        UI(() => { AudioChanged?.Invoke(this, EventArgs.Empty); Changed(); });
    }

    public async Task<double?> GetActiveMediaTimeAsync()
    {
        try
        {
            if (!_web.IsBrowserInitialized || _web.IsDisposed) return null;
            var b = _web.GetBrowser();
            if (b == null) return null;
            double? fallback = null;
            foreach (var f in b.GetAllFrames())
            {
                if (!f.IsValid) continue;
                try
                {
                    var res = await f.EvaluateScriptAsync("(function(){try{return window.__lbAudio&&window.__lbAudio.currentTime?window.__lbAudio.currentTime():null;}catch(e){return null;}})()");
                    if (res.Success && res.Result is IDictionary<string, object> d && d.TryGetValue("t", out var tv) && tv != null)
                    {
                        double t = Convert.ToDouble(tv, System.Globalization.CultureInfo.InvariantCulture);
                        bool pl = d.TryGetValue("playing", out var pv) && pv is bool pb && pb;
                        if (pl) return t;
                        if (!fallback.HasValue) fallback = t;
                    }
                }
                catch { }
            }
            return fallback;
        }
        catch { return null; }
    }

    public void ApplyAudio()
    {
        try
        {
            if (!_web.IsBrowserInitialized || _web.IsDisposed) return;
            try { _web.GetBrowserHost()?.SetAudioMuted(Audio.Muted); } catch (Exception ex) { Diag.Log("audio", "CEF mute failed: " + ex.Message, DiagLevel.Warn); }
            var b = _web.GetBrowser();
            if (b == null) return;
            var full = TabAudio.Script(Inject.Resource("inject/tab-audio.js"), Audio);
            foreach (var f in b.GetAllFrames())
            {
                if (!f.IsValid) continue;
                var u = f.Url ?? "";
                if (BotProtection.IsChallengeUrl(u)) continue;
                // the full script installs itself once (and applies the state if it is already there), so strict sites get it on first change
                f.ExecuteJavaScriptAsync(Inject.Bridge(full));
            }
        }
        catch { }
    }

    // ----- 0.6.3: seamless A-B loop, inline YouTube A/B/x buttons, hotkeys -----
    string? _ytKey;

    /// <summary>Loop state changed in the page (YouTube player-bar A / B / x buttons, or the video changed).</summary>
    void OnLoopMessage(Dictionary<string, object> m)
    {
        double? Num(string k)
        {
            if (!m.TryGetValue(k, out var v) || v == null) return null;
            try { var d = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); return double.IsNaN(d) || double.IsInfinity(d) || d < 0 ? null : Math.Round(d, 2); } catch { return null; }
        }
        var action = m.TryGetValue("action", out var a) ? a?.ToString() ?? "" : "";
        int rev = 0;
        try { if (m.TryGetValue("rev", out var rv) && rv != null) rev = Convert.ToInt32(rv, System.Globalization.CultureInfo.InvariantCulture); } catch { }
        double? la = Num("la"), lb = Num("lb");
        bool le = m.TryGetValue("le", out var lv) && lv is bool lbv && lbv;
        UI(() =>
        {
            if (_web.IsDisposed) return;
            if (rev < Audio.Rev) { Diag.Log("audio", "tab " + AudioLabel() + ": ignored an out-of-date loop change from the page (" + action + ")"); return; }
            var before = Audio.Describe();
            Audio.LoopA = la; Audio.LoopB = lb;
            Audio.LoopEnabled = le && la.HasValue && lb.HasValue && lb.Value > la.Value;
            Audio.Rev++;
            ApplyAudio(); // other frames of this tab (embeds) follow the same loop state
            var src = action switch
            {
                "a" => "YouTube player A button",
                "b" => "YouTube player B button",
                "x" => "YouTube player x button",
                "video-changed" => "YouTube video changed, loop cleared",
                _ => "page (" + action + ")",
            };
            Diag.Log("audio", "tab " + AudioLabel() + ": " + before + " -> " + Audio.Describe() + " (" + src + ")");
            AudioChanged?.Invoke(this, EventArgs.Empty);
            Changed();
        });
    }

    /// <summary>A / B / toggle hotkeys (Alt+[ , Alt+] , Alt+\): acts on the frame with the playing video, then mirrors
    /// the resulting loop state into this tab (toolbar badge, Audio dialog, diagnostics).</summary>
    public async Task LoopHotkeyAsync(string action, string how)
    {
        try
        {
            if (!_web.IsBrowserInitialized || _web.IsDisposed) return;
            var b = _web.GetBrowser();
            if (b == null) return;
            var js = "(function(){try{if(!window.__lbAudio)return null;if(window.__lbAudio.act)window.__lbAudio.act(" + Json.Serialize(action) + ",true);var s=window.__lbAudio.state();var c=window.__lbAudio.currentTime();s.hasMedia=!!c;s.mediaPlaying=!!(c&&c.playing);return s;}catch(e){return null;}})()";
            Dictionary<string, object>? best = null;
            foreach (var f in b.GetAllFrames())
            {
                if (!f.IsValid) continue;
                try
                {
                    var res = await f.EvaluateScriptAsync(js, timeout: TimeSpan.FromSeconds(2));
                    if (!res.Success || res.Result is not IDictionary<string, object> d) continue;
                    var st = d.ToDictionary(kv => kv.Key, kv => kv.Value);
                    if (!(st.TryGetValue("hasMedia", out var hm) && hm is bool hb && hb)) continue;
                    bool playing = st.TryGetValue("mediaPlaying", out var mp) && mp is bool pb && pb;
                    if (playing) { best = st; break; }
                    best ??= st;
                }
                catch { }
            }
            if (_web.IsDisposed) return;
            if (best == null) { Diag.Log("audio", "tab " + AudioLabel() + ": " + how + " ignored, no video/audio in this tab", DiagLevel.Warn); return; }
            double? Num(string k)
            {
                if (!best.TryGetValue(k, out var v) || v == null) return null;
                try { var d = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); return double.IsNaN(d) || d < 0 ? null : Math.Round(d, 2); } catch { return null; }
            }
            var before = Audio.Describe();
            Audio.LoopA = Num("la"); Audio.LoopB = Num("lb");
            Audio.LoopEnabled = best.TryGetValue("le", out var le) && le is bool leb && leb && Audio.LoopA.HasValue && Audio.LoopB.HasValue && Audio.LoopB > Audio.LoopA;
            Audio.Rev++;
            ApplyAudio();
            Diag.Log("audio", "tab " + AudioLabel() + ": " + before + " -> " + Audio.Describe() + " (" + how + ")");
            AudioChanged?.Invoke(this, EventArgs.Empty);
            Changed();
        }
        catch (Exception ex) { Diag.Log("audio", "loop hotkey failed: " + ex.Message, DiagLevel.Warn); }
    }

    /// <summary>Clears the A-B loop when a YouTube tab moves to a different video (address change / SPA navigation).</summary>
    void OnAudioAddressChanged(string? address)
    {
        try
        {
            var key = TabAudio.YouTubeVideoKey(address);
            var prev = _ytKey;
            _ytKey = key;
            if (prev == null || key == null || prev == key || !Audio.HasLoopPoints) return;
            UI(() =>
            {
                if (_web.IsDisposed || !Audio.HasLoopPoints) return;
                var before = Audio.Describe();
                Audio.ClearLoop();
                Audio.Rev++;
                ApplyAudio();
                Diag.Log("audio", "tab " + AudioLabel() + ": " + before + " -> " + Audio.Describe() + " (YouTube video changed, loop cleared)");
                AudioChanged?.Invoke(this, EventArgs.Empty);
                Changed();
            });
        }
        catch { }
    }

    /// <summary>Injects the volume script into a frame with this tab's current state.</summary>
    internal void InjectAudio(IFrame frame)
    {
        try { frame.ExecuteJavaScriptAsync(TabAudio.Script(Inject.Resource("inject/tab-audio.js"), Audio)); } catch { }
    }

    void OnNewTabMessage(Dictionary<string, object> m)
    {
        string S(string k) => m.TryGetValue(k, out var v) && v != null ? v.ToString() ?? "" : "";
        int I(string k) => m.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : -1;
        var act = S("action");
        bool changed = false;
        switch (act)
        {
            case "add-pin":
                if (AppState.HomePins.Add(S("title"), S("url"))) { AppState.SaveHomePins(); Diag.Log("settings", "added Home pin: " + S("url")); changed = true; }
                break;
            case "edit-pin":
                if (AppState.HomePins.Update(I("index"), S("title"), S("url"))) { AppState.SaveHomePins(); Diag.Log("settings", "edited Home pin #" + I("index")); changed = true; }
                break;
            case "remove-pin":
                if (AppState.HomePins.Remove(I("index"))) { AppState.SaveHomePins(); Diag.Log("settings", "removed Home pin #" + I("index")); changed = true; }
                break;
            case "move-pin":
                if (AppState.HomePins.Move(I("from"), I("to"))) { AppState.SaveHomePins(); Diag.Log("settings", "reordered Home pin " + I("from") + " -> " + I("to")); changed = true; }
                break;
            case "toggle-most-used":
                bool show = m.TryGetValue("show", out var sv) && sv is bool sb && sb;
                AppState.ShowMostUsed = show;
                Diag.Log("settings", "Home Most used " + (show ? "shown" : "hidden"));
                changed = true;
                break;
            case "hide-most-used-site":
                var site = S("site");
                if (AppState.MostUsedBlocked.Add(site)) { AppState.SaveMostUsedBlocked(); Diag.Log("settings", "permanently hid Most used site: " + site); changed = true; }
                break;
            case "clear-most-used-blocklist":
                AppState.MostUsedBlocked.Clear(); AppState.SaveMostUsedBlocked();
                Diag.Log("settings", "restored hidden Most used sites");
                changed = true;
                break;
        }
        if (changed) _owner.ReloadAllNewTabs();
    }

    void OnAudioMessage(IFrame? frame, Dictionary<string, object> m)
    {
        bool playing = m.TryGetValue("playing", out var p) && p is bool pb && pb;
        var id = frame?.Identifier ?? "main";
        bool changed;
        lock (_audioFrames) changed = playing ? _audioFrames.Add(id) && _audioFrames.Count == 1 : _audioFrames.Remove(id) && _audioFrames.Count == 0;
        if (changed) { Diag.Log("audio", "tab " + AudioLabel() + (playing ? ": started playing sound" : ": stopped playing sound") + " (" + Audio.Describe() + ")"); UI(() => AudioChanged?.Invoke(this, EventArgs.Empty)); }
    }

    public void ApplyZoom()
    {
        try { if (_web.IsBrowserInitialized && !_web.IsDisposed) _web.GetBrowserHost()?.SetZoomLevel(Scaling.PercentToLevel(ZoomPercent)); } catch { }
    }

    /// <summary>dir &gt; 0 zooms in a step, dir &lt; 0 out, 0 resets to the global default. Returns the new percent.</summary>
    public int ChangeZoom(int dir, string how)
    {
        var before = ZoomPercent;
        ZoomPercent = dir == 0 ? AppState.DefaultZoom : Scaling.Step(ZoomPercent, dir);
        ApplyZoom();
        if (before != ZoomPercent) Diag.Log("zoom", "tab zoom " + before + "% -> " + ZoomPercent + "% (" + how + ")");
        UI(Changed);
        return ZoomPercent;
    }

    public void SetZoom(int percent, string how)
    {
        var before = ZoomPercent; ZoomPercent = Scaling.Clamp(percent); ApplyZoom();
        if (before != ZoomPercent) Diag.Log("zoom", "tab zoom " + before + "% -> " + ZoomPercent + "% (" + how + ")");
        UI(Changed);
    }

    // ----- find in page -----
    public event Action<int, int>? FindResult;
    internal void OnFindResult(int count, int active) => UI(() => FindResult?.Invoke(count, active));
    public void Find(string text, bool forward, bool matchCase, bool findNext)
    {
        try
        {
            if (!_web.IsBrowserInitialized) return;
            var host = _web.GetBrowserHost();
            if (string.IsNullOrEmpty(text)) { host.StopFinding(true); return; }
            host.Find(text, forward, matchCase, findNext);
        }
        catch (Exception ex) { Diag.Log("find", "find failed: " + ex.Message, DiagLevel.Warn); }
    }
    public void StopFind() { try { if (_web.IsBrowserInitialized) _web.GetBrowserHost().StopFinding(true); } catch { } }

    // ----- print / PDF -----
    public void Print() { try { _web.GetBrowserHost().Print(); Diag.Log("print", "print dialog opened"); } catch (Exception ex) { Diag.Log("print", "print failed: " + ex.Message, DiagLevel.Error); } }
    public Task<bool> SavePdfAsync(string path) => _web.PrintToPdfAsync(path, new PdfPrintSettings { PrintBackground = true });
    internal void UI(Action a)
    {
        if (_web.IsDisposed) return;
        try { if (_owner.InvokeRequired) _owner.BeginInvoke(a); else a(); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
    }

    public void Navigate(string url) => _web.LoadUrl(url);
    public void GoBack() { if (_web.CanGoBack) _web.Back(); }
    public void GoForward() { if (_web.CanGoForward) _web.Forward(); }
    public void Reload()
    {
        if (CrashedPage.IsCrashed(_url) && _crashedUrl.Length > 0) { Diag.Log("crash", "Reload (toolbar/F5) on the crashed-tab page"); _crash.OnManualReload(); _web.Load(_crashedUrl); return; }
        _web.Reload();
    }
    public void Close()
    {
        AutoRefresh.Stop();
#if !STANDARD
        JobAlertService.OnTabClosed(Id);
#endif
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
        if (js == null) { AbDevTools = "engine not ready when " + u.Host + " started loading"; AdLog.Write("devtools: no script for " + u.Host + " (engine not ready yet)"); return; }
        if (_abScripts.Count >= 40) _ = ResetAdScriptsAsync();
        if (!_abScripts.TryAdd(u.Host, "")) return;
        _ = RegisterAsync(browser, u.Host, AdblockScript.WithVia(js, "devtools"));
    }

    async Task RegisterAsync(IBrowser browser, string host, string js)
    {
        try
        {
            _devTools ??= browser.GetDevToolsClient();
            if (!_pageEnabled) { await _devTools.Page.EnableAsync().ConfigureAwait(false); _pageEnabled = true; } // some Chromium builds only run new-document scripts with Page enabled
            var r = await _devTools.Page.AddScriptToEvaluateOnNewDocumentAsync(js).ConfigureAwait(false);
            _abScripts[host] = r.Identifier;
            AbDevTools = "registered for " + host;
            AdLog.Write("devtools: registered document-start script for " + host + " (id " + r.Identifier + ", " + js.Length / 1024 + " KB)");
        }
        catch (Exception ex)
        {
            _abScripts.TryRemove(host, out _);
            AbDevTools = "failed: " + ex.Message;
            AdLog.Write("devtools: FAILED for " + host + ": " + ex.GetType().Name + ": " + ex.Message + " (the HTML and context paths still inject)");
        }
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
        if ((string)kind == "pw")
        {
            try
            {
                string Str(string k) => m.TryGetValue(k, out var v) && v != null ? v.ToString() ?? "" : "";
                var op = Str("op"); var host = Str("host"); var user = Str("username"); var pass = Str("password");
                var fr = frame;
                UI(() => OnPasswordMessage(op, host, user, pass, fr));
            }
            catch { }
            return;
        }
        if ((string)kind == "audio")
        {
            try { OnAudioMessage(frame, m); } catch { }
            return;
        }
        if ((string)kind == "abloop")
        {
            try { OnLoopMessage(m); } catch { }
            return;
        }
        if ((string)kind == "ntp")
        {
            try { if (NewTabPage.IsNewTab(frame?.Url ?? _url)) UI(() => OnNewTabMessage(m)); } catch { }
            return;
        }
        if ((string)kind == "zoom")
        {
            try { int dir = m.TryGetValue("dir", out var dv) && dv != null ? Convert.ToInt32(dv) : 0; if (dir != 0) UI(() => ChangeZoom(dir > 0 ? 1 : -1, "Ctrl+scroll")); } catch { }
            return;
        }
        if ((string)kind == "link")
        {
            try
            {
                string S(string k) => m.TryGetValue(k, out var v) && v != null ? v.ToString() ?? "" : "";
                var u = S("url");
                if (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    OpenLinkTab(u, m.TryGetValue("fg", out var fv) && fv is bool fb && fb, S("how") + ", page had cancelled the click");
            }
            catch { }
            return;
        }
        if ((string)kind == "media")
        {
            try
            {
                string S(string k) => m.TryGetValue(k, out var v) && v != null ? v.ToString() ?? "" : "";
                int code = m.TryGetValue("code", out var cv) && cv != null ? Convert.ToInt32(cv) : 0;
                if (!StreamSites.IsDecodeFailure(code)) return;
                var fu = S("frame");
                // an embedded player on a streaming site: hand mpv the player's own page; otherwise the tab's page
                var target = !frame.IsMain && StreamSites.StreamSiteOf(fu).Length > 0 ? fu : Url;
                bool first = !DecodeFailed;
                DecodeFailed = true; DecodeUrl = target;
                if (first) Diag.Log("player", "a " + S("tag") + " on " + (IsPrivate ? "a private tab" : HostPatterns.HostOf(Url)) + " couldn't be played here (" + (code == 3 ? "decode error" : "format or codec not supported") + (S("message").Length > 0 ? ": " + S("message") : "") + "): Play in player offered", DiagLevel.Warn);
                this.UI(this.Changed);
            }
            catch { }
            return;
        }
        if ((string)kind == "live")
        {
            try
            {
                bool B(string k) => m.TryGetValue(k, out var v) && v is bool b && b;
                string S(string k) => m.TryGetValue(k, out var v) && v != null ? v.ToString() ?? "" : "";
                bool offer = B("watch") && (B("live") || B("premiere") || B("cantPlay"));
                if (offer != this.YtLiveOffer || (offer && S("url") != this.LiveUrl))
                    Diag.Log("player", offer ? "YouTube " + (B("cantPlay") ? "\"can't play this video\"" : B("premiere") ? "premiere" : "live stream") + " detected: Play in player available" : "left a YouTube live/premiere page");
                this.YtLiveOffer = offer; this.LiveUrl = S("url"); this.LiveTitle = S("title");
                this.UI(this.Changed);
            }
            catch { }
            return;
        }
        if ((string)kind == "ryd")
        {
            try
            {
                string Str(string k) => m.TryGetValue(k, out var v) ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
                bool ok = m.TryGetValue("ok", out var ov) && ov is bool ob && ob;
                Diag.Log("dislikes", "video " + Str("id") + ": " + (ok ? "dislikes " + Str("dislikes") : "fetch failed: " + Str("error")), ok ? DiagLevel.Ok : DiagLevel.Warn);
            }
            catch { }
            return;
        }
        if ((string)kind == "ab-status")
        {
            try
            {
                string Str(string k) => m.TryGetValue(k, out var v) ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
                int Int(string k) => m.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture) : 0;
                bool top = m.TryGetValue("top", out var tv) && tv is bool tb && tb;
                Interlocked.Increment(ref AbFrames);
                if (top)
                {
                    AbVia = Str("via"); AbScriptlets = Int("scriptlets"); AbHide = Int("hide"); AbProc = Int("proc"); AbError = Str("error");
                    if (m.ContainsKey("ytAds")) YtAds = Int("ytAds");
                    UI(Changed);
                }
                AdLog.Write($"page: {Str("when")} via={Str("via")} scriptlets={Int("scriptlets")} hide={Int("hide")} proc={Int("proc")}" +
                    (m.ContainsKey("ytAds") ? " ytAds=" + Int("ytAds") : "") + (Str("error").Length > 0 ? " ERROR=" + Str("error") : "") + (top ? " top " : " frame ") + Str("url"));
            }
            catch { }
            return;
        }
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
#if !STANDARD
            case "getState": return JobAlertService.PageState();
            case "scan": JobAlertService.OnScan(Id, msg); return new { ok = true };
            case "markDone": JobAlertService.MarkDone(msg.TryGetValue("jobNumber", out var j) ? j?.ToString() ?? "" : ""); return new { ok = true };
#endif
            // Auto Refresh
            case "CONTENT_READY": return new { armed = false, apptLinkNewWindow = AppState.ApptLinkNewWindow };
            case "OPEN_WINDOW":
                if (msg.TryGetValue("url", out var u) && u is string url && (url.StartsWith("http://") || url.StartsWith("https://")))
                    MainForm.OpenNewWindow(url, IsPrivate);
                return new { ok = true };
            case "APPT_LINK_DIAG": LastApptLinkDiag = Json.Serialize(msg); return new { ok = true };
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

    internal void OpenFromPopup(string url) => OpenLinkTab(url, true, "new-tab link");

    string _lastLink = ""; DateTime _lastLinkAt;
    /// <summary>Opens a link from this page in a new tab next to this one. The engine (OnBeforePopup) and the page fallback
    /// script (links whose click the page swallowed) can both report one click, so a repeat within 1.5 s is ignored.</summary>
    internal void OpenLinkWindow(string url, string how) => UI(() =>
    {
        Diag.Log("tabs", "link opened in a new window (" + how + "): " + (IsPrivate ? "(private tab)" : url));
        MainForm.OpenNewWindow(url, IsPrivate);
    });

    internal void OpenLinkTab(string url, bool foreground, string how) => UI(() =>
    {
        if (url == _lastLink && (DateTime.Now - _lastLinkAt).TotalMilliseconds < 1500) { Diag.Log("tabs", "same link reported twice (" + how + "), opened once"); return; }
        _lastLink = url; _lastLinkAt = DateTime.Now;
        _owner.OpenLinkTab(this, url, foreground, how);
    });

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
    protected override void OnRenderProcessTerminated(IWebBrowser chromiumWebBrowser, IBrowser browser, CefTerminationStatus status, int errorCode, string errorMessage)
    {
        Diag.Log("crash", "page renderer stopped: " + status + " (code " + errorCode + ") " + (errorMessage ?? ""), DiagLevel.Error);
        _tab.OnRendererCrashed(status.ToString(), errorCode);
    }

    readonly CefTab _tab;
    readonly TabResourceHandler _res;
    public TabRequestHandler(CefTab tab) { _tab = tab; _res = new TabResourceHandler(tab); }

    protected override IResourceRequestHandler GetResourceRequestHandler(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request,
        bool isNavigation, bool isDownload, string requestInitiator, ref bool disableDefaultHandling) => _res;

    /// <summary>Middle-click, Ctrl+click, Ctrl+Shift+click and Shift+click on normal links arrive here in CEF (not OnBeforePopup).</summary>
    protected override bool OnOpenUrlFromTab(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, string targetUrl, WindowOpenDisposition targetDisposition, bool userGesture)
    {
        var kind = LinkOpenRules.For(targetDisposition.ToString(), userGesture, targetUrl);
        switch (kind)
        {
            case LinkOpen.CurrentTab:
                return false;
            case LinkOpen.Cancel:
                if (!string.IsNullOrEmpty(targetUrl)) Diag.Log("tabs", "blocked a non-click tab open (" + targetDisposition + ")");
                return true;
            case LinkOpen.Popup:
                return false;
            case LinkOpen.NewWindow:
                _tab.OpenLinkWindow(targetUrl, "Shift+click or new-window link");
                return true;
            case LinkOpen.BackgroundTab:
                _tab.OpenLinkTab(targetUrl, false, "middle-click or Ctrl+click");
                return true;
            default:
                _tab.OpenLinkTab(targetUrl, true, targetDisposition == WindowOpenDisposition.NewForegroundTab ? "Ctrl+Shift+click or new-tab link" : "link (" + targetDisposition + ")");
                return true;
        }
    }

    protected override bool OnBeforeBrowse(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, bool userGesture, bool isRedirect)
    {
        if (frame.IsMain && !isRedirect)
        {
            _tab.NoteLeavingCrashedPage(request.Url);
            _tab.DecodeFailed = false; _tab.DecodeUrl = "";
            Interlocked.Exchange(ref _tab.BlockedCount, 0);
            _tab.AbVia = ""; _tab.AbHtml = ""; _tab.AbError = ""; _tab.AbScriptlets = 0; _tab.AbHide = 0; _tab.AbProc = 0; _tab.AbFrames = 0; _tab.YtAds = -2;
        }
        var page = frame.IsMain ? request.Url : _tab.Url;
        if (BotProtection.IsStrictSite(page) || BotProtection.IsChallengeUrl(request.Url))
        {
            if (frame.IsMain) { _ = _tab.ResetAdScriptsAsync(); Diag.Log("compat", BotProtection.StrictSiteOf(page) + ": opening with network ad blocking only (no scriptlets, cosmetic script or HTML rewriting); challenge requests are never blocked"); }
        }
        else if (AppState.Sites.IsBlockingEnabled(page)) _tab.EnsureAdScript(browser, request.Url);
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
        if (BotProtection.IsChallengeUrl(url)) return CefReturnValue.Continue; // Cloudflare / Kasada / captcha: never blocked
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

    /// <summary>Strict bot-protection sites: log challenge requests and failed (4xx/5xx) requests, path only, so a
    /// "too many attempts" can be traced in the diagnostics report.</summary>
    protected override void OnResourceLoadComplete(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, IResponse response, UrlRequestStatus status, long receivedContentLength)
    {
        try
        {
            var url = request.Url ?? "";
            var page = request.ResourceType == ResourceType.MainFrame ? url : _tab.Url;
            if (!BotProtection.IsStrictSite(page)) return;
            int code = response?.StatusCode ?? 0;
            bool challenge = BotProtection.IsChallengeUrl(url);
            if (!challenge && code < 400 && status == UrlRequestStatus.Success) return;
            var u = new Uri(url);
            var path = u.AbsolutePath.Length > 70 ? u.AbsolutePath.Substring(0, 70) + "..." : u.AbsolutePath;
            Diag.Log("compat", BotProtection.StrictSiteOf(page) + ": " + request.Method + " " + u.Host + path + " -> " + code + " " + status + (challenge ? " (challenge)" : "") + " [" + request.ResourceType + "]",
                code == 429 || code == 403 ? DiagLevel.Warn : DiagLevel.Info);
        }
        catch { /* diagnostics only */ }
    }

    /// <summary>Document-start injection that doesn't depend on DevTools: for HTML documents on hosts with scriptlets, our
    /// script element goes in before the page's first script, carrying the page's CSP nonce.</summary>
    protected override IResponseFilter? GetResourceResponseFilter(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, IResponse response)
    {
        try
        {
            if (request.ResourceType != ResourceType.MainFrame && request.ResourceType != ResourceType.SubFrame) return null;
            if (response.StatusCode != 200 || !(response.MimeType ?? "").StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return null;
            var url = request.Url;
            if (url.IndexOf(string.Concat("total", "mobile"), StringComparison.OrdinalIgnoreCase) >= 0) return null; // these pages are never rewritten
            var page = request.ResourceType == ResourceType.MainFrame ? url : _tab.Url;
            if (BotProtection.IsStrictSite(page) || BotProtection.IsStrictSite(url) || BotProtection.IsChallengeUrl(url)) return null; // left untouched
            if (!AppState.Sites.IsBlockingEnabled(page)) return null;
            var info = AdBlock.PageInfo(url);
            if (info == null || info.Scriptlets == 0) return null; // only pages with scriptlets need the early slot
            var host = new Uri(url).Host; bool main = request.ResourceType == ResourceType.MainFrame;
            return new HtmlInjectFilter(AdblockScript.ForHtml(AdblockScript.WithVia(info.Script, "html")), outcome =>
            {
                if (main) _tab.AbHtml = outcome;
                AdLog.Write("html: " + host + (main ? " (top)" : " (frame)") + ": " + outcome);
            });
        }
        catch (Exception ex) { AdLog.Write("html: filter setup failed: " + ex.Message); return null; }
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
        // Popup blocking: only user-initiated popups open. window.open() popups (sign-in and captcha windows) open as a real
        // popup window that keeps window.opener, so the page gets its answer back; links with target=_blank open as a new tab.
        // Middle-click / Ctrl+click on a link = NewBackgroundTab, Ctrl+Shift+click = NewForegroundTab (opened next to this tab).
        var kind = LinkOpenRules.For(targetDisposition.ToString(), userGesture, targetUrl);
        switch (kind)
        {
            case LinkOpen.Cancel:
                if (!string.IsNullOrEmpty(targetUrl)) Diag.Log("tabs", "blocked a popup that wasn't started by a click (" + targetDisposition + ")");
                return true;
            case LinkOpen.Popup:
                Diag.Log("compat", "popup window allowed (keeps opener) for " + (BotProtection.StrictSiteOf(_tab.Url).Length > 0 ? BotProtection.StrictSiteOf(_tab.Url) : "a site") + (_tab.IsPrivate ? " (private tab)" : ""));
                return false;
            case LinkOpen.NewWindow:
                _tab.OpenLinkWindow(targetUrl, "Shift+click or new-window popup");
                return true;
            case LinkOpen.BackgroundTab:
                _tab.OpenLinkTab(targetUrl, false, "middle-click or Ctrl+click");
                return true;
            default:
                _tab.OpenLinkTab(targetUrl, true, targetDisposition == WindowOpenDisposition.NewForegroundTab ? "Ctrl+Shift+click or a new-tab link" : "link opening a " + targetDisposition);
                return true;
        }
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
        // Strict bot-protection sites (Kick) and challenge/captcha frames: inject nothing at all.
        if (BotProtection.IsChallengeUrl(url) || BotProtection.IsStrictSite(url) || BotProtection.IsStrictSite(_tab.Url))
        {
            if (frame.IsMain) Diag.Log("compat", BotProtection.StrictSiteOf(url) + ": strict bot-protection mode, no scripts injected into the page");
            return;
        }
        if (AppState.PageScriptsEnabled)
        {
            var store = Json.Serialize(new Dictionary<string, object> { ["apptLinkNewWindow"] = AppState.ApptLinkNewWindow });
            // Job Alert and Total Filters only on Totalmobile hosts (or "Also run on this site"); Auto Refresh on any page, idle until switched on.
#if STANDARD
            var tm = false;
#else
            var tm = SiteGate.TotalmobileAllowed(url, frame.IsMain ? url : _tab.Url);
#endif
            frame.ExecuteJavaScriptAsync(Inject.PageBundle(store, tm));
        }
        if (_tab.PasswordsAllowed) frame.ExecuteJavaScriptAsync(Inject.Resource("inject/passwords.js"));
        var page = frame.IsMain ? url : _tab.Url;
        if (AppState.Sites.IsBlockingEnabled(page))
        {
            // Normally already running from the document-start registration (it guards itself with window.__lbAb).
            // This covers frames the early hook doesn't reach, e.g. cross-site iframes in their own process.
            var js = AdBlock.PageScript(url);
            if (js != null) frame.ExecuteJavaScriptAsync(AdblockScript.WithVia(js, "context"));
        }
        // Return YouTube Dislike counts (read-only), normal and private tabs alike; inject/ryd.js guards itself.
        if (AppState.ShowDislikes && frame.IsMain && IsYouTube(url)) frame.ExecuteJavaScriptAsync(Inject.Resource("inject/ryd.js"));
        if (frame.IsMain && IsYouTube(url)) frame.ExecuteJavaScriptAsync(Inject.Resource("inject/live.js"));
        if (frame.IsMain) frame.ExecuteJavaScriptAsync(Inject.Bridge(ZoomWheelJs)); // Ctrl+scroll zooms this tab only
        frame.ExecuteJavaScriptAsync(Inject.Resource("inject/links.js")); // middle/Ctrl+click on links the page swallowed
        frame.ExecuteJavaScriptAsync(Inject.Resource("inject/media.js")); // "can't play this video" -> offer Play in player
        // Per-tab volume: every http(s) frame, except challenge/captcha frames, and strict bot-protection sites (Kick) only
        // once this tab's volume or mute has been changed (their pages stay untouched otherwise).
        if (!BotProtection.IsChallengeUrl(url) && (!(BotProtection.IsStrictSite(url) || BotProtection.IsStrictSite(_tab.Url)) || !_tab.Audio.IsDefault))
            _tab.InjectAudio(frame);
    }

    internal static bool IsYouTube(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Host == "youtube.com" || u.Host.EndsWith(".youtube.com"));

    /// <summary>Ctrl+scroll: stop Chromium's own per-site zoom and ask the host to zoom this tab one step (at most every 120 ms).</summary>
    const string ZoomWheelJs = "(function(){if(window.__lbZoomWheel)return;window.__lbZoomWheel=1;var last=0;window.addEventListener('wheel',function(e){if(!e.ctrlKey)return;e.preventDefault();var n=Date.now();if(n-last<120)return;last=n;try{CefSharp.PostMessage(JSON.stringify({kind:'zoom',dir:e.deltaY<0?1:-1}));}catch(x){}},{passive:false,capture:true});})();";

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

    sealed class Entry
    {
        public readonly int Id; public readonly string Label; public readonly bool Enabled, Checked, Separator; public readonly List<Entry>? Sub;
        public Entry(int id, string label, bool enabled, bool chk, bool sep, List<Entry>? sub) { Id = id; Label = label; Enabled = enabled; Checked = chk; Separator = sep; Sub = sub; }
    }

    static List<Entry> Copy(IMenuModel m)
    {
        var list = new List<Entry>();
        for (int i = 0; i < m.Count; i++)
        {
            var t = m.GetTypeAt(i);
            if (t == MenuItemType.Separator) { if (list.Count > 0 && !list[list.Count - 1].Separator) list.Add(new Entry(0, "", false, false, true, null)); continue; }
            var label = (m.GetLabelAt(i) ?? "").Replace("&&", "").Replace("&", "").Replace("", "&&");
            var sub = t == MenuItemType.SubMenu && m.GetSubMenuAt(i) is IMenuModel sm ? Copy(sm) : null;
            list.Add(new Entry((int)m.GetCommandIdAt(i), label, m.IsEnabledAt(i), m.IsCheckedAt(i), false, sub));
        }
        while (list.Count > 0 && list[list.Count - 1].Separator) list.RemoveAt(list.Count - 1);
        return list;
    }

    /// <summary>Chromium's own context menu is a native popup clamped only to the screen; ours is a WinForms menu that
    /// MenuFit keeps inside the browser window (submenus included). Commands still run through CEF via the callback.</summary>
    protected override bool RunContextMenu(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IContextMenuParams parameters, IMenuModel model, IRunContextMenuCallback callback)
    {
        List<Entry> items;
        try { items = Copy(model); } catch { return false; }
        if (items.Count == 0) { callback.Cancel(); return true; }
        _tab.UI(() =>
        {
            bool done = false;
            var menu = new ContextMenuStrip();
            void Fill(ToolStripItemCollection into, List<Entry> src)
            {
                foreach (var e in src)
                {
                    if (e.Separator) { into.Add(new ToolStripSeparator()); continue; }
                    var mi = new ToolStripMenuItem(e.Label) { Enabled = e.Enabled, Checked = e.Checked };
                    if (e.Sub != null) Fill(mi.DropDownItems, e.Sub);
                    else { int id = e.Id; mi.Click += (_, _) => { if (done) return; done = true; callback.Continue((CefMenuCommand)id, CefEventFlags.None); }; }
                    into.Add(mi);
                }
            }
            Fill(menu.Items, items);
            menu.Closed += (_, _) => _tab.Owner.BeginInvoke(new Action(() => { if (!done) { done = true; callback.Cancel(); } menu.Dispose(); }));
            MenuFit.ShowAt(menu, _tab.Owner, Cursor.Position);
        });
        return true;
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

/// <summary>CefSharp response filter around HtmlInjector (streams the page, holding bytes only until the first script tag).</summary>
sealed class HtmlInjectFilter : IResponseFilter
{
    readonly HtmlInjector _inj;
    readonly Action<string> _done;
    bool _reported;
    byte[] _buf = new byte[64 * 1024];
    public HtmlInjectFilter(string htmlSafeJs, Action<string> done) { _inj = new HtmlInjector(htmlSafeJs); _done = done; }

    public bool InitFilter() => true;

    public FilterStatus Filter(Stream? dataIn, out long dataInRead, Stream dataOut, out long dataOutWritten)
    {
        dataInRead = 0; dataOutWritten = 0;
        try
        {
            if (dataIn != null && dataIn.Length > 0)
            {
                int len = (int)dataIn.Length;
                if (_buf.Length < len) _buf = new byte[len];
                int read = 0; while (read < len) { int n = dataIn.Read(_buf, read, len - read); if (n <= 0) break; read += n; }
                _inj.Push(_buf, read);
                dataInRead = read;
            }
            else _inj.End();
            if (!_reported && _inj.Outcome != "pending") { _reported = true; _done(_inj.Outcome); }
            int space = (int)dataOut.Length;
            if (space > 0 && _inj.HasOutput)
            {
                var tmp = new byte[space];
                int n = _inj.Pull(tmp, 0, space);
                dataOut.Write(tmp, 0, n);
                dataOutWritten = n;
            }
            if (_inj.HasOutput) return FilterStatus.NeedMoreData;
            return dataIn == null ? FilterStatus.Done : FilterStatus.NeedMoreData;
        }
        catch { return FilterStatus.Error; }
    }

    public void Dispose() { }
}

/// <summary>Browser shortcuts while a page has the keyboard focus (Ctrl+T/W/F/P/D/L, Ctrl+Shift+T, Ctrl +/-/0, F5, Esc...).
/// The key is claimed on this thread and the action runs on the UI thread.</summary>
sealed class TabKeyHandler : CefSharp.Handler.KeyboardHandler
{
    readonly CefTab _tab;
    public TabKeyHandler(CefTab tab) { _tab = tab; }
    protected override bool OnPreKeyEvent(IWebBrowser chromiumWebBrowser, IBrowser browser, KeyType type, int windowsKeyCode, int nativeKeyCode, CefEventFlags modifiers, bool isSystemKey, ref bool isKeyboardShortcut)
    {
        if (type != KeyType.RawKeyDown) return false;
        var k = (Keys)windowsKeyCode;
        if ((modifiers & CefEventFlags.ControlDown) != 0) k |= Keys.Control;
        if ((modifiers & CefEventFlags.ShiftDown) != 0) k |= Keys.Shift;
        if ((modifiers & CefEventFlags.AltDown) != 0) k |= Keys.Alt;
        if (!MainForm.IsShortcut(k)) return false;
        var owner = _tab.Owner;
        try { owner.BeginInvoke(new Action(() => owner.RunShortcut(k, _tab))); } catch { return false; }
        return true;
    }
}

sealed class TabFindHandler : CefSharp.Handler.FindHandler
{
    readonly CefTab _tab;
    public TabFindHandler(CefTab tab) { _tab = tab; }
    protected override void OnFindResult(IWebBrowser chromiumWebBrowser, IBrowser browser, int identifier, int count, CefSharp.Structs.Rect selectionRect, int activeMatchOrdinal, bool finalUpdate)
    {
        if (finalUpdate) _tab.OnFindResult(count, activeMatchOrdinal);
    }
}
