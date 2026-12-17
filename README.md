# Lean Browser 0.6.1

StandingInRed Studios. A small Windows 10 browser built on embedded Chromium (CEF through CefSharp, 64-bit from 0.6.0). It includes:

- tabs, bookmarks and private windows
- a per-site ad and tracker Shield using Brave's adblock-rust engine, with scriptlets (blocks YouTube video ads)
- the Auto Refresh, Job Alert and Total Filters features built in
- an IE-mode tab for the Hikvision CCTV plugin
- a whole-PC VPN profile switcher

It contains no Microsoft or Google telemetry code paths: there is no crash reporter, sync, sign-in, Safe Browsing, spell-check downloads, translate or search suggestions.

This repository is **private** on GitHub. The Total edition contains Totalmobile-related code, so keep it private and commit by explicit path only. Never commit NVR addresses, credentials, `release/` output or anything from outside this folder.

## Editions
- **Lean Browser** (standard): no Totalmobile code or scripts at all. Job Alert, Total Filters and the Book Appt diagnostics are compiled out (`-p:Edition=Standard`); Auto Refresh stays as a generic page tool.
- **Lean Browser Total**: everything, including Job Alert and Total Filters (`-p:Edition=Total`, the default).
- Both use the same data folder, `%LOCALAPPDATA%\LeanBrowser`, so settings, bookmarks and saved logins are shared. They install side by side to `%LOCALAPPDATA%\Programs\Lean Browser` and `%LOCALAPPDATA%\Programs\Lean Browser Total`.

## Installers
`installer/build-installers.sh 0.4.0` builds both editions and runs NSIS (`makensis`) to produce `release/installers/LeanBrowser-Setup-0.4.0.exe` and `LeanBrowserTotal-Setup-0.4.0.exe`. They are per-user (no admin), add Start menu shortcuts and an optional desktop shortcut, close a running Lean Browser before an in-place upgrade, offer "Launch now" at the end, and register an uninstaller that asks whether to keep or remove the user data (kept by default). No telemetry and no Microsoft components are added.

## New in 0.6.1: Play in player fix, middle-click fixes, and memory/CPU optimisations
- **Build date/time stamp:** installers, split parts and SHA256SUMS now carry the UK build date and time (`-YYYYMMDD-HHMM`), and the same version + build time shows in the window title, About, Diagnostics header and startup log line.
- **Play in player fixed:** SharpCompress is now referenced via NuGet with its full .NET Framework 4.8 dependencies (`System.Memory`, `System.Buffers`, `System.Numerics.Vectors`, `System.Runtime.CompilerServices.Unsafe`, `ZstdSharp`) and binding redirects in `LeanBrowser.exe.config`, fixing the missing `System.Memory` crash when unpacking mpv. A startup self-check verifies every required assembly and helper file and logs any missing one under Diagnostics > startup.
- **Play in player info bar:** when Play in player is offered, a slim, static, themed bar now appears at the top of the tab (`This video can't play here. [Play in player] [×]`) in addition to the toolbar button. Dismissing it hides the bar for that page while the toolbar button remains available.
- **Middle-click & Ctrl+click on links fixed:** implemented CEF's `IRequestHandler.OnOpenUrlFromTab` so middle-click / Ctrl+click on normal links opens a new background tab next to the current one, Ctrl+Shift+click opens a foreground tab, and Shift+click opens a new window. `inject/links.js` stays as fallback for links whose click the page swallows.
- **Middle-click on tabs & bookmarks:** middle-clicking a tab no longer closes it — it duplicates the tab into a new background tab next to it. Middle-clicking a bookmark (bar or menu) also opens it in a background tab next to the current tab.
- **Memory & CPU optimisations (logged under Diagnostics > perf):**
  - **Idle tab sleeping:** background web tabs idle for 30 minutes (configurable in Menu > Memory & performance: Off / 15 / 30 / 60 min, plus manual "Sleep tab now") are unloaded to free their Chromium renderer process and reload immediately on click. Active, pinned, hidden, Totalmobile, Auto Refresh, audio-playing, IE, private and internal tabs are **never** put to sleep.
  - **Background tab throttling:** unselected tabs notify CEF (`WasHidden`) so Chromium drops their compositor surfaces while keeping audio and host-side Auto Refresh running.
  - **CEF switches:** `BackForwardCache` enabled, disk cache capped at 256 MB, media cache at 128 MB, renderer process cap (default 8, configurable in Menu > Memory & performance), speech/notifications disabled.
  - **Zero-allocation ad-block hot path:** `RustEngine.ShouldBlock` reuses per-engine scratch buffers and pre-encoded resource kinds (0 managed bytes allocated across 20,000 request checks, down from ~120,000 `byte[]` allocations). AdBlock host cache is capped at 64 LRU entries (was 300), and temporary LOH buffers are compacted right after engine build/load.
  - **Lower timer/UI churn:** `MainForm.UpdateLive` only updates toolbar/status labels when text changes, `JobAlertService` skips `Tracker.Tick` when no emergency is active, and one-shot adblock diagnostic timers dispose immediately on fire.

