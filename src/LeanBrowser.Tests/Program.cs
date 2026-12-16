using LeanBrowser.App;
using LeanBrowser.Core;
if (args.Length == 2 && args[0] == "--dump-bundle")
{
    File.WriteAllText(args[1], LeanBrowser.App.Inject.TotalmobileBundle("{\"bookApptNewWindow\":true}"));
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
        Check(TotalmobileSafety.IsForbidden(t), "forbidden: " + t);
    foreach (var t in new[] { "Search", "Refresh", "Filter", "OK", "Cancel", "Reset", "Search Address" })
        Check(!TotalmobileSafety.IsForbidden(t), "allowed: " + t);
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

Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;
