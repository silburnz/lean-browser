# Lean Browser: architecture plan (phase 1)

StandingInRed Studios. Windows 10 target. Status: plan plus a compiling scaffold. The heavy work (ad-block engine,
Totalmobile ports, VPN UI, single-exe packaging) is phase 2.

## 1. Engine choice and size

| Option | What ships | Realistic size | Verdict |
|---|---|---|---|
| Chromium fork (like Brave or ungoogled-chromium) | the whole browser: chrome.dll, ICU, V8 snapshots, resources | installer ~100-130 MB, installed ~300-400 MB | Can't get near 50 MB. Building needs a Windows machine with VS 2022, 100+ GB disk and hours per build. Every Chromium security update means a rebase. |
| CEF (Chromium Embedded Framework) + small C++ shell | libcef.dll (~200 MB on its own) + paks + ICU | zipped ~90-110 MB, installed ~200-300 MB | Same engine, still 4-6x over budget. Our app has to ship security updates for it. |
| **Native shell on the system WebView2 runtime (chosen)** | our exe + WebView2 SDK DLLs; the Chromium engine is the Edge WebView2 runtime already on Windows 10 | measured scaffold: about 1 MB (exe 24 KB, Core 22 KB, WebView2.Core 704 KB, WinForms 39 KB, loader 155 KB). With adblock-rust DLL (est. 3-6 MB) about 5-8 MB. Filter lists (~3-5 MB) download on first run. | Meets the 50 MB goal by a wide margin. Same Chromium engine as Edge, H.264/AAC codecs included, Microsoft keeps it patched. |

**Realistic floor for anything that bundles Chromium: about 90-110 MB compressed, 200+ MB on disk.** The closest
option that meets 50 MB is to stop bundling it. Honest trade-off: the WebView2 runtime is Microsoft's Edge engine and
auto-updates through Edge Update. That's separate from Windows Update and keeps it patched, but it isn't a "fork" we control.

Language: C# on .NET Framework 4.8 WinForms, the same toolchain as KeySpammer and GoddessLens. .NET 4.8 ships with
Windows 10, so nothing needs installing, and it compiles on this Linux box. C++ Win32 against WebView2 would save about
700 KB but can't be built here (needs MSVC, or mingw plus WebView2 headers, which is fragile), so it isn't worth it.

### Bitness
The app is **x86 (32-bit)** on purpose. Most CCTV ActiveX plugins are 32-bit only, and the IE tab hosts the plugin
in-process. WebView2's browser and renderer processes are separate processes that run 64-bit on 64-bit Windows anyway,
so the browsing engine loses nothing. If the CCTV plugin turns out to be 64-bit, flip PlatformTarget to x64.

### Single exe
`WebView2LoaderPreference=Static` only works for native C++ projects. I checked the 1.0.4402.50 package targets:
for .NET it still copies `runtimes/win-x86/native/WebView2Loader.dll`. Phase 2 plan: embed the three WebView2 DLLs,
the loader and the adblock DLL as resources. On first run, extract them to `%LOCALAPPDATA%\\LeanBrowser\\bin\\<version>`,
load the managed ones through `AppDomain.AssemblyResolve` and point the loader there with
`CoreWebView2Environment.SetLoaderDllFolderPath`. Result: one `LeanBrowser.exe` of about 5-8 MB.

## 2. Ad and tracker blocking

**Engine: Brave's adblock-rust** (MPL-2.0). It's the engine Brave ships, supports uBO/ABP network syntax (`$domain`,
`$third-party`, `$redirect`, `$removeparam`, `$csp`, exceptions, `$important`), cosmetic filters and uBO scriptlets,
and it serialises a compiled engine for fast startup. Nothing in C# comes close. Wrap it in a tiny Rust `cdylib`
(`native/adblock-ffi`, about 150 lines) exposing a C ABI:
- `ab_engine_load(lists, resources)`, `ab_engine_serialize` / `ab_engine_deserialize`
- `ab_check(url, source_url, request_type)` -> block / redirect URL / removeparam result
- `ab_url_cosmetic(url)` -> JSON (hide selectors, style rules, scriptlet script, generichide flag)
- `ab_hidden_class_id_selectors(classes, ids, exceptions)` -> selectors

