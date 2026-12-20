using LeanBrowser.App;
using LeanBrowser.Core;
if (args.Length == 2 && args[0] == "--dump-bundle")
{
    File.WriteAllText(args[1], LeanBrowser.App.Inject.PageBundle("{\"apptLinkNewWindow\":true}"));
    Console.WriteLine("bundle written: " + new FileInfo(args[1]).Length + " bytes");
    return 0;
}

if (args.Length == 3 && args[0] == "--inject-html")
{
    // runs the app's HtmlInjector over a saved page in 4 KB chunks (as CEF's response filter would) and reports where it went
    var inj = new LeanBrowser.App.HtmlInjector("window.__LB_MARK__=1;");
    var src = File.ReadAllBytes(args[1]); var outp = new MemoryStream(); var buf = new byte[4096];
    for (int i = 0; i < src.Length; i += 4096) { int n = Math.Min(4096, src.Length - i); inj.Push(src.Skip(i).Take(n).ToArray(), n); while (inj.HasOutput) { int k = inj.Pull(buf, 0, buf.Length); outp.Write(buf, 0, k); } }
    inj.End(); while (inj.HasOutput) { int k = inj.Pull(buf, 0, buf.Length); outp.Write(buf, 0, k); }
    File.WriteAllBytes(args[2], outp.ToArray());
    var html = System.Text.Encoding.UTF8.GetString(outp.ToArray());
    int mark = html.IndexOf("__LB_MARK__"), yt = html.IndexOf("ytInitialPlayerResponse");
    Console.WriteLine(inj.Outcome + "; marker at " + mark + ", first ytInitialPlayerResponse at " + yt + "; bytes in " + src.Length + " out " + outp.Length);
    return 0;
}
int pass = 0, fail = 0;
void Check(bool ok, string what) { if (ok) { pass++; Console.WriteLine("  ok   " + what); } else { fail++; Console.WriteLine("  FAIL " + what); } }

Console.WriteLine("Site rules (per-site shield + IE mode)");
{
    var s = new SiteRules();
    Check(s.IsBlockingEnabled("https://www.youtube.com/watch?v=1"), "blocking on by default");
    Check(!s.ToggleBlocking("https://www.bbc.co.uk/news") && !s.IsBlockingEnabled("http://bbc.co.uk/"), "toggle turns blocking off for the site, www ignored");
    Check(!s.IsBlockingEnabled("https://sport.bbc.co.uk/"), "subdomain inherits the parent site rule");
    Check(s.IsBlockingEnabled("https://example.com/"), "other sites unaffected");
    s.SetIeMode("http://192.168.1.50/viewer", true);
    Check(s.IsIeMode("http://192.168.1.50:80/login.asp"), "IE mode rule by host (CCTV on a LAN IP)");
    var round = SiteRules.Parse(s.Serialize());
    Check(!round.IsBlockingEnabled("bbc.co.uk") && round.IsIeMode("192.168.1.50"), "rules survive save/load");
    s.ToggleBlocking("bbc.co.uk");
    Check(!s.All.ContainsKey("bbc.co.uk"), "back to default removes the entry");
}

Console.WriteLine("Bookmarks");
{
    var b = new Bookmarks();
    Check(b.Add("BBC\tNews", "https://bbc.co.uk/") && !b.Add("dup", "https://BBC.co.uk/"), "add, duplicate rejected");
    var r = Bookmarks.Parse(b.Serialize());
    Check(r.Items.Count == 1 && r.Items[0].Title == "BBC News", "tabs in titles cleaned, round trip");
}

Console.WriteLine("Totalmobile safety (never Book / Allocate / Release)");
{
    foreach (var t in new[] { "Book Appt", "Book", "Book Appointment", "Allocate", "Manual Allocation", "Release", "Book and Release", "Save Order", "Assign", "Confirm booking" })
        Check(ClickSafety.IsForbidden(t), "forbidden: " + t);
    foreach (var t in new[] { "Search", "Refresh", "Filter", "OK", "Cancel", "Reset", "Search Address" })
        Check(!ClickSafety.IsForbidden(t), "allowed: " + t);
}

Console.WriteLine("Job Alert detection (port of detect.js)");
{
    Check(JobAlertDetect.ExtractTime("02/12/2026 10:21") == "10:21" && !JobAlertDetect.HasTime("11/09/2026"), "time vs date only");
    Check(JobAlertDetect.ExtractTime("2:00 PM") == "2:00 PM", "12-hour time");
    Check(JobAlertDetect.ExtractJobNumber("CPM1057331 (CPM Repairs LBS)") == "CPM1057331", "CPM job number");
    Check(JobAlertDetect.ExtractJobNumber("WO01435318 (Housing Repairs)") == "WO01435318", "WO job number");
    Check(JobAlertDetect.IsEmergency("02/12/2026 10:21", "new"), "time + New = emergency (case-insensitive)");
    Check(!JobAlertDetect.IsEmergency("02/12/2026 10:21", "Allocated"), "time + not New = no alert");
    Check(!JobAlertDetect.IsEmergency("02/12/2026", "New"), "no time = no alert");
    Check(JobAlertDetect.IsEmergency("14:00", null), "status column missing falls back to time-only");
}

Console.WriteLine("VPN handoff commands");
{
    var nord = new VpnProfile("Nord UK", VpnProvider.NordVPN, "United Kingdom");
    Check(nord.Connect()[0].Arguments == "-c -g \"United Kingdom\"" && nord.Disconnect()[0].Arguments == "-d", "NordVPN -c -g / -d");
    var mv = new VpnProfile("Mullvad SE", VpnProvider.Mullvad, "se got");
    Check(mv.Connect().Count == 2 && mv.Connect()[0].Arguments == "relay set location se got" && mv.Connect()[1].Arguments == "connect", "Mullvad relay set location + connect");
    var ss = new VpnProfile("Surfshark London", VpnProvider.Surfshark, ConfigPath: @"C:\VPN\uk-lon.prod.surfshark.com.conf");
    Check(ss.Connect()[0].Arguments.StartsWith("/installtunnelservice") && ss.Connect()[0].Elevate, "Surfshark WireGuard config -> installtunnelservice (admin)");
    Check(ss.Disconnect()[0].Arguments == "/uninstalltunnelservice \"uk-lon.prod.surfshark.com\"", "tunnel name from file name");
    var pv = new VpnProfile("Proton NL", VpnProvider.ProtonVPN, ConfigPath: @"C:\VPN\nl-free-1.ovpn");
    Check(pv.Connect()[0].Arguments == "--command connect \"nl-free-1\"", "Proton OpenVPN config -> openvpn-gui --command connect");
    Check(new VpnProfile("Proton app", VpnProvider.ProtonVPN).Connect()[0].Note != null, "Proton without config opens the app");
}

Console.WriteLine("Placeholder host filter");
{
    var h = new HostListFilter();
    int n = h.Load("! comment\n||doubleclick.net^\n||ads.example.com^$third-party\n0.0.0.0 tracker.test\nexample.org##.ad\n@@||good.com^\n");
    Check(n == 3, "loads 3 host rules, skips cosmetic/exception/comment lines");
    Check(h.ShouldBlock("https://securepubads.g.doubleclick.net/x.js", "https://news.com", RequestKind.Script), "subdomain of listed host blocked");
    Check(!h.ShouldBlock("https://doubleclick.net/", "", RequestKind.Document), "top-level document never blocked");
    Check(!h.ShouldBlock("https://example.com/ads.js", "", RequestKind.Script), "unlisted host allowed");
}


Console.WriteLine("Filter engine (uBO/ABP syntax)");
{
    var f = new FilterEngine();
    f.Load(string.Join("\n", new[] {
        "! comment", "||doubleclick.net^", "||ads.example.com^$third-party", "/banner/*/ad_", "||tracker.test^$script,domain=news.com|~safe.news.com",
        "@@||doubleclick.net/allowed/$script", "||evil.com^$important", "@@||evil.com^", "example.org##.ad-box", "##.generic-ad", "example.org#@#.generic-ad",
        "news.com##+js(set-constant, x, 1)", "@@||mybank.com^$document", "/^https?:\\/\\/[a-z]+\\.adnet\\.io\\//", "||cdn.site.com/ads/*.js|",
        "||noremove.com^$removeparam=utm", "0.0.0.0 hostsfile.test" }));
    Check(f.ShouldBlock("https://securepubads.g.doubleclick.net/tag.js", "https://news.com/", RequestKind.Script), "||host^ blocks subdomain");
    Check(!f.ShouldBlock("https://notdoubleclick.net/x", "https://news.com/", RequestKind.Script), "||host^ respects label boundary");
    Check(!f.ShouldBlock("https://doubleclick.net/allowed/x.js", "https://news.com/", RequestKind.Script), "@@ exception wins");
    Check(f.ShouldBlock("https://ads.example.com/a.gif", "https://other.com/", RequestKind.Image) && !f.ShouldBlock("https://ads.example.com/a.gif", "https://www.example.com/", RequestKind.Image), "$third-party");
    Check(f.ShouldBlock("https://site.com/banner/big/ad_1.png", "https://site.com/", RequestKind.Image), "wildcard path rule");
    Check(f.ShouldBlock("https://tracker.test/t.js", "https://www.news.com/", RequestKind.Script), "$domain= include");
    Check(!f.ShouldBlock("https://tracker.test/t.js", "https://safe.news.com/", RequestKind.Script), "$domain= ~exclude");
    Check(!f.ShouldBlock("https://tracker.test/t.png", "https://www.news.com/", RequestKind.Image), "type option limits rule");
    Check(f.ShouldBlock("https://evil.com/x", "https://a.com/", RequestKind.Script), "$important beats @@");
    Check(!f.ShouldBlock("https://doubleclick.net/x", "https://mybank.com/", RequestKind.Script), "@@$document allowlists a site");
    Check(f.ShouldBlock("https://abc.adnet.io/x", "https://a.com/", RequestKind.Xhr), "regex rule");
    Check(f.ShouldBlock("https://cdn.site.com/ads/one.js", "https://a.com/", RequestKind.Script) && !f.ShouldBlock("https://cdn.site.com/ads/one.js?x", "https://a.com/", RequestKind.Script), "end anchor |");
    Check(!f.ShouldBlock("https://noremove.com/x", "https://a.com/", RequestKind.Script), "unsupported $removeparam rule skipped (no false block)");
    Check(f.ShouldBlock("https://hostsfile.test/a", "https://a.com/", RequestKind.Image), "hosts-file line");
    Check(!f.ShouldBlock("https://doubleclick.net/", "", RequestKind.Document), "top-level document never blocked");
    var css = f.CosmeticCss("https://www.example.org/page", true);
    Check(css.Contains(".ad-box{display:none!important}") && !css.Contains(".generic-ad"), "specific cosmetic + #@# exception");
    Check(f.CosmeticCss("https://other.net/", true).Contains(".generic-ad"), "generic cosmetic elsewhere");
    Check(!f.CosmeticCss("https://news.com/", true).Contains("set-constant"), "scriptlets skipped");
    Check(FilterEngine.BaseDomain("a.b.bbc.co.uk") == "bbc.co.uk" && FilterEngine.BaseDomain("x.example.com") == "example.com", "base domain");
}

