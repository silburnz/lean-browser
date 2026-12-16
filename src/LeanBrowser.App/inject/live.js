/* Lean Browser: detects YouTube live streams, premieres and "can't play this video" so the toolbar can offer "Play in player" (mpv).
   Read-only: never clicks or changes the page. Reports only when the state changes. */
(function () {
  if (window.__lbLive) return;
  window.__lbLive = 1;
  if (!/(^|\.)youtube\.com$/.test(location.hostname)) return;
  var last = '';
  function state() {
    var r = null;
    try { var mp = document.getElementById('movie_player'); r = mp && mp.getPlayerResponse ? mp.getPlayerResponse() : null; } catch (e) { }
    if (!r) r = window.ytInitialPlayerResponse || null;
    var vd = (r && r.videoDetails) || {};
    var live = !!vd.isLive || !!vd.isLiveContent && /\/watch/.test(location.pathname) && !!vd.isLive;
    var premiere = !!vd.isUpcoming;
    var cant = false;
    try { var e = document.querySelector('.ytp-error'); cant = !!(e && e.offsetParent !== null) || /can.?t play this video/i.test((document.querySelector('.ytp-error-content-wrap-reason, .ytp-error-content') || {}).textContent || ''); } catch (x) { }
    var watch = location.pathname === '/watch' || /^\/live\//.test(location.pathname);
    return { kind: 'live', watch: watch, live: !!vd.isLive, premiere: premiere, cantPlay: cant, title: (vd.title || document.title || '').slice(0, 150), url: location.href.slice(0, 300) };
  }
  function check() {
    var s = state(); var key = [s.watch, s.live, s.premiere, s.cantPlay, s.url].join('|');
    if (key === last) return; last = key;
    try { if (window.CefSharp && CefSharp.PostMessage) CefSharp.PostMessage(JSON.stringify(s)); } catch (e) { }
  }
  var t = 0;
  function soon() { if (t) return; t = setTimeout(function () { t = 0; check(); }, 800); }
  document.addEventListener('yt-navigate-finish', soon);
  window.addEventListener('popstate', soon);
  // a few checks while the player starts, then only on navigation
  var n = 0, iv = setInterval(function () { check(); if (++n >= 10) clearInterval(iv); }, 1500);
  check();
})();
