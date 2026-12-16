# Lean Browser: architecture (0.4.0)

StandingInRed Studios. Local repo only; never push (Totalmobile-related code).

## 1. Engine: CEF via CefSharp, x86 (unchanged in 0.3.0)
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

## 3. Ad and tracker blocking (0.3.0: Brave's adblock-rust)
- **native/lbadblock:** a Rust cdylib around adblock-rust 0.13.7, with the css-validation feature on so procedural filters come out as JSON.
  - It exports a C ABI (cdecl, UTF-8): lb_engine_new / deserialize / serialize, use_resources, should_block (0 allow, 1 block, 2 redirect, 3 rewritten), check (JSON), cosmetic (UrlSpecificResources JSON), hidden_selectors, and the free functions.
  - It's built with i686-pc-windows-gnu (mingw-w64) into a 4.8 MB DLL. Its only imports are Windows system DLLs, so there's no libgcc or winpthread to ship.
  - **Test harness:** the same crate also builds lbadblock-cli, which speaks JSON lines. The Linux browser tests use it, so they exercise the same wrapper code as the DLL.
- **native/gen-resources.mjs:** builds adblock-rust Resource JSON from uBlock Origin's builtinScriptlets and redirect-resources plus brave/adblock-resources. It's the same approach as Brave's packager:
  - Scriptlet content is the function source; .fn helpers become fn/javascript dependencies.
  - requiresTrust maps to permission bit 1.
  - All lists are parsed with permission 1, Brave's default-list trust level.
- **AdblockRust.cs:** P/Invoke wrapper. Every call takes a lock, because the engine is not thread-safe.
- **AdBlock.cs:**
  - Downloads Brave's default list set (26 URLs) every 24 h.
  - Builds the engine, or loads it from brave-engine.dat. The cache is stamped with the DLL version and the list file times.
  - Loads adblock-resources.json.
  - Falls back to the 0.2 C# FilterEngine only on DllNotFound, BadImageFormat or EntryPointNotFound.
- **CefTab:**
  - **Network:** OnBeforeResourceLoad cancels blocked requests. For redirect rules it keeps the data: body and serves it from GetResourceHandler. $removeparam rewrites request.Url.
  - **Document start:** in OnBeforeBrowse (before the request goes out) the tab registers the host's script with DevTools Page.addScriptToEvaluateOnNewDocument. The script is inject/adblock.js with the host guard, the config and the engine's injected_script.
  - **Fallback injection:** OnContextCreated injects the same script into frames the hook missed. The script guards itself with window.__lbAb, so it never runs twice.
  - **Generic class/id hiding:** a MutationObserver posts batches of new classes/ids through CefSharp.PostMessage, and the host answers with selectors via __lbAbAdd.
  - **Reset:** Shield toggles and engine rebuilds remove the registered scripts.
- **inject/adblock.js:**
  - Scriptlets run first.
  - Hide rules go into a constructable stylesheet, one insertRule per selector, so one bad selector can't void the rest.
  - A procedural runner handles has-text, matches-css(-before/-after), matches-attr, matches-path, min-text-length, upward and xpath, with the hide, remove, style, remove-attr and remove-class actions.
- **Tests:**
  - native/dlltest (C, run under Wine 32-bit)
  - the P/Invoke section of the unit tests
  - tests/adblock-e2e.mjs (fixtures on real hostnames)
  - tests/youtube-verify.mjs (live YouTube, with and without the blocker)

### 0.3.1 additions
- **HtmlInjector + HtmlInjectFilter (CefTab):** an IResponseFilter for main/sub-frame text/html on hosts whose cosmetic result has scriptlets. Bytes are held only until the first script tag (outside comments) or the end of head. Our element goes there with the page's nonce, then the rest streams through untouched. Offsets are found in a Latin-1 view, so UTF-8 is never re-encoded. Totalmobile pages are never rewritten.
- **adblock.js** reports ab-status (via, scriptlets, hide/procedural counts, scriptlet error, YouTube ad data left) to CefTab. The Shield menu and adblock.log use it.
- **inject/ryd.js:** standalone Return YouTube Dislike client, injected in OnContextCreated on YouTube main frames. It follows yt-navigate-finish, and window.__lbRydStop() removes it.
- **MenuFitMath / MenuFit:** pure placement math (unit-tested) plus a hook on every toolbar dropdown and submenu (DropDownOpening, before WinForms computes the location). The page context menu is rebuilt from CEF's IMenuModel as a ContextMenuStrip and shown with ShowAt, clamped to the form's client rectangle.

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

- 0.3.1: **IeFullscreen** is an out-of-context WinEvent hook on our own process (no injection). A plugin window covering the IE view = fullscreen. The form goes immersive and the window plus its largest child are stretched; shrink, hide or Esc = exit. Everything is logged to ie.log with DPI. **SiteRules.NeverIe** keeps YouTube and other big public sites out of the IE tab.
- 0.3.1 tab strip: owner-drawn TabControl with a permanent last "+" page (selection cancelled, opens a tab on click) and a × hit-test. Labels are trimmed to a per-tab character budget. Hidden tabs = TabPage removed from the strip, and its browser control parented to an off-screen panel so it keeps running.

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

## Diagnostics (0.3.2)
- **Diag** writes diagnostics.log through **RotatingLog** (2 MB cap, one .old). It keeps **DiagStatus**: a ring of the last 1000 events plus per-area history, where the level is the worst Warn/Error in the last 30 minutes.
- **AdLog** mirrors adblock.log and ie.log into Diag, and AppState.LogCrash mirrors crash.log.
- **Redact** holds the export redaction rules and is pure and unit-tested.
- **DiagnosticsForm** is the window. LeanBrowser.exe --diagnostics [--export] opens only this window without CEF, which is how it was checked under Wine.
- Sources: Program (startup, UI/AppDomain/task exceptions), CefTab (LoadError, renderer termination, per-page ad-block summary, ryd fetch results posted by inject/ryd.js), MainForm (tabs, menus, settings), AutoRefresh, JobAlertService, Total Filters menu, VpnService, IeTab.

## Password manager (0.4.0)
- **VaultCore** (pure, tested): host key (lower case, no www/port), same-host matching, upsert, and a small JSON reader/writer.
- **VaultSession**: locked/unlocked state in memory, sign-out wipe, idle timeout.
- **VaultStore**: passwords.vault = "LBVAULT1" + DPAPI CurrentUser blob, entropy from passwords.key.
- **WinSignIn**: CredUIPromptForWindowsCredentialsW (CREDUIWIN_ENUMERATE_CURRENT_USER), CredUnPackAuthenticationBufferW, LogonUserW, with the no-password / restriction fallback for the current user only.
- **inject/passwords.js**: reports submits (form submit, login-like button click, Enter), draws the key button, fills on request. Messages have kind "pw" and are handled in CefTab, which never acts for private tabs.
- **SaveLoginBar** is an inline bar. **PasswordsForm** is the manager. The toolbar **Sign in** dropdown uses MenuFit like the other menus.