Console.WriteLine("Search engines + image search");
{
    Check(SearchEngines.ResolveInput("bbc.co.uk", "google", false) == "https://bbc.co.uk", "host-like text opens site");
    Check(SearchEngines.ResolveInput("192.168.1.64", "google", false) == "http://192.168.1.64", "LAN IP opens over http (CCTV)");
    Check(SearchEngines.ResolveInput("cheap flights", "brave", false) == "https://search.brave.com/search?q=cheap%20flights", "search with chosen engine");
    Check(SearchEngines.ResolveInput("red fox", "bing", true) == "https://www.bing.com/images/search?q=red%20fox", "Images mode");
    Check(SearchEngines.All.Length == 8 && SearchEngines.Get("nope").Id == "duckduckgo", "8 engines, unknown -> DuckDuckGo");
    Check(ReverseImageSearch.Build("tineye", "https://x.com/a.jpg") == "https://tineye.com/search?url=https%3A%2F%2Fx.com%2Fa.jpg", "TinEye by URL");
    Check(ReverseImageSearch.Build("lens", "data:image/png;base64,AAA") == null && ReverseImageSearch.Build("lens", "blob:https://x/1") == null, "data:/blob: need upload");
}

Console.WriteLine("Job Alert tracker (beep / ntfy schedule)");
{
    var tr = new JobAlertTracker { Settings = new JobAlertSettings { BeepIntervalSec = 60, NtfyEnabled = true, NtfyTopic = "jobalert-test1234", NtfyReminderMinutes = 3 } };
    var t0 = new DateTime(2026, 12, 15, 9, 0, 0);
    var e1 = new Emergency("CPM1057331", "15/12/2026 10:21", "1 High St", "New");
    var a = tr.OnScan("tab1", true, new[] { e1 }, t0);
    Check(a.Beep && a.NewEmergencies.Count == 1 && a.NtfySends.Count == 1 && a.NtfySends[0].Kind == "alert", "new emergency: beep + ntfy alert at once");
    a = tr.OnScan("tab1", true, new[] { e1 }, t0.AddSeconds(5));
    Check(!a.Beep && a.NtfySends.Count == 0, "same job again (page refresh): no duplicate");
    Check(!tr.Tick(t0.AddSeconds(59)).Beep && tr.Tick(t0.AddSeconds(60)).Beep, "beeps again every 60 s");
    var r = tr.Tick(t0.AddMinutes(3));
    Check(r.NtfySends.Count == 1 && r.NtfySends[0].Kind == "reminder", "ntfy reminder after 3 min");
    tr.OnScan("tab2", false, new Emergency[0], t0.AddMinutes(4));
    Check(tr.ActiveCount == 1, "page without a job table doesn't clear alerts");
    tr.OnScan("tab1", true, new Emergency[0], t0.AddMinutes(4));
    Check(tr.ActiveCount == 0 && !tr.Tick(t0.AddMinutes(6)).Beep, "job gone (time cleared / not New) stops alerts");
    tr.OnScan("tab1", true, new[] { e1 }, t0.AddMinutes(7));
    tr.MarkDone("cpm1057331");
    Check(tr.ActiveCount == 0 && tr.OnScan("tab1", true, new[] { e1 }, t0.AddMinutes(8)).NewEmergencies.Count == 0, "mark done silences it");
    tr.UndoDone("CPM1057331");
    tr.Settings.Muted = true;
    var m = tr.OnScan("tab1", true, new[] { e1 }, t0.AddMinutes(9));
    Check(m.NewEmergencies.Count == 1 && !m.Beep, "mute: tracked but silent");
    var b = new Ntfy.Budget();
    int ok = 0; for (int i = 0; i < 300; i++) if (b.TryUse(t0, reminder: true)) ok++;
    Check(ok == 240 && b.TryUse(t0, false) && b.Count == 241, "reminders stop at 240, first alerts can still go");
    Check(Ntfy.IsValidTopic(Ntfy.GenerateTopic()) && !Ntfy.IsValidTopic("bad topic"), "topic generation/validation");
}

Console.WriteLine("Auto Refresh options");
{
    var kv = new KeyValueStore();
    var o = new AutoRefreshOptions { IntervalSec = 60, Mode = RefreshMode.ClickRefresh, JitterPct = 10 };
    o.SaveFor(kv, "connect.totalmobile.co.uk");
    var back = AutoRefreshOptions.LoadFor(KeyValueStore.Parse(kv.Serialize()), "connect.totalmobile.co.uk", true);
    Check(back.IntervalSec == 60 && back.Mode == RefreshMode.ClickRefresh && back.JitterPct == 10 && !back.FallbackReload, "remembered per site, reload fallback off by default");
    Check(AutoRefreshOptions.LoadFor(kv, "new.site", true).Mode == RefreshMode.ClickSearch && AutoRefreshOptions.LoadFor(kv, "other.site", false).Mode == RefreshMode.Reload, "defaults: Search on Totalmobile, reload elsewhere");
    var rng = new Random(1); bool inRange = true;
    for (int i = 0; i < 200; i++) { var d = o.NextDelay(rng).TotalSeconds; if (d < 54 || d > 66) inRange = false; }
    Check(inRange, "jitter stays within +/-10%");
}

Console.WriteLine("VPN catalog (top 10 + configs)");
{
    Check(VpnCatalog.Providers.Length == 12, "10 providers + WireGuard + OpenVPN");
    var ex = new VpnProfile("Express NY", VpnProvider.ExpressVPN, "USA - New York");
    Check(ex.Connect()[0].Arguments == "connect \"USA - New York\"" && ex.Connect()[0].Elevate && ex.Disconnect()[0].Arguments == "disconnect", "ExpressVPN expressvpnctl");
    var pia = new VpnProfile("PIA UK", VpnProvider.PrivateInternetAccess, "uk-london");
    Check(string.Join("|", pia.Connect().Select(c => c.Arguments)) == "background enable|set region uk-london|connect", "PIA piactl");
    Check(new VpnProfile("WS", VpnProvider.Windscribe, "US Central").Connect()[0].Arguments == "connect \"US Central\"", "Windscribe CLI");
    Check(new VpnProfile("HS", VpnProvider.HotspotShield).Connect()[0].Note != null, "Hotspot Shield opens the app");
    var rt = VpnProfile.Parse(pia.Serialize());
    Check(rt == pia, "profile save/load");
}

Console.WriteLine("Brave adblock-rust engine through the P/Invoke layer (lbadblock)");
{
    // Runs where a native build of native/lbadblock sits next to the test exe as lbadblock.dll (Linux: liblbadblock.so copied by build.sh).
    string? ver = null;
    try { ver = LeanBrowser.App.RustEngine.Version(); } catch (Exception ex) { Console.WriteLine("  skip (" + ex.GetType().Name + ")"); }
    if (ver != null)
    {
        Check(ver.Contains("adblock-rust"), "version " + ver);
        var e = LeanBrowser.App.RustEngine.FromLists(string.Join("\n", new[] {
            "||ads.test^", "@@||ads.test/ok/*", "||tracker.test^$third-party", "example.com##.ad-box", "example.com##+js(set, window.lbProbe, 42)",
            "example.com##div:has-text(Sponsored)", "##.generic-ad", "||cdn.test/ima3.js$script,redirect=google-ima.js", "||strip.test^$removeparam=utm_source", "émoji.test##.ünïcode" }));
        var resJson = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../LeanBrowser.App/adblock/adblock-resources.json"));
        Check(e.UseResources(resJson) > 200, "uBO + Brave resources load");
        Check(e.ShouldBlock("https://ads.test/x.js", "https://example.com/", "script") == 1, "network block");
        Check(e.ShouldBlock("https://ads.test/ok/x.js", "https://example.com/", "script") == 0, "@@ exception");
        Check(e.ShouldBlock("https://tracker.test/p", "https://example.com/", "image") == 1 && e.ShouldBlock("https://tracker.test/p", "https://tracker.test/", "image") == 0, "$third-party");
        Check(e.ShouldBlock("https://cdn.test/ima3.js", "https://example.com/", "script") == 2 && e.CheckJson("https://cdn.test/ima3.js", "https://example.com/", "script").Contains("data:application/javascript;base64,"), "redirect=google-ima.js body");
        Check(e.ShouldBlock("https://strip.test/a?utm_source=x&id=1", "https://example.com/", "xmlhttprequest") == 3 && e.CheckJson("https://strip.test/a?utm_source=x&id=1", "https://example.com/", "xmlhttprequest").Contains("https://strip.test/a?id=1"), "$removeparam rewrite");
        var c = e.CosmeticJson("https://www.example.com/page");
        Check(c.Contains(".ad-box") && c.Contains("lbProbe") && c.Contains("has-text"), "cosmetic: hide selector + scriptlet + procedural filter");
        Check(e.HiddenJson("[\"generic-ad\",\"x\"]", "[]", "[]").Contains(".generic-ad"), "generic class lookup");
        Check(e.CosmeticJson("https://xn--moji-bpa.test/").Contains("ünïcode") || e.CosmeticJson("https://émoji.test/").Contains("ünïcode"), "UTF-8 round trip");
        var ser = e.Serialize();
        var e2 = LeanBrowser.App.RustEngine.FromSerialized(ser);
        Check(e2 != null && e2.ShouldBlock("https://ads.test/x.js", "https://example.com/", "script") == 1, $"serialize/deserialize ({ser.Length:N0} bytes)");
        Check(LeanBrowser.App.RustEngine.FromSerialized(new byte[] { 1, 2, 3 }) == null, "bad cache file rejected");
        e.Dispose(); e2?.Dispose();
        Check(e.ShouldBlock("https://ads.test/x.js", "https://example.com/", "script") == 0, "disposed engine is inert (no crash)");
    }
}

