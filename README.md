# Lean Browser (phase 1 scaffold)

StandingInRed Studios. A small Windows 10 browser on the system Edge WebView2 runtime, with tabs, bookmarks, a per-site
ad-block shield, an IE-mode tab for ActiveX (CCTV), and a VPN profile switcher to come. See ARCHITECTURE.md.

## Build (on this box)
    ./build.sh      # unit tests, then src/LeanBrowser.App/bin/Release/net48/LeanBrowser.exe (+ DLLs, runtimes/)

## Run (Windows 10)
Copy the whole `bin/Release/net48` folder and run `LeanBrowser.exe`. It needs the WebView2 runtime, which Windows 10
normally already has through Edge.

## Phase 1 status
- Toolbar: back, forward, reload, new tab, address/search box, bookmark star, Bookmarks menu, Shield (per-site), IE mode (per-site), VPN (placeholder).
- Tabs: WebView2 tabs, plus IE tabs using the WebBrowser control with IE11 emulation set per exe. Middle-click a tab to close it.
- Ad blocking: wired through WebResourceRequested, but the engine is a placeholder with no lists loaded. adblock-rust comes in phase 2.
- Not run on Windows yet.

Totalmobile-related code stays local: never push this repo.