Built for `i686-pc-windows-gnu` (x86, matching the app). P/Invoke from C# sits behind the existing `IRequestFilter`.
The phase 1 `HostListFilter` placeholder only handles `||host^` rules, so the pipeline can be tested.

**Network hook:** `CoreWebView2.AddWebResourceRequestedFilter("*", All, RequestSourceKinds.All)`, which covers
iframes and service workers on SDK 1.0.2210+. `WebResourceRequested` either sets a 403 response or a redirect
resource (uBO's noop.js, 1x1.gif and so on). The engine call is microseconds. The overhead is WebView2 routing every
request through the host. Brave/uBO-class results are expected, but per-request cost is higher than in-engine
blocking (untested here; measure on Neil's PC).

**Cosmetic filtering:** one bootstrap script via `AddScriptToExecuteOnDocumentCreatedAsync`, which runs in every
frame. It asks the host over `chrome.webview.postMessage` for `ab_url_cosmetic(location.href)`, injects a
`display:none !important` stylesheet and the scriptlets, then runs a MutationObserver that reports new class/id
names in batches. Those go to `ab_hidden_class_id_selectors`, which is the generic-hide approach Brave uses.

**Lists** (Brave/uBO defaults), cached in `%LOCALAPPDATA%\\LeanBrowser\\lists` and refreshed every 24 h using ETag/If-Modified-Since:
- EasyList: https://easylist.to/easylist/easylist.txt
- EasyPrivacy: https://easylist.to/easylist/easyprivacy.txt
- uBlock filters, privacy, badware, quick fixes and unbreak: https://ublockorigin.github.io/uAssets/filters/{filters,privacy,badware,quick-fixes,unbreak}.txt
- Peter Lowe's: https://pgl.yoyo.org/adservers/serverlist.php?hostformat=adblockplus&showintro=0
- Online Malicious URL Blocklist: https://malware-filter.gitlab.io/malware-filter/urlhaus-filter-agh-online.txt
- Optional toggles: EasyList Cookie, Fanboy Annoyances
- Scriptlet/redirect resources come from uBO's `uAssets`/`scriptlets`. Their licence is GPLv3, which is fine for personal use. Don't redistribute without GPL terms.

**Per-site toggle:** the toolbar **Shield** button flips `SiteRules` for the current host. Rules are stored without
`www.`, subdomains inherit the parent's rule, and they're saved to `sites.txt`. When the shield is off, network
checks and cosmetic injection are skipped for any request whose top-level page is that site. The tab reloads.
This part is already in the scaffold and unit-tested.

Also on: WebView2's built-in tracking prevention set to **Strict** (`PreferredTrackingPreventionLevel`).

## 3. IE mode for the CCTV viewer (hard requirement)

WebView2 has **no IE mode**, and Edge's IE mode can't be embedded. Path chosen: an **IE tab type** hosting the Windows
`WebBrowser` control (MSHTML/Trident, still part of Windows 10 even though the IE11 app is retired). It can load
ActiveX controls.
- On startup the app sets `HKCU\\Software\\Microsoft\\Internet Explorer\\Main\\FeatureControl\\FEATURE_BROWSER_EMULATION\\LeanBrowser.exe = 11001`
  (IE11 edge mode; otherwise the control renders as IE7). No admin needed. Done in the scaffold.
- Per-site **IE mode** rule, using the toolbar "IE mode" button. Saved in `SiteRules`. Navigating to that host
  always opens an IE tab. Done in the scaffold.
- ActiveX follows IE zone security. Phase 2 adds a one-click helper that puts the CCTV host into the Trusted Sites zone
  (`HKCU\\...\\Internet Settings\\ZoneMap`) and offers to allow "Initialize and script ActiveX controls not marked as
  safe" for that zone only. Options: `FEATURE_RESTRICT_ACTIVEXINSTALL` / `FEATURE_ZONE_ELEVATION` per exe.
- **The plugin must already be installed on the PC.** If it's normally installed as a CAB from the camera's web page,
  the WebBrowser control may block the install. The vendor's standalone plugin installer is more reliable.
- Fallbacks if MSHTML hosting fails: (a) Edge's own IE mode (`edge://settings/defaultBrowser` -> allow reload in
  IE mode, plus that site in the IE mode list); Lean Browser can launch Edge for that one host. (b) Many NVRs
  (Hikvision, Dahua and others) have newer plugin-free web viewers or a desktop client.

Untestable here: everything about the real plugin. **Needs from Neil: the CCTV brand/model, the viewer URL
(e.g. `http://192.168.x.x`) and the plugin name.**

## 4. VPN profile switcher

A switcher, not a VPN client. It runs the provider's own official CLI or app, or installs/removes a WireGuard/OpenVPN
tunnel from a config file Neil downloaded. Only one profile is active at a time: switching disconnects the previous one
first. These are system-wide VPNs, not browser-only (see the option below). Command building is in `Core/Vpn.cs` and unit-tested.

| Provider | Official Windows CLI? | Handoff |
|---|---|---|
| **NordVPN** (Nord Security; registered in Panama) | Yes (support article "Connect to NordVPN (Windows) with Command Prompt") | `"C:\\Program Files\\NordVPN\\nordvpn.exe" -c -g "United Kingdom"`, `-c -n "United States #3710"`, `-d` to disconnect |
| **Mullvad** | Yes, `mullvad` comes with the app | `mullvad relay set location gb lon` then `mullvad connect`; `mullvad disconnect`; `mullvad status` |
| **Surfshark** | No | WireGuard `.conf` from my.surfshark.com -> Manual setup -> WireGuard, or OpenVPN `.ovpn`. Without a config, it just opens the Surfshark app |
| **ProtonVPN** | No (the official CLI is Linux only) | WireGuard `.conf` from account.protonvpn.com -> Downloads -> WireGuard, or OpenVPN `.ovpn`. Without a config, it opens the Proton VPN app |
| Any WireGuard config | WireGuard for Windows | `wireguard.exe /installtunnelservice "C:\\path\\name.conf"` / `wireguard.exe /uninstalltunnelservice name`. **Needs admin**, so there's a UAC prompt on each switch |
| Any OpenVPN config | OpenVPN GUI 11+ | `openvpn-gui.exe --command connect name` / `--command disconnect name` (config in `%USERPROFILE%\\OpenVPN\\config`) |

Option (phase 2, if wanted): **browser-only VPN** using the provider's SOCKS5 proxy. NordVPN and Surfshark offer SOCKS5
with service credentials; Mullvad's works while connected. A WebView2 environment started with `--proxy-server=socks5://...`
routes only this browser. That needs a restart of the browser engine per switch.

## 5. Built-in Totalmobile features (ported from the extensions)

All of it stays **local, never pushed**. Hard rule: **never clicks Book, Allocate or Release.** The deny regexes from
Auto Refresh (`UNSAFE_RE`) and Total Filters (`DANGER`) are merged in `Core/TotalmobileSafety.cs` (tested), and the
same pattern is shipped into the injected scripts.

How: the extensions' page logic is plain JS (`auto-refresh/lib/locate-refresh.js`, `book-appt.js`, `filter-snapshot.js`,
`page-hook.js`; `total-filters/lib/{parse,presets,safety,apply,recorder}.js`, `page-hook.js`; `job-alert/detect.js`,
`content.js`). It's embedded and injected with `AddScriptToExecuteOnDocumentCreatedAsync`, but only on hosts that
match the Totalmobile rule. A ~50-line shim replaces `chrome.runtime` / `chrome.storage` with
`chrome.webview.postMessage` to C#. WebView2 scripts run in the page's main world, so the MAIN-world hooks work as
they are. The isolated-world scripts are already IIFEs.