Console.WriteLine("Menus stay inside the window (MenuFitMath)");
{
    var win = new System.Drawing.Rectangle(100, 100, 1000, 700); // form client area on screen
    var menu = new System.Drawing.Size(300, 400);
    bool Inside(System.Drawing.Rectangle r) => win.Contains(r);
    // right-aligned "Menu" button at the window's right edge -> opens leftwards
    var rightBtn = new System.Drawing.Rectangle(1040, 110, 60, 24);
    var d = MenuFitMath.Choose(rightBtn, menu, win, false);
    Check(d == MenuFitMath.Dir.BelowLeft && Inside(MenuFitMath.Place(rightBtn, menu, d)), "right-edge toolbar button opens below-left, fully inside (" + d + ")");
    var leftBtn = new System.Drawing.Rectangle(110, 110, 80, 24);
    d = MenuFitMath.Choose(leftBtn, menu, win, false);
    Check(d == MenuFitMath.Dir.BelowRight && Inside(MenuFitMath.Place(leftBtn, menu, d)), "left toolbar button opens below-right");
    // submenu from an item near the right edge -> flips left
    var item = new System.Drawing.Rectangle(800, 300, 250, 22);
    d = MenuFitMath.Choose(item, new System.Drawing.Size(200, 150), win, true);
    Check(d == MenuFitMath.Dir.Left && Inside(MenuFitMath.Place(item, new System.Drawing.Size(200, 150), d)), "cascading submenu flips left at the right edge");
    d = MenuFitMath.Choose(new System.Drawing.Rectangle(200, 300, 250, 22), new System.Drawing.Size(200, 150), win, true);
    Check(d == MenuFitMath.Dir.Right, "submenu opens right when there is room");
    // button near the bottom -> opens upwards
    var lowBtn = new System.Drawing.Rectangle(500, 760, 80, 24);
    d = MenuFitMath.Choose(lowBtn, menu, win, false);
    Check((d == MenuFitMath.Dir.AboveRight || d == MenuFitMath.Dir.AboveLeft) && Inside(MenuFitMath.Place(lowBtn, menu, d)), "button near the bottom opens upwards");
    // context menus at every corner and the middle land inside
    bool all = true;
    foreach (var pt in new[] { new System.Drawing.Point(1099, 799), new System.Drawing.Point(100, 100), new System.Drawing.Point(1099, 100), new System.Drawing.Point(100, 799), new System.Drawing.Point(600, 450) })
        all &= Inside(new System.Drawing.Rectangle(MenuFitMath.AtPoint(pt, menu, win), menu));
    Check(all, "right-click menus at the corners/middle are clamped inside the window");
    Check(MenuFitMath.MaxHeight(leftBtn, win, MenuFitMath.Dir.BelowRight) == 800 - 134, "very long menus are capped to the space below the button");
}

Console.WriteLine("HTML document-start injection (HtmlInjector)");
{
    string Run(string html, int chunk, out string outcome)
    {
        var inj = new LeanBrowser.App.HtmlInjector("window.__lbTest=1;");
        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
        var outp = new MemoryStream(); var buf = new byte[7];
        for (int i = 0; i < bytes.Length; i += chunk)
        {
            inj.Push(bytes.Skip(i).Take(chunk).ToArray(), Math.Min(chunk, bytes.Length - i));
            while (inj.HasOutput) { int n = inj.Pull(buf, 0, buf.Length); outp.Write(buf, 0, n); }
        }
        inj.End();
        while (inj.HasOutput) { int n = inj.Pull(buf, 0, buf.Length); outp.Write(buf, 0, n); }
        outcome = inj.Outcome;
        return System.Text.Encoding.UTF8.GetString(outp.ToArray());
    }
    var yt = "<!doctype html><html><head><!-- <script>x</script> --><meta charset=utf-8><title>café ☃</title><script nonce=\"abc123\">var ytInitialPlayerResponse={};</script></head><body></body></html>";
    var o = Run(yt, 5, out var oc);
    Check(o.Contains("<script nonce=\"abc123\">window.__lbTest=1;</script><script nonce=\"abc123\">var ytInitialPlayerResponse"), "inserted before the first real script with its CSP nonce (" + oc + ")");
    Check(o.Replace("<script nonce=\"abc123\">window.__lbTest=1;</script>", "") == yt, "rest of the page byte-identical (UTF-8 intact, comment untouched)");
    o = Run("<html><head><title>x</title></head><body>hi</body></html>", 3, out oc);
    Check(o == "<html><head><title>x</title><script>window.__lbTest=1;</script></head><body>hi</body></html>", "no head script: inserted before </head>");
    o = Run("just text", 4, out oc);
    Check(o == "just text" && oc.StartsWith("no insertion"), "nothing to anchor on: passes through unchanged");
    Check(LeanBrowser.App.HtmlInjector.ForHtml("a='</script><!-- é'").IndexOf("</script", StringComparison.OrdinalIgnoreCase) < 0 && LeanBrowser.App.HtmlInjector.ForHtml("é") == "\\u00e9", "script made HTML-safe and ASCII");
}

Console.WriteLine("IE mode is never used for YouTube and other big sites");
{
    var s = new SiteRules();
    s.SetIeMode("https://www.youtube.com/watch?v=1", true);
    Check(!s.IsIeMode("https://www.youtube.com/watch?v=1") && !s.All.ContainsKey("youtube.com"), "SetIeMode refuses youtube.com");
    var parsed = SiteRules.Parse("youtube.com\tadblock=1\tie=1\n192.168.1.64\tadblock=1\tie=1");
    Check(!parsed.IsIeMode("https://m.youtube.com/") && parsed.IsIeMode("http://192.168.1.64/doc/page/preview.asp"), "an old saved youtube IE rule is ignored; the NVR rule still works");
}

Console.WriteLine("Diagnostics redaction (same rules as inject/ar/diagnostics.js)");
{
    Check(Redact.Text("job CPM123456 done") == "job [order] done", "order numbers (CPM123456)");
    Check(Redact.Text("ORD-98765 and WO 4455") == "[order] and [order]", "order numbers (ORD-, WO)");
    Check(Redact.Text("site at SW1A 1AA today") == "site at [postcode] today", "UK postcodes");
    Check(Redact.Text("mail neil.s@example.co.uk") == "mail [email]", "email addresses");
    Check(Redact.Text("call 07700 900123, now") == "call [phone], now" && Redact.Text("ring +447700900123.") == "ring [phone].", "phone numbers");
    Check(Redact.Text("ref 1234567") == "ref [number]", "long numbers (6+)");
    Check(Redact.Text("https://tm.example.com/orders?job=CPM12345&x=1#top") == "https://tm.example.com/orders?[query]#[hash]", "URL query and hash removed");
    Check(Redact.Text("https://admin:pw@192.168.1.64/doc") == "https://[credentials]@192.168.1.64/doc", "URL credentials removed");
    Check(Redact.Text("password=hunter2 token: abc") == "password=[secret] token=[secret]", "secret key=value pairs");
    Check(Redact.Text(@"C:\Users\Neil\AppData\Local\LeanBrowser") == @"C:\Users\[user]\AppData\Local\LeanBrowser", "Windows user name in paths");
    var st = Redact.Settings("ja.ntfyTopic=my-secret-topic\nsearch.engine=duckduckgo\nja.ntfyServer=https://ntfy.sh\n");
    Check(st.Contains("ja.ntfyTopic=[secret]") && st.Contains("search.engine=duckduckgo") && st.Contains("ja.ntfyServer=https://ntfy.sh"), "settings export removes the ntfy topic, keeps harmless values");
}