## New in 0.6.0: 64-bit, crashed-tab page, link clicks, Play in player for streams
- **64-bit.** LeanBrowser.exe, Chromium (CEF 158), lbadblock.dll and the bundled Visual C++ runtime are now x64. This is for the YouTube out-of-memory renderer crashes (code -536870904) that left white pages. The installers refuse to run on 32-bit Windows.
- **IE mode runs in a 32-bit helper.** The Hikvision WebComponents plugin is 32-bit, so the IE tab's WebBrowser control (MSHTML) now runs in `LeanBrowser.IeHost.exe` (x86, installed next to LeanBrowser.exe). The IE tab starts it, puts it in Lean Browser's job object (it closes with the browser) and shows its window inside the tab. It talks to the browser over its stdin/stdout. Plugin fullscreen, Esc, F5 and tab shortcuts (Ctrl+T/W/Tab, Ctrl+Shift+T) still work while the camera page has the keyboard. IE11 emulation and Trusted Sites/ActiveX are per user (HKCU), as before. If the helper stops, the tab says so and **Reload** starts it again. All of this is logged under Diagnostics > ie and in ie.log.
- **Crashed tab:** when a page's renderer stops (out of memory, killed, crashed), the tab reloads once by itself. If it crashes again within 2 minutes it shows a themed **This tab crashed** page with the reason and a **Reload** button, instead of a blank white page. Logged under Diagnostics > crash.
- **Link clicks:** middle-click or Ctrl+click on a link opens it in a new **background** tab right next to the current one (several in a row stay in order). Ctrl+Shift+click opens it in the foreground. Links whose click the page itself swallows are caught by a small read-only script. Middle-click on a tab still closes it. Logged under Diagnostics > tabs.
- **Play in player** (mpv + yt-dlp, downloaded on first use and SHA-256 checked) now shows on stream and video pages on Kick, Twitch, YouTube live/premieres, Rumble, Facebook and Instagram live/videos, X/Twitter, TikTok live, Vimeo, Dailymotion, DLive, Trovo, Bilibili, SOOP/AfreecaTV, Odysee, BitChute, Streamable, Reddit videos, Niconico and others, using yt-dlp's extractor list as the guide. It also shows on **any** page whose video or audio fails to decode (MediaError 3/4). Kick's live video is H.264, which this Chromium build can't decode, so mpv is how to watch it. The offer, the click and mpv's result (exit code, how long it ran) are logged under Diagnostics > player.
- **Job Alert (Total):** the phone help now covers ntfy **Instant delivery**, the ntfy battery setting **Unrestricted**, and optionally letting ntfy through Do Not Disturb. **Send test** counts toward the daily allowance, and the counter reads "n/250 sent from Lean today (tests included)". The Job Alert Chrome extension 1.2.3 has the same help text and counter wording (it already counted test sends).
- Build: `installer/build-installers.sh` moves any previous edition folder into `release-archive/<version>/` instead of deleting it.

## New in 0.5.1: per-tab volume and mute
- **Where:** right-click a tab for **Mute tab / Unmute tab** and **Volume... (n%)**, or use Menu > **Volume & mute (this tab)**. The dialog has a 0-100% slider, a percentage box, **Mute this tab** and **Reset to 100%**. Changes apply straight away.
- **Scope:** each tab has its own volume and mute, kept for this session only and never remembered per site. New tabs start at 100%. A duplicated tab, or a tab switched between engines and back, keeps its setting.
- **How it works:**
  - An injected script runs in every http(s) frame, including iframes. For video and audio elements it makes what plays = the page's own volume x the tab volume, and mutes it when the tab is muted. The page still sees and sets its own volume, and doesn't get volumechange events caused by the tab setting.
  - Elements added later are picked up by a MutationObserver.
  - Web Audio: anything connected to the speakers goes through one GainNode per AudioContext that carries the tab volume.
  - Mute also uses CEF's own audio mute (SetAudioMuted), which silences everything the tab plays.
- **Tab icon:** a static speaker on tabs that are playing sound, a speaker with fewer waves when playing below 100%, and a muted speaker when the tab is muted or at 0%. Pinned tabs show a small speaker under the letter. The tab tooltip shows the volume or "Muted". The icon never flashes or pulses.
- **IE mode:** no volume control. The tab menu shows it disabled.
- **Kick and other strict bot-protection sites:** the script isn't injected while the tab is at 100% and unmuted, so the page stays untouched. It is injected the first time you change that tab's volume or mute. Challenge and captcha frames never get it.
- **Diagnostics:** the new **audio** area logs every volume or mute change (with where it came from), when a tab starts or stops playing sound, and when the dialog opens. The diagnostics report and export list each tab's engine, site, volume/mute and whether it is playing. Private tabs are listed without their site.