| Extension | Native feature |
|---|---|
| Auto Refresh 1.1.1 | Per-tab "Auto refresh" menu: interval presets 5s-15m or custom, jitter, background-only. Modes: click Search (default on Totalmobile), click Refresh, click a picked button (refuses booking controls), reload (fallback off by default). The timer runs in C#, so Chrome's background-tab throttling no longer applies. The script skips the click while typing in a search box and warns quietly if the filter text changes. Book Appt: intercept the user's click and open `bookappointment.aspx?id=...` in a **new window** via `NewWindowRequested` / host call. It never clicks Book Appt itself. Countdown in the tab title or a status chip, with no flashing. |
| Total Filters 0.1.2 | "Filters" toolbar dropdown with one button per preset (built-ins: Responsive Electrical Work, MVHR Servicing). Applies them through the live Filter modal, only clicking Filter/selects/tags/Reset/OK/Cancel. Save, rename, reorder, import/export JSON in a settings dialog. Checklist and copy-filter-text fallbacks. |
| Job Alert 1.2.0 | Watches the Order / Order Target Date / Status table. An emergency is a target date with a time **and** Status = New (case-insensitive, configurable; time-only if the Status column is missing). Steady red outline (no flashing), a beep every 60 s (configurable) from C#, a Windows notification, ntfy phone push from C# with the 250/day counter and pause at 240, Mark done/undo, snooze, mute. Detection is ported to C# in `Core/JobAlertDetect.cs` (tested). |
| Job Allocator 0.1.2 (noted, not in scope) | Suggest-only chips and route panel. It could be ported the same way later if Neil wants it. |