Console.WriteLine("Diagnostics log rotation (2 MB cap, one .old)");
{
    var dir = Path.Combine(Path.GetTempPath(), "lb-diag-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    var log = new RotatingLog(Path.Combine(dir, "diagnostics.log"), 4096);
    var line = new string('x', 100);
    for (int i = 0; i < 45; i++) log.Append(i + " " + line);
    Check(File.Exists(log.Path) && new FileInfo(log.Path).Length <= 4096 + 200, "log stays near the cap");
    Check(File.Exists(log.OldPath), "rotated to .old once past the cap");
    for (int i = 0; i < 60; i++) log.Append(i + " " + line);
    Check(Directory.GetFiles(dir).Length == 2, "only the log and one .old are kept (" + Directory.GetFiles(dir).Length + " files)");
    var ro = new RotatingLog(Path.Combine(dir, "no-such-dir", "x.log"), 100);
    ro.Append("a"); Check(true, "unwritable path never throws");
    Directory.Delete(dir, true);
}

Console.WriteLine("Diagnostics status aggregation");
{
    var st = new DiagStatus();
    var now = new DateTime(2026, 12, 16, 12, 0, 0);
    DiagEvent E(string area, DiagLevel l, string m, int minutesAgo) => new() { Time = now.AddMinutes(-minutesAgo), Area = area, Level = l, Message = m };
    Check(st.For("vpn", now).Level == DiagLevel.Info && st.For("vpn", now).Last == "no events yet", "area with no events: OK, 'no events yet'");
    st.Add(E("vpn", DiagLevel.Error, "command failed", 5));
    st.Add(E("vpn", DiagLevel.Info, "ran nordvpn", 1));
    Check(st.For("vpn", now).Level == DiagLevel.Error && st.For("vpn", now).Last.EndsWith("ran nordvpn"), "an error stays an error after later info lines; last event shown");
    st.Add(E("autorefresh", DiagLevel.Warn, "fell back to reload", 2));
    Check(st.For("autorefresh", now).Level == DiagLevel.Warn, "warning -> Warning");
    st.Add(E("dislikes", DiagLevel.Error, "old failure", 45));
    st.Add(E("dislikes", DiagLevel.Ok, "video x: dislikes 12", 1));
    Check(st.For("dislikes", now).Level == DiagLevel.Ok, "errors older than 30 minutes no longer count");
    st.Add(E("tabs", DiagLevel.Info, "opened tab", 0));
    Check(st.For("tabs", now).Level == DiagLevel.Ok, "info only -> OK");
    Check(st.Recent()[0].Message == "opened tab" && st.Recent().Count == 6, "recent events newest first");
    for (int i = 0; i < 1500; i++) st.Add(E("tabs", DiagLevel.Info, "e" + i, 0));
    Check(st.Recent(5000).Count == DiagStatus.RecentMax, "recent events capped at " + DiagStatus.RecentMax);
    Check(st.Summary(now).Split('\n').Count(l => l.Trim().Length > 0) == DiagStatus.Areas.Length, "summary lists every feature");
    Check(E("ie", DiagLevel.Error, "boom", 0).Line.Contains("[ie] ERROR boom"), "log line format: [area] LEVEL message");
}

Console.WriteLine("Password vault: host matching, save/update, JSON round-trip, lock state");
{
    Check(VaultCore.HostKey("https://WWW.Example.com:8443/login?x=1") == "example.com", "host key: www, port and path ignored, lower case");
    Check(VaultCore.HostKey("http://192.168.1.64/doc/page/login.asp") == "192.168.1.64", "host key for an IP (NVR)");
    var v = new List<VaultEntry>();
    Check(VaultCore.Upsert(v, "https://example.com/", "neil", "pw1") == "saved" && v.Count == 1, "first save adds an entry");
    Check(VaultCore.Upsert(v, "https://www.example.com/login", "neil", "pw2") == "updated" && v.Count == 1 && v[0].Password == "pw2", "same host+user updates the password");
    VaultCore.Upsert(v, "example.com", "other", "pw3");
    VaultCore.Upsert(v, "login.example.com", "neil", "pw4");
    Check(VaultCore.Matches(v, "https://example.com/signin").Count == 2, "matches only the same host (2 logins on example.com)");
    Check(VaultCore.Matches(v, "https://login.example.com/").Count == 1, "a subdomain is a different site");
    Check(VaultCore.Matches(v, "https://evil-example.com/").Count == 0 && VaultCore.Matches(v, "about:blank").Count == 0, "look-alike host and non-web pages get nothing");
    Check(VaultCore.Exists(v, "example.com", "neil", "pw2") && !VaultCore.Exists(v, "example.com", "neil", "pwX"), "unchanged login detected (no save offer)");
    var back = VaultCore.FromJson(VaultCore.ToJson(v));
    Check(back.Count == 3 && back[0].Username == "neil" && back[0].Password == "pw2" && back[0].Id == v[0].Id && back[2].Host == "login.example.com", "vault JSON round-trip keeps every field");
    Check(VaultCore.FromJson("").Count == 0, "empty vault file reads as no entries");

    var ses = new VaultSession();
    Check(!ses.Unlocked, "locked at start");
    bool threw = false; try { var _ = ses.Entries; } catch (InvalidOperationException) { threw = true; }
    Check(threw, "entries can't be read while locked");
    ses.Unlock(back);
    Check(ses.Unlocked && ses.Entries.Count == 3, "unlocked after sign-in");
    var t0 = DateTime.Now;
    Check(!ses.IdleExpired(t0.AddHours(5), 0), "auto-lock off (0 minutes) never locks");
    Check(!ses.IdleExpired(ses.LastActivity.AddMinutes(9), 10) && ses.IdleExpired(ses.LastActivity.AddMinutes(10), 10), "auto-lock after N idle minutes");
    ses.Lock();
    Check(!ses.Unlocked && back[0].Password == "", "sign-out locks and wipes passwords from memory");
}

Console.WriteLine("\nPage zoom maths (0.5.0: per tab, global default for new tabs)");
{
    Check(Scaling.Step(100, 1) == 110 && Scaling.Step(100, -1) == 90, "100% steps to 110% / 90%");
    Check(Scaling.Step(105, 1) == 110 && Scaling.Step(105, -1) == 100, "values between steps snap to the neighbouring step");
    Check(Scaling.Step(300, 1) == 300 && Scaling.Step(50, -1) == 50, "clamped at 50% and 300%");
    Check(Scaling.Step(20, 1) == 67 && Scaling.Clamp(999) == 300, "out-of-range values are clamped first");
    Check(Math.Abs(Scaling.PercentToLevel(100)) < 1e-9, "100% is Chromium zoom level 0");
    Check(Math.Abs(Scaling.PercentToLevel(120) - 1.0) < 1e-9 && Math.Abs(Scaling.PercentToLevel(144) - 2.0) < 1e-9, "each Chromium level is x1.2");
    bool round = true; foreach (var s in Scaling.Steps) round &= Scaling.LevelToPercent(Scaling.PercentToLevel(s)) == s;
    Check(round, "percent -> level -> percent round-trips for every step");
    Check(Scaling.PercentToLevel(90) < 0 && Scaling.PercentToLevel(110) > 0, "90% zooms out, 110% zooms in");
    Check(Scaling.ParsePercent(" 110 % ") == 110 && Scaling.ParsePercent("90") == 90 && Scaling.ParsePercent("abc") == null && Scaling.ParsePercent("1000") == 300, "typed default zoom parsed and clamped");
}

Console.WriteLine("\nTotalmobile site address (host patterns, host-only matching)");
{
    var neil = "https://connect-28b.clouddialogs.com/shmobile/leeds-repairs/CombinedDashboard.aspx#/orders";
    var def = HostPatterns.Parse(TmHosts.DefaultSites);
    var none = new string[0];
    Check(TmHosts.DefaultSites == "*.clouddialogs.com", "default site address is *.clouddialogs.com");
    Check(TmHosts.Allowed(neil, def, none), "Neil's connect-28b.clouddialogs.com is allowed by default");
    Check(TmHosts.Allowed("https://connect-28b.clouddialogs.com/somewhere/else.aspx?x=1#/y", def, none), "path, query and fragment changes don't matter");
    Check(TmHosts.Allowed("https://clouddialogs.com/", def, none), "*.clouddialogs.com covers clouddialogs.com itself");
    Check(!TmHosts.Allowed("https://clouddialogs.com.evil.example/", def, none), "look-alike host refused");
    Check(!TmHosts.Allowed("https://evil.example/connect-28b.clouddialogs.com/", def, none), "host only: the name in a path never counts");
    Check(TmHosts.Allowed("https://x.totalmobile-cloud.com/a", new List<HostPatterns.Pattern>(), none), "built-in Totalmobile domains always allowed");
    Check(!TmHosts.Allowed(neil, new List<HostPatterns.Pattern>(), none), "clearing the list removes clouddialogs.com");
    Check(TmHosts.Allowed("https://orders.example.org/", def, new[] { "example.org" }) && !TmHosts.Allowed("https://www.youtube.com/", def, none), "Also run on this site works; other sites refused");
    var p = HostPatterns.Parse("*.clouddialogs.com, https://connect-29x.newhost.example/shmobile/x.aspx#/orders ; bad, *, a*.b.com");
    Check(p.Count == 2 && p[0].ToString() == "*.clouddialogs.com" && p[1].ToString() == "connect-29x.newhost.example", "full URLs reduced to hosts; junk dropped");
    Check(!p[1].Matches("other.newhost.example") && p[1].Matches("connect-29x.newhost.example"), "an exact host doesn't cover siblings");
    Check(HostPatterns.HostOf("HTTPS://user:pw@Connect-28b.CloudDialogs.com:443/shmobile") == "connect-28b.clouddialogs.com", "host: lower case, no credentials, port or path");
    Check(HostPatterns.Format(HostPatterns.Parse(" *.A.com\nb.com ")) == "*.a.com, b.com", "patterns formatted back for the setting box");
}

Console.WriteLine("\nBookmarks with folders, most-used tiles, recently closed tabs");
{
    var b = Bookmarks.Parse("Old\thttps://old.example/\n#folder\tWork\nTM\thttps://connect-28b.clouddialogs.com/\tWork");
    Check(b.Items.Count == 2 && b.Folders.Count == 1 && b.InFolder("Work").Single().Title == "TM" && b.InFolder("").Single().Title == "Old", "old title/url lines and folders both read");
    Check(b.AddFolder("Empty") && !b.AddFolder("Empty") && !b.AddFolder("  "), "new folder; duplicate or empty names refused");
    Check(Bookmarks.Parse(b.Serialize()).Folders.Contains("Empty"), "empty folders survive save/load");
    Check(b.Update("https://old.example/", "Renamed", "https://new.example/", "Work") && b.Contains("https://new.example/") && !b.Contains("https://old.example/") && b.InFolder("Work").Count() == 2, "edit name, URL and folder");
    Check(!b.Update("https://new.example/", "x", "https://connect-28b.clouddialogs.com/", ""), "edit can't create a duplicate URL");
    Check(b.RenameFolder("Work", "Jobs") && b.InFolder("Jobs").Count() == 2, "rename folder moves its bookmarks");
    b.DeleteFolder("Jobs");
    Check(!b.Folders.Contains("Jobs") && b.InFolder("").Count() == 2, "deleting a folder keeps its bookmarks at the top level");

    var v = new Visits();
    var t0 = new DateTime(2026, 12, 16, 12, 0, 0);
    for (int i = 0; i < 5; i++) v.Visit("https://www.bbc.co.uk/news/" + i, "BBC", t0.AddMinutes(i));
    v.Visit("https://example.com/", "Example", t0); v.Visit("lean://newtab/", "New tab", t0); v.Visit("about:blank", "", t0);
    Check(v.Count == 2 && v.Top(1)[0].Site == "bbc.co.uk" && v.Top(1)[0].Count == 5, "most used counted per site (www ignored); non-web pages skipped");
    Check(Visits.Parse(v.Serialize()).Top(2).Select(e => e.Site).SequenceEqual(new[] { "bbc.co.uk", "example.com" }), "visits round-trip");

    var c = new ClosedTabs();
    c.Push("https://a.example/", "A", false, false); c.Push("https://secret.example/", "S", false, isPrivate: true); c.Push("http://192.168.1.64/", "CCTV", true, false);
    Check(c.Items.Count == 2 && c.Items[0].Ie && c.Items[1].Url == "https://a.example/", "closed tabs newest first; private tabs never recorded");
    var popped = c.Pop();
    Check(popped != null && popped.Url == "http://192.168.1.64/" && c.Items.Count == 1, "Ctrl+Shift+T reopens the newest");
    Check(ClosedTabs.Parse(c.Serialize()).Items.Single().Url == "https://a.example/", "recently closed list round-trips");
}

Console.WriteLine("\nBot-protection sites and challenge requests (Kick)");
{
    Check(BotProtection.IsStrictSite("https://kick.com/") && BotProtection.IsStrictSite("https://www.kick.com/xqc") && BotProtection.IsStrictSite("https://web.kick.com/api/v1/x"), "kick.com and its subdomains are strict sites");
    Check(!BotProtection.IsStrictSite("https://kick.com.evil.test/") && !BotProtection.IsStrictSite("https://notkick.com/") && !BotProtection.IsStrictSite("https://songkick.com/") && !BotProtection.IsStrictSite("https://outkick.com/") && !BotProtection.IsStrictSite(""), "look-alikes (songkick, outkick, kick.com.evil.test) are not");
    Check(BotProtection.StrictSiteOf("https://www.kick.com/a") == "kick.com", "strict site name for diagnostics");
    var k = "https://kick.com/149e9513-01fa-4fb0-aad4-566afd725d1b/2d206a39-8ed7-437e-a3be-862e0f06eea3/";
    Check(BotProtection.IsChallengeUrl(k + "ips.js") && BotProtection.IsChallengeUrl(k + "tl") && BotProtection.IsChallengeUrl(k + "fp?x-kpsdk-v=j-1"), "Kasada endpoints on kick.com are challenge requests");
    Check(BotProtection.IsChallengeUrl("https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit") && BotProtection.IsChallengeUrl("https://kick.com/cdn-cgi/challenge-platform/h/b/orchestrate/chl_page/v1?ray=1"), "Cloudflare Turnstile and challenge-platform are challenge requests");
    Check(BotProtection.IsChallengeUrl("https://js.hcaptcha.com/1/api.js") && BotProtection.IsChallengeUrl("https://www.google.com/recaptcha/api.js") && BotProtection.IsChallengeUrl("https://www.gstatic.com/recaptcha/releases/x/recaptcha__en.js") && BotProtection.IsChallengeUrl("https://client-api.arkoselabs.com/v2/api.js"), "hCaptcha, reCAPTCHA and Arkose are challenge requests");
    Check(!BotProtection.IsChallengeUrl("https://www.google.com/search?q=/recaptcha/") && !BotProtection.IsChallengeUrl("https://example.com/recaptcha/x") && !BotProtection.IsChallengeUrl("https://doubleclick.net/x.js") && !BotProtection.IsChallengeUrl("https://kick.com/api/v2/channels/x") && !BotProtection.IsChallengeUrl("lean://newtab/"), "ordinary requests are not");
    var sample = "[{\"name\":\"a.js\",\"content\":\"e30=\"},{\"name\":\"brave-fix.js\",\"aliases\":[\"x]{\"],\"content\":\"AA==\"},{\"name\":\"b.js\",\"content\":\"\\\"}\"}]";
    var kept = BotProtection.DropResources(sample, out int dropped);
    Check(dropped == 1 && kept.Contains("a.js") && kept.Contains("b.js") && !kept.Contains("brave-fix") && kept.StartsWith("[{") && kept.EndsWith("}]"), "Brave-only brave-fix.js is dropped from the resources JSON, others kept");
    string? res = null;
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && res == null; d = d.Parent)
    { var p = Path.Combine(d.FullName, "src", "LeanBrowser.App", "adblock", "adblock-resources.json"); if (File.Exists(p)) res = p; var p2 = Path.Combine(d.FullName, "LeanBrowser.App", "adblock", "adblock-resources.json"); if (res == null && File.Exists(p2)) res = p2; }
    if (res == null) Console.WriteLine("  skip shipped resources check (adblock-resources.json not found)");
    else
    {
        var full = File.ReadAllText(res);
        int before = System.Text.RegularExpressions.Regex.Matches(full, "\"name\":").Count;
        var outJson = BotProtection.DropResources(full, out int n2);
        int after = System.Text.RegularExpressions.Regex.Matches(outJson, "\"name\":").Count;
        Check(n2 == 1 && after == before - 1 && !outJson.Contains("\"brave-fix.js\""), $"shipped resources: brave-fix.js dropped ({before} -> {after} entries)");
    }
}

