# Lean Browser: architecture (0.2.0)

StandingInRed Studios. Local repo only; never push (Totalmobile-related code).

## 1. Engine: CEF via CefSharp, x86
- **Decision:** embedded Chromium via CefSharp.WinForms 158.0.70 and chromiumembeddedframework.runtime.win-x86 158.0.7. WebView2 was dropped.
- **Why:** Neil wants no Microsoft diagnostics at all.
  - The WebView2 runtime is part of Edge and has its own diagnostic data paths that can't be verified to send nothing.
  - CEF is plain Chromium with no Microsoft code.
  - CEF's crash reporter only runs when `crash_reporter.cfg` ships next to the exe. We never ship one.
- **Privacy switches** (Program.cs CefSetup):
  - Command-line flags: `disable-background-networking`, `disable-component-update`, `disable-sync`, `disable-breakpad`, `disable-spell-checking`, plus `disable-features` for Translate, OptimizationHints, MediaRouter and others.
  - Preferences set off: spellcheck, Safe Browsing, autofill, search suggest and translate.
  - CEF logging is off.
- **Costs Neil accepted:**
  - It's about 300 MB unzipped, against a few MB for WebView2.
  - There are no automatic security updates.
  - There's no H.264/AAC, because stock CEF has no proprietary codecs.
- **x86:** the Hikvision WebComponents ActiveX plugin is 32-bit. The IE tab therefore has to run in a 32-bit process, so the whole app is x86.
- **Runtime:** .NET Framework 4.8 WinForms. The x86 VC++ runtime (msvcp140/vcruntime140) is shipped app-local.

## 2. Process and layout
- **src/LeanBrowser.Core (net48 + net10.0):** pure logic, unit-tested on Linux.
  - Filter engine
  - Search engines and reverse image search
  - Job Alert tracker and ntfy budget
  - Auto Refresh options
  - Totalmobile safety regex and job detection
  - VPN catalog and profiles
  - Bookmarks, site rules, history and the key-value store
- **src/LeanBrowser.App (net48 x86):**
  - The WinForms shell (MainForm)
  - CefTab, with the request, popup, render and context-menu handlers
  - IeTab
  - AdBlock (list download and cache)
  - JobAlertService, AutoRefreshController and the feature windows
  - VpnService
- **src/LeanBrowser.App/inject/:** the three extensions' content scripts, copied verbatim, plus `shim.js`. The shim provides `window.__lb` with a small chrome.runtime/chrome.storage shim, and the bridge is `CefSharp.PostMessage`.
  - Inject.cs builds one bundle.
  - It's injected into every frame on Totalmobile pages through `OnContextCreated`, and only there.
- **src/LeanBrowser.Tests:** a console test runner. `--dump-bundle` writes the exact injected bundle.
- **tests/bundle-e2e.mjs:** runs that bundle in headless Chromium against the extensions' mock pages.

## 3. Ad and tracker blocking
- **Engine:** our own engine in C# (FilterEngine.cs), reading uBO/ABP syntax.
  - **Network rules:**
    - Plain `||host^` rules, the bulk of every list, go into hash sets.
    - Other rules are bucketed by their rarest token.
    - The rest (about 900) are checked linearly, after a quick literal check.
  - **Cosmetic rules:** CSS injected per frame.
  - **Measured with the real lists:** about 345k network rules load in 1 to 2 s, using about 130 to 190 MB of managed heap (64-bit test). Each request check takes about 50 µs; the any-list rules dominate that.
- **Not supported:** scriptlets, procedural filters, `$removeparam` and `$csp`.
- **adblock-rust wasn't used:** the box's rustc has no i686-pc-windows std and rustup isn't installed. Building a 32-bit Windows DLL needs that toolchain. It's a possible later upgrade for scriptlet support.
- **Hookup:** `IResourceRequestHandler.OnBeforeResourceLoad` returns Cancel for blocked requests. The per-site Shield setting lives in SiteRules.

## 4. IE tab (Hikvision)
- **Control:** WinForms `WebBrowser` (MSHTML), in-process and x86.
  - FEATURE_BROWSER_EMULATION=11001 is set for LeanBrowser.exe in HKCU.
  - ScriptErrorsSuppressed is false, so IE's ActiveX "allow add-on" prompts can show.
- **Isolation:** it deliberately runs nothing of ours.
- **Setup menu:**
  - Remembers the site in IE mode.
  - Adds it to Trusted Sites in HKCU (ZoneMap\Ranges for IPs, Domains for names).
  - Sets zone 2 (Trusted) only: 1200, 1201, 1405, 2201, 2000 and 1400 = allow; 1001 and 1004 = prompt; 120B = 3.
- **Fallback:** opens the site in Edge for "Reload in Internet Explorer mode".
- **Not available in private windows:** MSHTML shares the WinINet cookie store.

## 5. Totalmobile features
- **Auto Refresh:** a C# timer sends CLICK_REFRESH to every frame.
  - The extension script finds the Search button, or the picked one.
  - It refuses dangerous controls, and C# checks again against TotalmobileSafety's regex.
- **Job Alert:**
  - Page script detects emergency rows with Status New. The outline is a steady red, never animated.
  - C# JobAlertTracker handles beeps, the NotifyIcon notification and ntfy (250/day budget).
- **Total Filters:** presets are applied through the extension's own TFApply in the page, which only ever clicks Apply.
- **Hard rule:** Book, Allocate, Release, Save Order and the other refused controls are never clicked.

## 6. Private mode
- One shared `RequestContext` with an empty CachePath (in memory). It's reference-counted by private tabs and disposed when the last one closes.
- Private tabs write no history, autocomplete or session data.

## 7. Search
- Eight engines, each with web and images URLs.
- LAN addresses and IPs resolve to http.
- No suggestion calls.
- Reverse image search passes the image URL to the engine, and refuses data:, blob:, file: and LAN images with an explanation.

## 8. VPN
- VpnCatalog lists each provider's install paths and automation level.
- VpnProfile maps connect/disconnect to the provider's CLI, to an app launch, or to WireGuard/OpenVPN GUI commands.
- Elevated commands use `runas`, so expect a UAC prompt.
- See the README table.

## 9. Risks / untested
See the README section "What has not been tested". In short, nothing has run on real Windows, the live Totalmobile site or a real Hikvision NVR.
