# Lean Browser 0.2.0

StandingInRed Studios. A small Windows 10 browser built on embedded Chromium (CEF through CefSharp, 32-bit). It includes:

- tabs, bookmarks and private windows
- a per-site ad and tracker Shield
- the Auto Refresh, Job Alert and Total Filters features built in
- an IE-mode tab for the Hikvision CCTV plugin
- a whole-PC VPN profile switcher

It contains no Microsoft or Google telemetry code paths: there is no crash reporter, sync, sign-in, Safe Browsing, spell-check downloads, translate or search suggestions.

**Keep this repo local.** It contains Totalmobile-related code: never push it, and commit by explicit path only.

## Run (Windows 10)
1. Unzip `LeanBrowser-0.2.0.zip` anywhere, for example `C:\Apps\LeanBrowser`. Keep every file together.
2. Run `LeanBrowser.exe`.
   - It needs .NET Framework 4.8, which Windows 10 already has from version 1903 onwards.
   - The Visual C++ runtime DLLs it needs are included in the folder.
3. Your data lives in `%LOCALAPPDATA%\LeanBrowser`: settings, bookmarks, history, the CEF profile and the filter-list cache. Use Menu > Open data folder to get there.

The unzipped size is about 300 MB. Most of that is Chromium itself: libcef.dll is 259 MB.

**Updates:** there are no automatic security updates. To update, rebuild with a newer CefSharp package.

**Video codecs:** stock CEF has no proprietary codecs.
- H.264 and AAC video does **not** play. That covers some news sites, some MP4 files and Twitch.
- VP8/VP9/AV1 with Opus/Vorbis plays, and that includes YouTube.

## Build (on the Linux box)
    ./build.sh                     # unit tests + Release build
    # output: src/LeanBrowser.App/bin/Release/net48/win-x86/
    node tests/bundle-e2e.mjs <bundle.js>   # JS end-to-end tests in headless Chromium (see tests/)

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

### Ad and tracker blocking (Shield)
- **Engine:** Lean Browser's own engine, written in C#, reading uBlock Origin/Adblock Plus list syntax.
- **Lists:** EasyList, EasyPrivacy, five uBlock Origin lists (filters, privacy, badware, quick-fixes, unbreak), Peter Lowe's list and URLhaus.
  - They download once every 24 h. Use Shield > Update filter lists now to update straight away.
  - About 345,000 network rules and 27,000 cosmetic rules load in 1 to 2 s.
- **Supported syntax:** `||host^`, anchors, wildcards, regex rules, `@@` exceptions, `$important`, `$third-party`, `$domain=`, resource types, `$document` allowlists, and element hiding (`##`, `#@#`, `$generichide`).
- **Not supported:** scriptlets (`##+js`), procedural cosmetic filters, `$removeparam` and `$csp`. Rules that use them are skipped.
  - This makes the Shield weaker than uBlock Origin or Brave on sites that fight blockers, such as YouTube video ads.
- **Shield off:** turning the Shield off for a site allowlists that site completely.

### IE mode for the Hikvision CCTV viewer
The IE tab is deliberately bare: an x86 MSHTML WebBrowser control in IE11 mode (FEATURE_BROWSER_EMULATION = 11001 for LeanBrowser.exe, in HKCU). None of the normal-tab features run in it: no ad blocking, Auto Refresh, Job Alert, Filters, private mode or search.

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
- **Nothing has run on real Windows yet.** This box is Linux. The app compiles as x86 .NET Framework 4.8 against CefSharp 158, and the shipped DLLs were checked, but the WinForms layout, start-up and CEF itself haven't been exercised.
- **Totalmobile:** never tested on the live site. Auto Refresh, Job Alert and Total Filters were tested in headless Chromium against the extensions' mock pages, through the same injected bundle the app uses.
- **Hikvision:** the IE tab, Trusted Sites/ActiveX setup and Edge fallback have not touched a real NVR or the WebComponents plugin.
- **Network traffic:** "zero background traffic" is configured (flags and preferences) but hasn't been checked with a packet capture on Windows.
- **Untested commands:** the VPN CLIs, ntfy pushes and desktop notifications have not been run.