Console.WriteLine("\nPer-tab volume and mute (0.5.1)");
{
    var a = new TabAudio();
    Check(a.Volume == 100 && !a.Muted && a.IsDefault && a.Effective == 1.0 && a.Icon(false) == 0 && a.Icon(true) == 1, "new tab: 100%, not muted, speaker only while playing");
    a.Volume = 40;
    Check(a.Volume == 40 && Math.Abs(a.Effective - 0.4) < 1e-9 && a.Icon(true) == 2 && a.Icon(false) == 0 && !a.IsDefault, "40%: gain 0.4, low-volume speaker while playing");
    a.Volume = 150; Check(a.Volume == 100, "volume above 100 is clamped to 100");
    a.Volume = -20; Check(a.Volume == 0 && a.Effective == 0 && a.Icon(false) == 3, "volume below 0 is clamped to 0, shown as muted");
    a.Volume = 70; a.Muted = true;
    Check(a.Effective == 0 && a.Volume == 70 && a.Icon(true) == 3 && a.Icon(false) == 3, "mute: gain 0, volume kept, muted icon even when silent");
    a.Muted = false; Check(a.Volume == 70 && Math.Abs(a.Effective - 0.7) < 1e-9, "unmute restores the tab volume");
    a.Volume = 98; Check(a.Nudge(1) == 100 && a.Nudge(-1) == 93, "nudge moves in steps of 5 and stops at the ends");
    Check(TabAudio.ParsePercent(" 40 % ") == 40 && TabAudio.ParsePercent("0") == 0 && TabAudio.ParsePercent("250") == 100 && TabAudio.ParsePercent("-3") == 0 && TabAudio.ParsePercent("abc") == null && TabAudio.ParsePercent("") == null, "typed percentage parsed and clamped");
    a.Volume = 35; a.Muted = true;
    Check(a.ToJson() == "{\"v\":0.35,\"m\":true}", "state JSON for the page script: " + a.ToJson());
    Check(TabAudio.Script("x=__LB_AUDIO__;", a) == "x={\"v\":0.35,\"m\":true};", "page script gets the tab state");
    Check(a.ApplyScript().Contains("{\"v\":0.35,\"m\":true}") && a.ApplyScript().Contains("__lbAudio"), "update script carries the state");
    var cp = a.Copy(); cp.Volume = 10;
    Check(a.Volume == 35 && cp.Volume == 10 && cp.Muted, "copy is independent (duplicate / engine switch)");
    Check(a.Describe() == "muted (volume 35%)", "description for diagnostics");
    Check(TabAudioReport.Line(2, "web", "youtube.com", a, true, false, true) == "tab 2: web youtube.com, pinned, muted (volume 35%), playing sound", "diagnostics line per tab");
    Check(TabAudioReport.Line(3, "IE mode", "nvr", null, false, true, false) == "tab 3: IE mode nvr, hidden, volume control not available", "diagnostics line for an IE tab");
    string? js = null;
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && js == null; d = d.Parent)
    { foreach (var p in new[] { Path.Combine(d.FullName, "src", "LeanBrowser.App", "inject", "tab-audio.js"), Path.Combine(d.FullName, "LeanBrowser.App", "inject", "tab-audio.js") }) if (js == null && File.Exists(p)) js = p; }
    if (js == null) Console.WriteLine("  skip page script check (tab-audio.js not found)");
    else
    {
        var t = File.ReadAllText(js);
        Check(t.Contains("__LB_AUDIO__") && t.Contains("HTMLMediaElement.prototype") && t.Contains("AudioNode.prototype") && t.Contains("createGain") && t.Contains("'play'") && !TabAudio.Script(t, a).Contains("__LB_AUDIO__"), "page script hooks media elements and Web Audio, and its placeholder is filled");
    }
}