## New in 0.5.0
- **Tidier header:** one themed tab strip (dark tabs with close buttons in Dark/Ledger, a + button, an overflow list and a Hidden list) replaces the old white tab header and the separate tools row. The order is: tabs, toolbar, bookmarks bar, then the find bar above the page. It looks the same in System, Light, Dark and Ledger.
- **Pinned tabs:** right-click a tab and choose Pin. Pinned tabs are small, always first and come back at start-up. Private tabs can't be pinned.
- **Bookmarks:** folders, a bookmarks bar, and a right-click menu on bookmarks (Open, Open in new tab, Open in private tab, Edit, Copy link, Delete, New folder) and on folders (Open all, Rename, Delete, New folder).
- **Find in page:** Ctrl+F, with a match count, Enter or F3 for the next match, Shift+Enter or Shift+F3 for the previous one, a Match case option, and Esc to close.
- **Reopen closed tabs:** Ctrl+Shift+T, plus a Recently closed list in the menu. Menu > "Restore last session's tabs at startup" is on by default. Private tabs are never saved.
- **Zoom per tab:** Ctrl+scroll, Ctrl +/-/0 and the Zoom menu change the current tab only. New tabs start at Menu > Zoom > "Default page zoom for new tabs" (e.g. 90% or 110%). Zoom isn't remembered per site. The toolbar shows the zoom when it isn't 100%.
- **New tab page** (\`lean://newtab/\`): themed, with a search box and tiles for bookmarks and your most-used sites. It is built locally from your own data; no favicons or thumbnails are fetched.
- **Print / Save as PDF:** Ctrl+P, or Menu > Print / Save page as PDF.
- **Job alerts button (Total):** labelled "Job alerts" (or "Job alerts: n" in red when there are emergencies), themed like the other buttons, and shown only on Totalmobile pages. The same goes for Filters.
- **Totalmobile site address (Total):** \`*.clouddialogs.com\` is built in (e.g. connect-28b.clouddialogs.com). Menu > "Totalmobile site address..." edits the host list. It takes host names only, one per line or comma separated, and \`*.example.com\` also covers example.com. "Also run on this site" still works. The Standard edition contains no Totalmobile code or clouddialogs strings, and a unit test checks the built binaries for this.
- **Sites with strict bot protection (Kick):** kick.com is opened untouched. Lean Browser injects no scriptlets, cosmetic script or helper scripts there and doesn't rewrite its HTML; network ad blocking still applies. Challenge and captcha requests (Cloudflare challenge-platform/Turnstile, Kasada, reCAPTCHA, hCaptcha, Arkose) are never blocked on any site, and nothing is injected into their frames. Pages no longer get a \`window.CefSharp\` object: the bridge has a random name for each run. Brave's Brave-only \`brave-fix\` scriptlet, which patched \`navigator.userAgentData\` on kick.com and about 125 other sites, is no longer loaded. Normal tabs explicitly allow third-party cookies, as Chrome does. \`window.open\` popups, such as sign-in windows, open as real popup windows that keep \`window.opener\`. Diagnostics area **compat** logs what kick.com sees (UA, brands, webdriver, CefSharp global, cookies) and any challenge or failed request (path only).
- **Sign in button fix:** once saved logins are unlocked, the toolbar button shows your Windows name (the display name if Windows has one, otherwise the login name) instead of "Sign in", with the tooltip "Passwords unlocked as <name>. Click to see saved logins or sign out." It goes back to "Sign in" when locked. Every window updates, even if one is closing. The label is also refreshed when the window is activated and when the menu opens. If Windows doesn't verify the sign-in, the status bar says so.
- **Diagnostics:** new areas zoom, find, print, bookmarks and compat.

## Also new in 0.4.0
- **One process group:** CEF helper processes run from `LeanBrowser.exe` itself (no `CefSharp.BrowserSubprocess.exe`), the exe is described as "Lean Browser", and the main process sits in a Windows Job Object that ends every helper when the browser closes. Apps the browser opens (Explorer, Notepad, VPN clients, Edge, mpv) break away from the job and keep running. Diagnostics shows the job status and per-process CPU and memory.
- **Themes:** Menu > Theme: System, Light, Dark or Ledger. Applies live, is remembered, and themes the title bar. Only the browser UI is themed, never web pages.
- **Play in player:** on YouTube live streams, premieres or "can't play this video" pages a "Play in player" button opens the stream in mpv (with yt-dlp, best up to 1080p). The first use downloads portable mpv and yt-dlp from their GitHub releases into `%LOCALAPPDATA%\LeanBrowser\player` and checks their SHA-256 hashes; nothing is downloaded until you click.
- **Lower CPU:** ad-blocking and dislike observers are debounced, the ad-block observer sleeps once a page is idle, the dislikes observer runs only on watch and Shorts pages, and Chromium's own throttling of hidden and background tabs is back on.
- **Totalmobile-only gate (Total edition):** Job Alert and Total Filters inject only on `*.totalmobile-cloud.com`, `*.totalmobile.co.uk` and `*.totalmobile.com`, plus any site you add with "Also run Job Alert and Total Filters on this site". Auto Refresh stays idle until you switch it on for a tab.

## New in 0.4.0: password manager
- **Sign in** button on the toolbar. Saved logins stay locked until you sign in with your Windows account: the Windows credential prompt for the current user, then a check of the password with Windows (LogonUser). If the account has no password, or Windows refuses the password check because of a PIN-only or Microsoft-account setup, a successful Windows prompt for the current user is accepted. Every attempt and outcome is logged, never the credentials. The menu also has **Sign out** and auto-lock after N idle minutes (off by default).
- **Saving:** when a login form is submitted, a bar under the toolbars offers "Save the login for <site>?" with Save, Never for this site, and Not now. If the vault is locked, Save asks you to sign in first. Nothing is saved without clicking Save.
- **Filling:** a small key button sits in the password field. Clicking it lists the saved logins for that site; picking one fills username and password. It never submits the form and never clicks any button.
- **Saved logins...** manager (only while signed in): view, edit, add and delete. "Show password" asks for the Windows sign-in again.
- **Storage:** %LOCALAPPDATA%\LeanBrowser\passwords.vault, encrypted with Windows DPAPI for your Windows user plus an extra random key (passwords.key). It is decrypted only after sign-in and kept in memory only while signed in.
- **Limits:** private tabs never save or fill. The IE tab never gets the password script, so the Hikvision login is never filled or offered automatically. You can add it by hand in Saved logins if you want. On Totalmobile only the login is filled.
- Diagnostics log sign-in attempts and outcomes, and saves and fills by site only, never usernames or passwords. The diagnostics export never includes the vault or its key.

## New in 0.3.2: app-wide diagnostics
- **One log for everything:** %LOCALAPPDATA%\LeanBrowser\diagnostics.log. Lines are timestamped and tagged by area: startup, tabs, navigation, adblock, dislikes, autorefresh, jobalert, filters, vpn, menus, settings, ie, crash. The file is capped at 2 MB and rotates to diagnostics.log.old. adblock.log, ie.log and crash.log are unchanged, and their lines are also copied into diagnostics.log.
- **☰ Menu > Diagnostics...** opens the Diagnostics window. It shows each feature's status (OK, Warning or Error, meaning the worst warning or error in the last 30 minutes) with its last event, plus a scrollable list of recent events that can be filtered by area. Buttons: Open log folder, Export diagnostics, Copy summary. The window resizes and nothing is clipped.
- **Export diagnostics** writes LeanBrowser-diagnostics-<date>-<time>.zip to the Desktop. It contains the logs, a status summary, settings with secrets removed, and version info. Personal data is redacted with the same rules as Auto Refresh's diagnostics (order numbers, postcodes, emails, phones, long numbers), plus URL queries, URL credentials and the Windows user name. Cookies, passwords, history, bookmarks and CCTV/NVR credentials are never included.
- **No telemetry:** diagnostics stay on this PC and nothing is sent anywhere.

## New in 0.3.1
- **YouTube ads, document-start injection that doesn't depend on DevTools.** For HTML pages with scriptlets (YouTube included), the app now rewrites the page as it streams in. Lean Browser puts its ad-block script just before the page's first script tag and reuses that tag's CSP nonce. The scriptlets (json-prune etc.) are then in place before YouTube's inline player data runs. The DevTools new-document hook (now with Page.enable) and the OnContextCreated fallback are still there. Whichever copy runs first wins, and the others do nothing.
- **Shield menu diagnostics:** engine, rule lines, lists loaded, resources, and for this page: requests blocked, scriptlets injected and how (html / devtools / context), hide and procedural rules, the HTML-injection and DevTools outcomes, any scriptlet error, and whether YouTube's player response still has ad data. There's also "Open adblock.log". The log is at `%LOCALAPPDATA%\LeanBrowser\adblock.log`. It records DLL load (with the Win32 error code), each list download, the engine build, and the injection events per page.
- **Failed list fixed:** `brave-lists/brave-unbreak.txt` is legitimately a 24-byte header, and the old size check rejected it. Now only HTML error pages are rejected (26/26 lists).
- **YouTube dislikes** (Return YouTube Dislike public API, read-only) are shown next to the dislike button on watch pages and Shorts. They work in private tabs and follow SPA navigation. Toggle: ☰ Menu > "Show YouTube dislikes" (on by default). The code is in `inject/ryd.js` (standalone, for the Android build).
- **Tab strip:** each tab has a × close button and there's a + button after the last tab. Middle-click closes a tab. Ctrl+T, Ctrl+W, Ctrl+Tab and Ctrl+Shift+Tab work. Tabs shrink as more open, and past that the strip scrolls. Nothing flashes: a tab only repaints when its own label changes.
- **Right-click a tab** for Reload, Duplicate, Hide tab, Switch to IE mode / Switch to normal mode (the same URL in the other engine), Close tab and Close other tabs.
- **Hidden tabs (n)** button (left of Bookmarks): it lists hidden tabs (title, URL, IE marked) so you can restore them one at a time, or use Show all. The button is greyed when nothing is hidden. Hidden tabs keep running: the browser moves to an off-screen holder, so Auto Refresh, Job Alert and a CCTV feed carry on. Hidden state is saved with session restore.
- **Menus stay inside the window.** Toolbar dropdowns, cascading submenus and right-click menus pick their direction (below/above, left/right) from the space left inside the window. Very long menus are capped and scroll. The page right-click menu is now a Lean Browser menu, so it follows the same rule.
- **IE tab:** the label now follows the page title/URL (it's also polled once a second, because MSHTML doesn't always raise the title event). YouTube and other big public sites can never open in the IE tab. An old saved IE rule for them is removed at startup, and links from the IE tab to them open in a normal tab. "Open this site in IE mode" on such a page asks for the camera address instead of converting the tab.
- **IE plugin fullscreen:** when the Hikvision plugin goes fullscreen (double-click a camera), the window goes immersive: toolbars hidden, tab headers off-screen, window covers the monitor. The plugin's fullscreen window and its video child are then stretched to fill. Esc or double-click restores. Window classes, sizes and DPI are logged to `%LOCALAPPDATA%\LeanBrowser\ie.log`.
- **New icon:** red shield with a white L (`assets/icon/`: SVG sources, PNGs 16–256, multi-size .ico with hand-tuned 16/20/24 px). It's used for the exe, the window/taskbar/Alt+Tab and the Job Alert tray icon.

## Run (Windows 10)
1. Put all the parts `LeanBrowser-0.3.1.7z.001`–`.005` (each 23,000,000 bytes or less) in one folder and open `.001` with 7-Zip, which joins them. Extract anywhere, for example `C:\Apps\LeanBrowser`, and keep every file together.
   - **Updating from 0.3.0:** extract `LeanBrowser-0.3.1-update.7z` over your 0.3.0 folder and say yes to overwriting. It holds the 2 changed files: `LeanBrowser.exe` and `LeanBrowser.Core.dll`.
   - **Updating from 0.2.0:** extract the 0.3.0 update first, then the 0.3.1 one (or use the full parts). extract `LeanBrowser-0.3.0-update.7z` over your 0.2.0 folder and say yes to overwriting. It holds the 4 changed or new files: `LeanBrowser.exe`, `LeanBrowser.Core.dll`, `lbadblock.dll` and `adblock-resources.json`.
2. Run `LeanBrowser.exe`.
   - It needs .NET Framework 4.8, which Windows 10 already has from version 1903 onwards.
   - The Visual C++ runtime DLLs it needs are included in the folder.
3. Your data lives in `%LOCALAPPDATA%\LeanBrowser`: settings, bookmarks, history, the CEF profile and the filter-list cache. Use Menu > Open data folder to get there.

The unzipped size is about 310 MB. Most of that is Chromium itself: libcef.dll is 259 MB.

**Updates:** there are no automatic security updates. To update, rebuild with a newer CefSharp package.

**Video codecs:** stock CEF has no proprietary codecs.
- H.264 and AAC video does **not** play. That covers some news sites, some MP4 files and Twitch.
- VP8/VP9/AV1 with Opus/Vorbis plays, and that includes YouTube.

## Build (on the Linux box)
    ./build.sh      # adblock-rust DLL (x86_64-pc-windows-gnu) + Linux test build, resources, unit tests, app, release + 7z parts + update archive
    # output: src/LeanBrowser.App/bin/Release/net48/win-x64/ (with the 32-bit LeanBrowser.IeHost.exe) and release/
    node tests/bundle-e2e.mjs <bundle.js>                          # Totalmobile features in headless Chrome
    node tests/adblock-e2e.mjs <lbadblock-cli> <lists> <resources> # Brave-engine fixtures (YouTube + generic)
    node tests/youtube-verify.mjs <lbadblock-cli> <lists> <resources> <watch url> [--off]  # live YouTube, with/without blocker
Needs rustup (target x86_64-pc-windows-gnu), gcc-mingw-w64-x86-64, p7zip-full, node and the .NET SDK. `native/lbadblock` is the Rust wrapper; `native/gen-resources.mjs` builds the scriptlet resources from uBlock Origin + brave/adblock-resources.

## Features
### Toolbar and tabs
- **Navigation:** Back, Forward, Reload, New tab, Close tab, and an address/search box with history autocomplete.
- **Search engine picker:** Google, Bing, DuckDuckGo, Brave, Startpage, Ecosia, Yahoo or Qwant.
  - The picker also has an **Images mode** that sends searches to that engine's image search.
  - Your choice is remembered.
  - No suggestion requests are ever sent.
- **Bookmarks:** the ☆ star button, Ctrl+D, and a Bookmarks menu.
- **Shield:** the button turns blocking on or off per site, and shows a blocked count.
- **Feature buttons:** Auto refresh (shows a countdown), Alerts (steady red when an emergency is active), Filters, IE mode (CCTV) and VPN.
- **Keyboard shortcuts:**
  - Ctrl+T new tab, Ctrl+W close tab
  - Ctrl+N new window, Ctrl+Shift+N new private window
  - Ctrl+L or F6 to focus the address box, F5 reload
  - Alt+Left back, Alt+Right forward
  - Ctrl+Tab next tab
  - Middle-click a tab to close it
- **Popups:** only popups from a click or other user gesture open, and they open as tabs. Everything else is dropped.
- **Session restore:** the normal tabs of the last normal window come back on the next start.

### Private windows and tabs
- Private tabs share one in-memory Chromium profile (a RequestContext with no cache path). It is destroyed when the last private tab closes.
- They keep no history, no autocomplete entries and no session restore.
- They have a steady purple style: purple tabs marked 🕶, and a dark purple toolbar in private windows.
- Bookmarking still works. Ad blocking applies as normal.
- **No private IE tabs.** The IE tab uses Windows' MSHTML, which shares the normal Windows (WinINet) cookie and cache store. It can't be made private, so IE mode is disabled in private windows and tabs.

### Image search
- **Images mode** in the search engine picker sends searches to that engine's image search.
- **Right-click an image** and choose "Search this image with" Google Lens, Bing Visual Search, Yandex or TinEye. This passes the image's **URL** to the engine.
  - It works for images at public http(s) addresses.
  - It doesn't work for data:, blob:, file:// or LAN/localhost images, because the search engine can't fetch them. For those, Lean Browser explains why. Use "Save image as..." from the same menu, then upload the file on the engine's page.

### Auto Refresh (from the Auto Refresh extension)
- Timer presets run from 5 s to 15 min, with optional jitter. Settings are saved per site.
- **On Totalmobile:**
  - The default is to click the page's own **Search** button, even when the window isn't focused, so the current filters are kept.
  - Use **Pick** to choose a different button. Picking Book/Allocate/Release or other risky controls is refused.
  - A full page reload is an optional fallback, off by default.
- **Elsewhere:** the default is a full reload.
- **Skips:** the refresh is skipped while you're typing in a field. If the button can't be found, the countdown shows "!".
- **Book Appt** can open in a new window, so the orders list is never left.
- **Safety:** Book, Allocate, Release, Save Order and the other refused controls are **never clicked**. This is checked in the page script and again in C#.

### Job Alert (from the Job Alert extension)
- Lean Browser scans the Totalmobile orders table for emergency jobs whose Status is **New**.
- **When it finds one:**
  - It draws a steady red outline round the row. Nothing flashes or pulses.
  - It beeps: once for a new emergency, then every N seconds. You can set the volume, mute it or snooze it.
  - It shows a Windows desktop notification.
  - It can send an optional **ntfy** phone push: one for the first alert, then reminders every N minutes.
- **ntfy usage:** ntfy.sh's free limit is 250 messages a day. The counter shows X/250, and reminders stop at 240.
- **Settings:** in the Alerts window. They include mark done/undo, the status and URL filters, the ntfy topic (Generate and Copy buttons) and a Send test button.

### Total Filters (from the Total Filters extension)
- The Filters button lists the built-in presets, starting with Responsive Electrical Work and MVHR Servicing, plus your own saved presets.
- Picking one fills in Totalmobile's Filter dialog and presses its Apply button. It never presses anything else.

### Ad and tracker blocking (Shield), new in 0.3.0
- **Engine:** Brave's own blocking engine, **adblock-rust 0.13.7**, built as a Windows DLL (`lbadblock.dll`; 32-bit up to 0.5.1, 64-bit from 0.6.0) with a small C wrapper.
  - The C# engine from 0.2.0 is kept only as a fallback in case the DLL won't load. The Shield menu then says "FALLBACK engine".
- **Lists:** Brave's default list set, taken from Brave's own list catalog (Dec 2026). The Android- and iOS-only lists are left out.
  - **Brave Default Adblock Filters:**
    - uBlock Origin filters, plus its yearly 2020–2026 lists, general, badware, resource-abuse, unbreak, quick-fixes and link-shorteners
    - EasyList
    - URLhaus
    - Brave unbreak, specific, social and sugarcoat
  - **Brave Default Privacy Filters:** EasyPrivacy and uBO privacy.
  - **Brave First Party Filters.**
  - **Peter Lowe's list.**
  - That's 26 lists and about 180,000 rules. They refresh every 24 h; use Shield > Update filter lists now to refresh straight away.
  - The built engine is cached in `%LOCALAPPDATA%\LeanBrowser\lists\brave-engine.dat` (about 9 MB), so later starts don't have to re-read the lists.
- **Scriptlets:** `adblock-resources.json` ships next to the exe.
  - It holds uBlock Origin's scriptlets and redirect resources (154 scriptlets and 51 redirects) plus Brave's own 54 resources.
  - So rules like `##+js(json-prune …)`, `set-constant`, `trusted-replace-xhr-response` and `adjust-setTimeout` run as in Brave and uBO.
  - All lists get Brave's default-list trust level, so uBO's `trusted-*` scriptlets work.
- **How it works in each tab:**
  - **Network:** every request is checked. Blocked requests are cancelled, and `$redirect` rules serve the neutered stub instead (for example the gpt.js stub, so pages that call googletag don't break). `$removeparam` strips tracking parameters.
  - **Document start:** before a page's own scripts run, the scriptlets for that site are injected through Chromium's DevTools "run on every new document" hook. This is what strips YouTube's pre-roll and mid-roll ad schedule (`adPlacements`, `playerAds`) out of the player data, both in the page and in the in-page `/youtubei/v1/player` fetch/XHR responses.
  - **Cosmetic filtering:** site rules plus generic class/id rules are looked up as elements appear, the same way Brave does it. Procedural rules (`:has-text`, `:upward`, `:matches-css`, `:remove()` and so on) are also applied. Nothing flashes or animates.
  - **Cross-site iframes:** the document-start hook doesn't reach them, so they get the same script slightly later, as each frame's JavaScript context is created.
- **Shield off** for a site removes that tab's scripts, then reloads the page with no network or cosmetic blocking. **Private tabs** are blocked the same way. **The IE tab** never gets any of this.
- **Limits:**
  - YouTube changes how it delivers ads often, and the uBO/Brave lists usually catch up within hours to days. Lists refresh every 24 h, but `adblock-resources.json` (the scriptlet code) only updates when the app is rebuilt.
  - Brave itself sometimes lags uBO on YouTube.
  - Feed and search ads weren't served to the test machine at all, so they're tested only against fixture pages.

### IE mode for the Hikvision CCTV viewer
The IE tab is deliberately bare: an x86 MSHTML WebBrowser control in IE11 mode, hosted from 0.6.0 in the 32-bit helper LeanBrowser.IeHost.exe and shown inside the tab (FEATURE_BROWSER_EMULATION = 11001 for LeanBrowser.IeHost.exe and LeanBrowser.exe, in HKCU). None of the normal-tab features run in it: no ad blocking, Auto Refresh, Job Alert, Filters, private mode or search.

**One-time setup:**
1. Open the NVR or camera address in a normal tab.
2. Choose **IE mode (CCTV) > Open this site in IE mode (and remember it)**. From now on that site always opens in an IE tab.
3. Choose **IE mode (CCTV) > Set up Trusted Sites + ActiveX for this site**. This does two things, both in HKCU only, so no admin rights are needed:
   - It adds the address to Trusted Sites (an IP range for an IP address, or a domain entry for a name).
   - It allows signed and unsigned ActiveX and plug-ins in the **Trusted Sites zone only**. The Internet zone is untouched.
4. Install the plugin:
   - The Hikvision login page offers **WebComponents.exe** ("Please click here to download and install the plug-in").
   - Close Lean Browser, run the installer, then reopen.
   - When IE asks to allow the add-on, choose Allow. Only one plugin update per PC is needed.
5. Log in and open Live View.
   - If the picture stays black, go to **Configuration > Local**, enter the camera's encryption/verification key if it asks, and save.
   - Make sure the protocol is TCP.

**If the plugin still won't load:** use **IE mode (CCTV) > Open in Edge (IE mode fallback)**.
- This opens the address in Microsoft Edge with instructions to choose "Reload in Internet Explorer mode".
- Edge needs "Allow sites to be reloaded in Internet Explorer mode" switched on in edge://settings/defaultBrowser.
- Edge is Microsoft software and has its own diagnostics. This is a fallback only.

**Plugin-free option:** newer Hikvision NVRs and cameras (for example I-series firmware 4.1.50+) can show live view without the IE plugin, or with Hikvision's **LocalServiceComponents** plugin for modern browsers. If your NVR has that firmware, a normal Lean Browser tab may work, so try that before IE mode.

### VPN switcher (whole PC)
VPN > Manage VPN profiles... lets you save profiles, for example "Nord UK" or "Mullvad Sweden". Pick one to switch the whole PC to it, or use VPN > Disconnect. Lean Browser detects which clients are installed. It hands off to each provider's official tools and never routes traffic itself.

| Provider | What Lean Browser does |
|---|---|
| NordVPN | Full: official `nordvpn.exe -c -g "Country"` / `-c -n "server"` / `-d` |
| ExpressVPN | Full: `expressvpnctl connect "Location"` / `smart` / `disconnect` (app 12.69+, runs elevated, so expect a UAC prompt) |
| Surfshark | Partial: no Windows CLI. Launches the app, or activates a WireGuard/OpenVPN config you downloaded from Surfshark |
| Proton VPN | Partial: no Windows CLI. Launches the app, or activates a WireGuard/OpenVPN config |
| CyberGhost | Partial: no Windows CLI. Launches the app, or activates an OpenVPN/WireGuard config |
| Private Internet Access | Full: `piactl set region` / `connect` / `disconnect` (`piactl background enable` lets it work with the app closed) |
| Mullvad | Full: `mullvad relay set location` / `connect` / `disconnect` |
| IPVanish | Partial: no Windows CLI. Launches the app, or activates an OpenVPN/WireGuard config |
| Windscribe | Full: `windscribe-cli connect [location]` / `disconnect` |
| Hotspot Shield | App only: no CLI and no config export. Launches the app |
| WireGuard (any provider) | `wireguard.exe /installtunnelservice <conf>` / `/uninstalltunnelservice <name>` (elevated) |
| OpenVPN GUI (any provider) | `openvpn-gui.exe --command connect|disconnect <config>` |

None of the providers publishes user numbers, so this "top 10" is the usual consumer list rather than a measured ranking.

## What has not been tested
- **0.6.1 on real Windows:** Play in player assembly loading, binding redirects, GitHub download, SHA-256 verification and real mpv `.7z` extraction were verified end-to-end on .NET Framework 4.8 under Wine, and the 278 unit tests (including zero-alloc adblock and tab-sleep safety) passed. What has **not** run inside a real Windows CEF window yet: live middle-click / Ctrl+click via `OnOpenUrlFromTab`, the `PlayerBar` visual layout on Windows, launching `mpv.exe` to play a real stream, and real-world RAM savings from idle tab sleeping and CEF switches.
- **0.6.0 has not run on real Windows.** The 64-bit CEF window can't run under Wine on the build box (nor could the 32-bit one), so 64-bit Chromium, the crashed-tab page, background link tabs and Play in player on Kick/Twitch etc. were checked with unit tests, page-script tests in Playwright Chromium (link fallback and decode-error detection) and a clean build only. The 32-bit IE helper **was** run under Wine (win32 prefix, .NET 4.8, Wine Gecko) from a small 32-bit test harness standing in for the browser: it started, its window was embedded and resized inside the harness's panel, local pages loaded with title/URL/back state reported, a YouTube link was refused and handed back, a killed helper was detected and Reload restarted it, and closing the tab closed it. **The IE tab with the real Hikvision plugin, plugin fullscreen and keyboard focus across the two processes can only be verified by Neil on Windows.** If it doesn't work, Diagnostics > ie and ie.log will show where it stopped.
- 0.5.0: the full CEF window can't run under Wine on the build box (it exits right after the first tab opens, and so does 0.4.0), so these were checked only with unit tests and a \`--ui-preview\` layout run under Wine: per-tab zoom, Ctrl+scroll, find, print/PDF, the new tab page, keyboard shortcuts, pinned tabs, session restore and the kick.com fixes. None of them has run in a real Windows CEF window yet.
- **0.3.1 on the box:** LeanBrowser.exe was run under Wine 10 (.NET 4.8 installed with winetricks). The app starts, loads lbadblock.dll, downloads all 26 lists, builds the Brave engine (185,177 rules), shows the new tab strip and icon, restores IE tabs and hidden tabs, and the tab right-click menu opens inside the window. But **Chromium itself can't run under Wine here.** CEF 158 stops the process with a breakpoint as soon as the first browser is created, right after Wine reports an unsupported token-information call. So no YouTube page could be shown inside the real app on the box. Toolbar dropdowns also don't appear under Wine, even in 0.3.0, so that's a Wine issue. What did run against live YouTube in Chrome: the C# HtmlInjector over the real watch page (placed before the first script with YouTube's nonce, and ran under YouTube's real CSP); the engine harness (12 samples, no ad placements, no ad UI, no nag); and ryd.js (522.9k on the watch page, 23.3k on a Short, matching the API).
- **0.3.0 has not run on real Windows.** 0.2.0 ran on Neil's PC; that's how the YouTube ads were found. The new parts haven't run inside the real app on Windows: loading lbadblock.dll from LeanBrowser.exe, the DevTools document-start hook in CefSharp, and the generic-hiding messages. What was tested on the box:
  - the same 32-bit lbadblock.dll under Wine (32-bit), covering every export, cache save/load and a speed check
  - the C# P/Invoke layer against the Linux build of the same Rust code
  - the full blocking path (same Rust wrapper, lists, resources and injected script) in headless Google Chrome on live YouTube and on fixture pages
- **Totalmobile:** never tested on the live site. Auto Refresh, Job Alert and Total Filters were tested in headless Chromium against the extensions' mock pages, through the same injected bundle the app uses.
- **Hikvision:** the IE tab, Trusted Sites/ActiveX setup and Edge fallback have not touched a real NVR or the WebComponents plugin.
- **Network traffic:** "zero background traffic" is configured (flags and preferences) but hasn't been checked with a packet capture on Windows.
- **Untested commands:** the VPN CLIs, ntfy pushes and desktop notifications have not been run.
