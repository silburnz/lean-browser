using LeanBrowser.Core;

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

Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;