Console.WriteLine("\n0.6.0: IE helper protocol");
{
    var line = IeProtocol.Encode("state", "Cam\tview\\1", "http://192.0.2.1/doc/page/preview.asp\nx", "1", "0");
    Check(!line.Contains("\n") && line.StartsWith("state "), "encoded message is one line");
    var (cmd, a) = IeProtocol.Decode(line);
    Check(cmd == "state" && a.Length == 4 && a[0] == "Cam\tview\\1" && a[1].EndsWith("\nx") && a[2] == "1", "tabs, backslashes and newlines survive the round trip");
    var (c2, a2) = IeProtocol.Decode("quit");
    Check(c2 == "quit" && a2.Length == 0, "command with no arguments");
    Check(IeProtocol.Decode("").Cmd == "" && IeProtocol.Decode(null).Args.Length == 0, "empty line is ignored");
    Check(IeProtocol.Decode("nav http://x/a b\r").Args[0] == "http://x/a b", "trailing CR is dropped, spaces kept");
    const int Ctrl = 0x20000, Shift = 0x10000, Alt = 0x40000;
    Check(IeProtocol.ForwardKey(0x1B) && IeProtocol.ForwardKey(Ctrl | 0x54) && IeProtocol.ForwardKey(Ctrl | 0x57) && IeProtocol.ForwardKey(Ctrl | Shift | 0x54) && IeProtocol.ForwardKey(Ctrl | 0x09), "Esc, Ctrl+T, Ctrl+W, Ctrl+Shift+T, Ctrl+Tab go back to the browser");
    Check(!IeProtocol.ForwardKey(0x41) && !IeProtocol.ForwardKey(Ctrl | 0x43) && !IeProtocol.ForwardKey(Ctrl | 0x56) && !IeProtocol.ForwardKey(Alt | 0x25), "typing, Ctrl+C, Ctrl+V and Alt+Left stay in the IE page");
}

Console.WriteLine("\n0.6.0: crashed tab");
{
    var t0 = new DateTime(2026, 12, 17, 16, 0, 0);
    var p = new TabCrashPolicy();
    Check(p.OnCrash(t0), "first crash reloads by itself");
    Check(!p.OnCrash(t0.AddSeconds(40)), "second crash within 2 minutes shows the crashed page instead (no loop)");
    Check(!p.OnCrash(t0.AddSeconds(90)), "still no auto reload inside the window");
    Check(p.OnCrash(t0.AddMinutes(5)), "after the page ran a while, the next crash auto-reloads again");
    p.OnManualReload();
    Check(p.OnCrash(t0.AddMinutes(5).AddSeconds(10)), "after Reload is pressed, the next crash may auto-reload");
    Check(p.Crashes == 5 && p.AutoReloads == 3, "crash and auto-reload counts for diagnostics");
    Check(TabCrashPolicy.Describe("ProcessCrashed", -536870904) == "the page ran out of memory" && TabCrashPolicy.Describe("OutOfMemory", 0) == "the page ran out of memory", "YouTube's -536870904 is reported as out of memory");
    Check(TabCrashPolicy.Describe("ProcessWasKilled", 1).Contains("ended") && TabCrashPolicy.Describe("Weird", 7).Contains("code 7"), "other reasons are readable");
}

Console.WriteLine("\n0.6.0: link clicks");
{
    Check(LinkOpenRules.For("NewBackgroundTab", true, "https://a.example/") == LinkOpen.BackgroundTab, "middle-click / Ctrl+click: background tab");
    Check(LinkOpenRules.For("NewForegroundTab", true, "https://a.example/") == LinkOpen.ForegroundTab, "Ctrl+Shift+click / target=_blank: foreground tab");
    Check(LinkOpenRules.For("NewPopup", true, "https://login.example/") == LinkOpen.Popup, "window.open popup keeps its opener");
    Check(LinkOpenRules.For("NewBackgroundTab", false, "https://ads.example/") == LinkOpen.Cancel && LinkOpenRules.For("NewForegroundTab", true, "") == LinkOpen.Cancel, "no click, no new tab (popup blocking kept)");
    Check(LinkOpenRules.InsertIndex(2, 0, 0, 6) == 3 && LinkOpenRules.InsertIndex(2, 2, 0, 6) == 5, "new tabs go right after their tab, in order");
    Check(LinkOpenRules.InsertIndex(0, 0, 2, 3) == 2 && LinkOpenRules.InsertIndex(4, 3, 0, 5) == 5, "never in front of pinned tabs, never past the end");
}

Console.WriteLine("\n0.6.0: Play in player on streaming sites");
{
    Check(StreamSites.StreamSiteOf("https://kick.com/xqc") == "Kick" && StreamSites.StreamSiteOf("https://www.kick.com/somechannel") == "Kick", "Kick channel pages");
    Check(StreamSites.StreamSiteOf("https://kick.com/") == "" && StreamSites.StreamSiteOf("https://kick.com/categories") == "" && StreamSites.StreamSiteOf("https://kick.com/browse") == "", "Kick home and directory pages don't offer it");
    Check(StreamSites.StreamSiteOf("https://kick.com/xqc/videos/0b1c2d") == "Kick" && StreamSites.StreamSiteOf("https://kick.com/xqc/clips/clip_01") == "Kick", "Kick VODs and clips");
    Check(StreamSites.StreamSiteOf("https://www.twitch.tv/shroud") == "Twitch" && StreamSites.StreamSiteOf("https://www.twitch.tv/videos/123456") == "Twitch" && StreamSites.StreamSiteOf("https://www.twitch.tv/directory") == "", "Twitch");
    Check(StreamSites.StreamSiteOf("https://rumble.com/v4abcd-some-title.html") == "Rumble" && StreamSites.StreamSiteOf("https://rumble.com/") == "", "Rumble");
    Check(StreamSites.StreamSiteOf("https://x.com/user/status/123") == "X" && StreamSites.StreamSiteOf("https://twitter.com/i/broadcasts/1abc") == "X" && StreamSites.StreamSiteOf("https://x.com/home") == "", "X / Twitter");
    Check(StreamSites.StreamSiteOf("https://www.tiktok.com/@name/live") == "TikTok" && StreamSites.StreamSiteOf("https://www.tiktok.com/@name/video/72") == "TikTok", "TikTok live and videos");
    Check(StreamSites.StreamSiteOf("https://vimeo.com/76979871") == "Vimeo" && StreamSites.StreamSiteOf("https://www.dailymotion.com/video/x8abc") == "Dailymotion", "Vimeo and Dailymotion");
    Check(StreamSites.StreamSiteOf("https://www.facebook.com/page/videos/123/") == "Facebook" && StreamSites.StreamSiteOf("https://www.facebook.com/") == "" && StreamSites.StreamSiteOf("https://www.facebook.com/marketplace") == "", "Facebook videos only");
    Check(StreamSites.StreamSiteOf("https://www.instagram.com/name/live/") == "Instagram" && StreamSites.StreamSiteOf("https://www.instagram.com/reel/abc/") == "Instagram", "Instagram live and reels");
    Check(StreamSites.StreamSiteOf("https://dlive.tv/someone") == "DLive" && StreamSites.StreamSiteOf("https://trovo.live/s/someone") == "Trovo", "DLive and Trovo");
    Check(StreamSites.StreamSiteOf("https://notkick.com/xqc") == "" && StreamSites.StreamSiteOf("https://kick.com.evil.example/xqc") == "" && StreamSites.StreamSiteOf("file:///C:/kick.com/x") == "", "look-alike hosts don't match");
    Check(!StreamSites.Offer("https://www.youtube.com/watch?v=abc", false, false) && StreamSites.Offer("https://www.youtube.com/watch?v=abc", true, false), "YouTube keeps its own rule (live / premiere / can't play)");
    Check(StreamSites.Offer("https://kick.com/xqc", false, false), "Kick channel offers it straight away (no page script runs on Kick)");
    Check(StreamSites.Offer("https://news.example/article", false, true) && !StreamSites.Offer("https://news.example/article", false, false), "any site offers it when a video fails to decode");
    Check(!StreamSites.Offer("lean://newtab/", false, true), "never on internal pages");
    Check(StreamSites.IsDecodeFailure(3) && StreamSites.IsDecodeFailure(4) && !StreamSites.IsDecodeFailure(2) && !StreamSites.IsDecodeFailure(1), "decode / not-supported errors count, network and abort don't");
    Check(StreamSites.Sites.Length >= 25, "at least 25 streaming sites known (" + StreamSites.Sites.Length + ")");
}

Console.WriteLine("\n0.6.0: Job Alert counts test sends");
{
    var now = new DateTime(2026, 12, 17, 9, 0, 0);
    var b = new Ntfy.Budget();
    b.TryUse(now, false); b.TryUse(now, false);
    Check(Ntfy.BudgetLabel(b, now, "Lean") == "2/250 sent from Lean today (tests included).", "label says sent from Lean today");
    Check(Ntfy.BudgetLabel(b, now.AddDays(1), "Lean").StartsWith("0/250"), "label shows 0 on a new day");
    Check(Ntfy.PhoneSetupHelp.Contains("Instant delivery") && Ntfy.PhoneSetupHelp.Contains("Unrestricted") && Ntfy.PhoneSetupHelp.Contains("Do Not Disturb"), "phone help covers Instant delivery, battery Unrestricted and Do Not Disturb");
}

Console.WriteLine("\n0.6.1: OnOpenUrlFromTab dispositions");
{
    Check(LinkOpenRules.For("CurrentTab", true, "https://a.example/") == LinkOpen.CurrentTab, "CurrentTab lets normal navigation proceed");
    Check(LinkOpenRules.For("NewWindow", true, "https://a.example/") == LinkOpen.NewWindow, "NewWindow opens a new window");
    Check(LinkOpenRules.For("NewBackgroundTab", true, "https://a.example/") == LinkOpen.BackgroundTab, "NewBackgroundTab opens background tab");
    Check(LinkOpenRules.For("NewForegroundTab", true, "https://a.example/") == LinkOpen.ForegroundTab, "NewForegroundTab opens foreground tab");
}