## 6. Privacy and telemetry

The app itself has no telemetry, no update pings and no crash reporter. Crashes go to a local
`%LOCALAPPDATA%\\LeanBrowser\\crash.log`, with an optional ntfy push to Neil's own topic. Applied in the scaffold:
- `IsPasswordAutosaveEnabled=false`, `IsGeneralAutofillEnabled=false`, `IsReputationCheckingRequired=false` (no SmartScreen URL lookups), tracking prevention Strict.
- Browser args: `--no-first-run --disable-sync --disable-domain-reliability --disable-background-networking --disable-component-update --disable-breakpad --disable-features=msSmartScreenProtection,AutofillServerCommunication,OptimizationHints,MediaRouter`.
  WebView2 accepts most Chromium switches, but some are ignored. Verify on Windows with a traffic capture.
- No Google or Microsoft sign-in, sync, AI or sidebar. WebView2 has none of the Edge UI features, and we add none.
- Default search: DuckDuckGo (changeable).

**Honest limits:** the WebView2 runtime is Microsoft's. It may send diagnostic data according to the Windows
"Diagnostic data" setting (set it to Required) and it may send crash dumps to Microsoft. An app can't fully switch that
off. The Evergreen runtime also updates itself through Edge Update. The alternative, a "Fixed Version" runtime, stops
that but adds ~170 MB and loses security fixes.

## 7. Video
WebView2 includes Edge's proprietary codecs (H.264, AAC, HEVC if the Windows extension is installed), so YouTube and
normal HTML5 video should play. DRM streaming (Netflix, Prime, Disney+) isn't guaranteed in WebView2. Untested.

## 8. Project layout
```
lean-browser/
  ARCHITECTURE.md  README.md  build.sh  .gitignore
  src/LeanBrowser.Core/    pure logic, net48 + net10.0: SiteRules, Bookmarks, TotalmobileSafety, JobAlertDetect, Vpn, RequestFilter
  src/LeanBrowser.App/     WinForms x86 exe: MainForm (toolbar + tabs), WebViewTab, IeTab, IE emulation, privacy
  src/LeanBrowser.Tests/   console unit tests (run on Linux with dotnet)
  native/adblock-ffi/      (phase 2) Rust cdylib over adblock-rust
  inject/                  (phase 2) bootstrap + ported Totalmobile scripts, embedded as resources
```

## 9. Building on this box
`./build.sh` runs the unit tests (net10.0) and builds the net48 exe with .NET SDK 10 plus
Microsoft.NETFramework.ReferenceAssemblies, the same as KeySpammer. Phase 2 needs a Rust toolchain for
`i686-pc-windows-gnu`, which means mingw-w64 (not installed yet; apt package or cargo-xwin).

## 10. Risks / can't be tested here
- Nothing has run on Windows yet: the window, WebView2 init, the IE tab, ActiveX, codecs. Only compile and unit tests are verified here.
- The CCTV plugin is the biggest unknown (bitness, zone settings, CAB install blocked in hosted MSHTML).
- WebView2 telemetry, crash reporting and auto-update can't be fully controlled (see section 6).
- The `WebResourceRequested` overhead on heavy pages needs measuring on real hardware.
- Ported Totalmobile scripts were only ever tested against mocks, like the extensions.
- Cross-compiling adblock-rust for x86 Windows hasn't been tried on this box.