Console.WriteLine("\n0.6.1: idle tab sleeping safety");
{
    var now = new DateTime(2026, 12, 17, 22, 45, 0);
    TabSleepInfo Idle(Action<TabSleepInfo>? tweak = null)
    {
        var t = new TabSleepInfo { Url = "https://www.youtube.com/watch?v=abc", LastActive = now.AddMinutes(-45) };
        tweak?.Invoke(t);
        return t;
    }
    Check(TabSleepPolicy.ShouldAutoSleep(Idle(), now, 30, out var why) && why.Contains("45 min"), "long-idle normal background web tab sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.LastActive = now.AddMinutes(-10)), now, 30, out _), "recently used background tab stays awake");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(), now, 0, out _), "sleeping disabled when threshold is 0");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.IsSelected = true), now, 30, out _), "active tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.IsPinned = true), now, 30, out _), "pinned tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.IsHidden = true), now, 30, out _), "hidden tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.IsProtectedSite = true), now, 30, out _), "Totalmobile tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.AutoRefreshRunning = true), now, 30, out _), "Auto Refresh tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.AudioPlaying = true), now, 30, out _), "audio-playing tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.IsIeMode = true), now, 30, out _), "IE mode tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.IsPrivate = true), now, 30, out _), "private tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.IsLoading = true), now, 30, out _), "loading tab NEVER sleeps");
    Check(!TabSleepPolicy.ShouldAutoSleep(Idle(t => t.Url = "lean://newtab/"), now, 30, out _), "internal page NEVER sleeps");
    Check(TabSleepPolicy.CanSleepManually(Idle()) && !TabSleepPolicy.CanSleepManually(Idle(t => t.IsProtectedSite = true)), "manual sleep obeys the same safety guards");
    Check(TabSleepPolicy.ClampMinutes(-5) == 0 && TabSleepPolicy.ClampMinutes(2) == 5 && TabSleepPolicy.ClampMinutes(999) == 240, "idle minutes clamped safely");
}

Console.WriteLine("\n0.6.1: adblock hot-path zero-allocation check");
{
    var so = Path.Combine(AppContext.BaseDirectory, "lbadblock.dll");
    if (!File.Exists(so)) Console.WriteLine("  skip (no lbadblock.dll/so in test output)");
    else
    {
        using var eng = LeanBrowser.App.RustEngine.FromLists("||ads.example.com^\n||tracker.example.net^\n");
        // warm up buffers once
        _ = eng.ShouldBlock("https://ads.example.com/banner.js", "https://news.example.com/", "script");
        _ = eng.ShouldBlock("https://cdn.example.com/app.js", "https://news.example.com/", "script");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        int blocked = 0;
        for (int i = 0; i < 10000; i++)
        {
            if (eng.ShouldBlock("https://ads.example.com/banner.js", "https://news.example.com/", "script") == 1) blocked++;
            if (eng.ShouldBlock("https://cdn.example.com/app.js", "https://news.example.com/", "script") == 1) blocked++;
        }
        sw.Stop();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long delta = allocAfter - allocBefore;
        Console.WriteLine($"  20,000 ShouldBlock calls: {sw.ElapsedMilliseconds} ms, allocated {delta} bytes");
        Check(blocked == 10000 && delta == 0, "20,000 adblock ShouldBlock checks allocate 0 managed bytes (was ~120,000 byte[] allocs)");
    }
}

Console.WriteLine("\nStandard edition contains no Totalmobile code");
{
    var dir = Environment.GetEnvironmentVariable("LB_STANDARD_DIR") ?? "";
    if (dir.Length == 0)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "release", "editions", "Standard"))) d = d.Parent;
        if (d != null) dir = Path.Combine(d.FullName, "release", "editions", "Standard");
    }
    if (dir.Length == 0 || !Directory.Exists(dir)) Console.WriteLine("  skip (no Standard build found; set LB_STANDARD_DIR)");
    else
    {
        var bad = new[] { "totalmobile", "clouddialogs", "job alert", "jobalert", "total filters", "book appt" };
        var found = new List<string>();
        foreach (var f in new[] { "LeanBrowser.exe", "LeanBrowser.Core.dll", "LeanBrowser.IeHost.exe" }.Where(x => File.Exists(Path.Combine(dir, x))))
        {
            var bytes = File.ReadAllBytes(Path.Combine(dir, f));
            var ascii = System.Text.Encoding.ASCII.GetString(bytes).ToLowerInvariant();
            var utf16 = System.Text.Encoding.Unicode.GetString(bytes).ToLowerInvariant();
            var utf16b = System.Text.Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1).ToLowerInvariant();
            foreach (var s in bad) if (ascii.Contains(s) || utf16.Contains(s) || utf16b.Contains(s)) found.Add(f + ": " + s);
        }
        Check(found.Count == 0, "no Totalmobile/clouddialogs/Job Alert/Total Filters/Book Appt strings in the Standard exe and Core dll" + (found.Count > 0 ? " (found " + string.Join(", ", found) + ")" : ""));
    }
}


Console.WriteLine("\n0.6.2: playback speed (0.25x-5x) and A-B video loop");
{
    var a = new TabAudio();
    Check(a.Rate == 1.0 && a.IsDefault && !a.HasValidLoop, "defaults to 1x speed and no loop");
    a.Rate = 5.0;
    Check(a.Rate == 5.0 && !a.IsDefault && a.ToJson().Contains("\"r\":5") && a.Describe().Contains("speed 5x"), "5x speed sets rate, JSON and Describe");
    a.Rate = 99.0; Check(a.Rate == 5.0, "speed clamped at 5x max");
    a.Rate = 0.05; Check(a.Rate == 0.25, "speed clamped at 0.25x min");
    Check(TabAudio.ParseRate("2.5x") == 2.5 && TabAudio.ParseRate(" 5 ") == 5.0 && TabAudio.ParseRate("bad") == null, "ParseRate handles x suffix and invalid");
    Check(TabAudio.ParseTimestamp("0:05") == 5.0 && TabAudio.ParseTimestamp("1:23.5") == 83.5 && TabAudio.ParseTimestamp("1:01:01") == 3661.0 && TabAudio.ParseTimestamp("9") == 9.0 && TabAudio.ParseTimestamp("bad") == null, "ParseTimestamp parses s, m:ss, m:ss.s, h:mm:ss");
    Check(TabAudio.FormatTimestamp(5) == "0:05" && TabAudio.FormatTimestamp(83.5) == "1:23.5" && TabAudio.FormatTimestamp(3661) == "1:01:01", "FormatTimestamp formats cleanly");
    a.SetLoop(9, 5, true);
    Check(a.LoopA == 5 && a.LoopB == 9 && a.HasValidLoop, "SetLoop auto-swaps reversed A/B and enables");
    var json = a.ToJson();
    Check(json.Contains("\"la\":5") && json.Contains("\"lb\":9") && json.Contains("\"le\":true"), "ToJson carries A-B loop state");
    Check(a.Describe().Contains("loop 0:05-0:09"), "Describe includes A-B loop");
    var copy = a.Copy();
    Check(copy.Rate == a.Rate && copy.LoopA == 5 && copy.LoopB == 9 && copy.HasValidLoop, "Copy preserves speed and A-B loop");
    a.ClearLoop(); a.Rate = 1.0;
    Check(!a.HasValidLoop && a.IsDefault && !a.ToJson().Contains("\"r\":") && !a.ToJson().Contains("\"le\":"), "clearing loop and resetting speed restores default state");
    string? js = null;
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && js == null; d = d.Parent)
    { foreach (var p in new[] { Path.Combine(d.FullName, "src", "LeanBrowser.App", "inject", "tab-audio.js") }) if (js == null && File.Exists(p)) js = p; }
    if (js != null)
    {
        var t = File.ReadAllText(js);
        Check(t.Contains("playbackRate") && t.Contains("ratechange") && t.Contains("timeupdate") && t.Contains("currentTime"), "tab-audio.js hooks playbackRate, ratechange, timeupdate, and currentTime");
    }
}

Console.WriteLine("\n0.6.2: tab drag reorder & tear-off rules");
{
    // 2 pinned (0, 1), 3 normal (2, 3, 4) -> total 5
    Check(TabDragRules.ClampDropIndex(0, 4, true, 2, 5) == 1, "pinned tab cannot drag past pinned group");
    Check(TabDragRules.ClampDropIndex(1, 0, true, 2, 5) == 0, "pinned tab reorders within pinned group");
    Check(TabDragRules.ClampDropIndex(3, 0, false, 2, 5) == 2, "normal tab cannot drag into pinned group");
    Check(TabDragRules.ClampDropIndex(2, 4, false, 2, 5) == 4, "normal tab reorders to end of strip");
    Check(!TabDragRules.IsOutsideStrip(15, 34) && TabDragRules.IsOutsideStrip(-35, 34) && TabDragRules.IsOutsideStrip(70, 34), "vertical tear-off threshold works");
}

Console.WriteLine("\n0.6.2: downloads store & privacy");
{
    var ds = new DownloadStore();
    ds.Upsert(new DownloadRecord { Id = "1", FileName = "report.pdf", FullPath = @"C:\Downloads\report.pdf", Url = "https://example.com/report.pdf", ReceivedBytes = 500, TotalBytes = 1000, State = DownloadState.InProgress, StartedTicks = 100, IsPrivate = false });
    ds.Upsert(new DownloadRecord { Id = "2", FileName = "secret.zip", FullPath = @"C:\Downloads\secret.zip", Url = "", ReceivedBytes = 2048, TotalBytes = 2048, State = DownloadState.Completed, StartedTicks = 200, IsPrivate = true });
    ds.Upsert(new DownloadRecord { Id = "3", FileName = "setup.exe", FullPath = @"C:\Downloads\setup.exe", Url = "https://example.com/setup.exe", ReceivedBytes = 1048576, TotalBytes = 1048576, State = DownloadState.Completed, StartedTicks = 300, IsPrivate = false });
    Check(ds.ActiveCount == 1, "ActiveCount counts only InProgress");
    var ser = ds.Serialize();
    Check(!ser.Contains("secret.zip") && !ser.Contains("report.pdf") && ser.Contains("setup.exe"), "Serialize skips private and in-progress downloads");
    var parsed = DownloadStore.Parse(ser);
    Check(parsed.Items.Count == 1 && parsed.Items[0].FileName == "setup.exe" && parsed.Items[0].State == DownloadState.Completed, "DownloadStore round-trips completed non-private entries");
    Check(ds.ClearCompleted() == 2 && ds.Items.Count == 1 && ds.Items[0].Id == "1", "ClearCompleted keeps active downloads");
    Check(DownloadStore.FormatBytes(1536) == "1.5 KB" && DownloadStore.FormatBytes(2097152) == "2 MB", "FormatBytes formats KB/MB");
}

Console.WriteLine("\n0.6.2: single-instance Mutex & NamedPipe protocol");
{
    var mStd = SingleInstanceProtocol.MutexName(true, "Neil");
    var mTot = SingleInstanceProtocol.MutexName(false, "Neil");
    Check(mStd != mTot && mStd.StartsWith("Local\\LeanBrowser-Standard-") && mTot.StartsWith("Local\\LeanBrowser-Total-"), "MutexName is per-edition and per-user");
    Check(SingleInstanceProtocol.Encode(Array.Empty<string>()) == "new-window", "no args encodes as new-window");
    Check(SingleInstanceProtocol.Encode(new[] { "--private" }) == "new-private-window", "--private encodes as new-private-window");
    var enc = SingleInstanceProtocol.Encode(new[] { "https://example.com", "--private", "https://bbc.co.uk" });
    var dec = SingleInstanceProtocol.Decode(enc);
    Check(dec.IsPrivate && dec.Urls.Count == 2 && dec.Urls[0] == "https://example.com" && dec.Urls[1] == "https://bbc.co.uk", "Encode/Decode preserves private flag and URLs");
    var decNew = SingleInstanceProtocol.Decode("new-window");
    Check(!decNew.IsPrivate && decNew.Urls.Count == 0, "new-window decodes to normal empty URL list");
}

Console.WriteLine("\n0.6.2: Home pins, Most-used blocklist & granular History deletion");
{
    var pins = new HomePins();
    Check(pins.Add("YouTube", "youtube.com") && pins.Items[0].Url == "https://youtube.com", "HomePins normalizes URL and adds");
    Check(!pins.Add("Dup", "https://youtube.com"), "HomePins rejects duplicate URL");
    Check(pins.Add("BBC", "https://bbc.co.uk") && pins.Add("GitHub", "https://github.com"), "adds multiple pins");
    Check(pins.Move(2, 0) && pins.Items[0].Title == "GitHub", "Move reorders pins");
    Check(pins.Update(0, "GH", "https://github.com/explore") && pins.Items[0].Title == "GH", "Update edits pin");
    var p2 = HomePins.Parse(pins.Serialize());
    Check(p2.Items.Count == 3 && p2.Items[0].Title == "GH" && p2.ContainsUrl("https://bbc.co.uk"), "HomePins round-trips via Serialize/Parse");
    Check(p2.RemoveByUrl("https://bbc.co.uk") && p2.Items.Count == 2, "RemoveByUrl unpins cleanly");

    var blk = new MostUsedBlocklist();
    Check(blk.Add("https://www.reddit.com/r/all") && blk.IsBlocked("reddit.com") && blk.IsBlocked("https://reddit.com/x"), "MostUsedBlocklist normalizes host/URL");
    var blk2 = MostUsedBlocklist.Parse(blk.Serialize());
    Check(blk2.IsBlocked("www.reddit.com") && !blk2.IsBlocked("bbc.co.uk"), "MostUsedBlocklist round-trips");

    var hist = new History();
    var now = DateTime.Now;
    hist.Add("https://www.example.com/a", "A", now);
    hist.Add("https://example.com/b", "B", now.AddSeconds(1));
    hist.Add("https://other.org/c", "C", now.AddSeconds(2));
    Check(hist.RemoveUrl("https://example.com/b") && hist.Items.Count == 2, "History.RemoveUrl deletes one entry");
    hist.Add("https://www.example.com/d", "D", now.AddSeconds(3));
    Check(hist.RemoveDomain("example.com") == 2 && hist.Items.Count == 1 && hist.Items[0].Url == "https://other.org/c", "History.RemoveDomain deletes all entries for domain");
}

Console.WriteLine("\n0.6.3: seamless A-B loop, inline YouTube A/B/x controls, hotkeys");
{
    var a = new TabAudio();
    Check(a.ApplyLoopAction("a", 5.184) && a.LoopA == 5.18 && a.LoopB == null && !a.LoopEnabled, "inline/hotkey A sets A only (loop not yet on)");
    Check(a.ApplyLoopAction("b", 9.0) && a.LoopB == 9.0 && a.HasValidLoop, "inline/hotkey B after A sets B and turns the loop on");
    Check(!a.ApplyLoopAction("b", 3.0) && a.LoopB == 9.0 && a.HasValidLoop, "B before A is ignored");
    Check(a.ApplyLoopAction("x", null) && !a.LoopEnabled && a.LoopA == 5.18 && a.LoopB == 9.0, "x pauses an active loop but keeps A and B");
    var paused = a.ToJson();
    Check(paused.Contains("\"la\":5.18") && paused.Contains("\"lb\":9") && !paused.Contains("\"le\""), "paused loop still sends A and B to the page (buttons/highlight), without le");
    Check(a.ApplyLoopAction("x", null) && a.HasValidLoop, "x again resumes a paused loop");
    Check(a.ApplyLoopAction("a", 9.5) && a.LoopA == 9.5 && a.LoopB == null && !a.LoopEnabled, "moving A past B drops the old B");
    Check(a.ApplyLoopAction("clear", null) && !a.HasLoopPoints && !a.LoopEnabled, "clear removes A and B");
    Check(!a.ApplyLoopAction("a", null) && !a.ApplyLoopAction("zzz", 1), "A without a video time, or an unknown action, changes nothing");
    a.Rev = 7;
    Check(a.ToJson().Contains("\"rev\":7") && a.Copy().Rev == 7 && new TabAudio().ToJson() == "{\"v\":1,\"m\":false}", "state revision is sent to the page and copied; default JSON unchanged");

    Check(TabAudio.YouTubeVideoKey("https://www.youtube.com/watch?v=abc123&t=5s") == "v:abc123", "YouTube watch URL -> video key");
    Check(TabAudio.YouTubeVideoKey("https://www.youtube.com/watch?v=abc123") != TabAudio.YouTubeVideoKey("https://www.youtube.com/watch?v=zzz999"), "different YouTube videos have different keys");
    Check(TabAudio.YouTubeVideoKey("https://www.youtube.com/watch?v=abc123&list=PL1") == TabAudio.YouTubeVideoKey("https://www.youtube.com/watch?v=abc123"), "same video in a playlist keeps its key");
    Check(TabAudio.YouTubeVideoKey("https://www.youtube.com/shorts/sh0rt") == "shorts:sh0rt" && TabAudio.YouTubeVideoKey("https://youtu.be/abc123") == "v:abc123"
          && TabAudio.YouTubeVideoKey("https://www.youtube-nocookie.com/embed/abc123") == "embed:abc123", "Shorts, youtu.be and embed URLs -> video keys");
    Check(TabAudio.YouTubeVideoKey("https://www.youtube.com/") == "p:/" && TabAudio.YouTubeVideoKey("https://example.com/watch?v=abc") == null && TabAudio.YouTubeVideoKey(null) == null, "YouTube home has a key; non-YouTube pages have none");

    string? js = null, appDir = null;
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && js == null; d = d.Parent)
    { var p2 = Path.Combine(d.FullName, "src", "LeanBrowser.App", "inject", "tab-audio.js"); if (File.Exists(p2)) { js = p2; appDir = Path.Combine(d.FullName, "src", "LeanBrowser.App"); } }
    if (js == null) Console.WriteLine("  skip 0.6.3 page script checks (tab-audio.js not found)");
    else
    {
        var t = File.ReadAllText(js);
        Check(t.Contains("requestAnimationFrame") && t.Contains("cancelAnimationFrame") && t.Contains("visibilitychange") && !t.Contains("loopTimer"), "loop engine uses requestAnimationFrame (no 120 ms interval) and stops when hidden");
        Check(t.Contains("loopB - lead(el)") && t.Contains("guardUntil"), "loop jumps just before B with a double-seek guard");
        Check(t.Contains("lb-ab-group") && t.Contains(".ytp-right-controls") && t.Contains("lb-ab-range") && t.Contains("lb-ab-tick"), "inline YouTube A/B/x buttons and scrub-bar range highlight present");
        Check(t.Contains("yt-navigate-finish") && t.Contains("video-changed") && t.Contains("kind: 'abloop'"), "YouTube SPA video change clears the loop and posts loop changes to the browser");
        Check(!t.Contains("animation") && !t.Contains("@keyframes") && !t.Contains("transition"), "inline controls are static (no flashing/pulsing animation)");
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("node", "--check \"" + js + "\"") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
            using var pr = System.Diagnostics.Process.Start(psi)!;
            var err = pr.StandardError.ReadToEnd(); pr.WaitForExit(20000);
            Check(pr.ExitCode == 0, "node --check tab-audio.js passes" + (pr.ExitCode == 0 ? "" : ": " + err.Trim()));
        }
        catch (Exception ex) { Console.WriteLine("  skip node --check (" + ex.Message + ")"); }
        var main = File.ReadAllText(Path.Combine(appDir!, "MainForm.cs"));
        Check(main.Contains("Keys.Alt | Keys.OemOpenBrackets") && main.Contains("Keys.Alt | Keys.OemCloseBrackets") && main.Contains("LoopHotkey(\"x\""), "Alt+[ / Alt+] / Alt+\\ loop hotkeys registered");
        var cef = File.ReadAllText(Path.Combine(appDir!, "CefTab.cs"));
        Check(cef.Contains("\"abloop\"") && cef.Contains("LoopHotkeyAsync") && cef.Contains("OnAudioAddressChanged"), "browser handles page loop messages, hotkeys and YouTube video changes");
        Check(File.ReadAllText(Path.Combine(appDir!, "VolumeForm.cs")).Contains("Alt+[ set A, Alt+] set B"), "Audio dialog shows the loop hotkey hint");
    }
}

Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;
