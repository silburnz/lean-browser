/* Lean Browser: YouTube dislike counts (read-only), using the public Return YouTube Dislike API
   (https://returnyoutubedislikeapi.com, returnyoutubedislike.com). Standalone: no Lean Browser globals needed, so the Android
   build can inject the same file. Optional hooks: window.__lbRydFetch(url) -> Promise<json> to fetch through the host app.
   Never votes, never clicks anything, no animation. Works on watch pages and Shorts, follows YouTube's in-page navigation.
   Stop with window.__lbRydStop(). */
(function () {
  if (window.__lbRyd) return;
  window.__lbRyd = 1;
  if (!/(^|\.)youtube\.com$/.test(location.hostname)) return;
  var API = 'https://returnyoutubedislikeapi.com/votes?videoId=';
  var cache = Object.create(null), pending = Object.create(null), fails = 0, nextTry = 0, timer = 0;
  var fmt;
  try { fmt = new Intl.NumberFormat(document.documentElement.lang || undefined, { notation: 'compact', maximumFractionDigits: 1 }); }
  catch (e) { fmt = { format: function (n) { return String(n); } }; }
  var TIP = 'Dislikes (estimate) from Return YouTube Dislike';

  // Optional diagnostics: tell the host app (Lean Browser desktop) how each fetch went. No-op elsewhere.
  function tell(id, ok, dislikes, error) {
    try { if (window.CefSharp && CefSharp.PostMessage) CefSharp.PostMessage(JSON.stringify({ kind: 'ryd', id: id, ok: ok, dislikes: dislikes, error: error })); } catch (e) { }
  }
  function videoId() {
    var m = /^\/shorts\/([A-Za-z0-9_-]{6,})/.exec(location.pathname);
    if (m) return { id: m[1], shorts: true };
    if (location.pathname === '/watch') { var v = new URLSearchParams(location.search).get('v'); if (v) return { id: v, shorts: false }; }
    return null;
  }
  function getJson(url) {
    if (typeof window.__lbRydFetch === 'function') return Promise.resolve(window.__lbRydFetch(url));
    return fetch(url, { credentials: 'omit' }).then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); });
  }
  function load(id) {
    if (cache[id] !== undefined || pending[id] || Date.now() < nextTry) return;
    pending[id] = 1;
    getJson(API + encodeURIComponent(id)).then(function (j) {
      delete pending[id]; fails = 0;
      if (j && typeof j.dislikes === 'number') { cache[id] = j.dislikes; apply(); tell(id, true, j.dislikes, ''); }
      else tell(id, false, '', 'unexpected answer from the API');
    }, function (err) {
      delete pending[id]; fails++;
      tell(id, false, '', String(err && err.message || err || 'failed'));
      nextTry = Date.now() + Math.min(60000, 2000 * fails); // back off; the API rate-limits
    });
  }

  function watchButton() {
    var root = document.querySelector('ytd-watch-metadata') || document;
    return root.querySelector('segmented-like-dislike-button-view-model dislike-button-view-model button, dislike-button-view-model button, #segmented-dislike-button button, ytd-toggle-button-renderer#dislike-button button');
  }
  function shortsButton() {
    var reel = document.querySelector('ytd-reel-video-renderer[is-active]') || document.querySelector('ytd-shorts');
    if (!reel) return null;
    return reel.querySelector('dislike-button-view-model, #dislike-button');
  }

  function setWatch(btn, text) {
    var span = btn.querySelector('.lb-ryd');
    if (!span) {
      span = document.createElement('div');
      span.className = 'yt-spec-button-shape-next__button-text-content lb-ryd';
      span.style.marginLeft = '6px';
      btn.appendChild(span);
      if (btn.classList.contains('yt-spec-button-shape-next--icon-button')) {
        btn.classList.remove('yt-spec-button-shape-next--icon-button');
        btn.classList.add('yt-spec-button-shape-next--icon-leading', 'lb-ryd-btn');
      }
      btn.title = TIP;
    }
    if (span.textContent !== text) span.textContent = text;
  }
  function setShorts(host, text) {
    var label = host.querySelector('.yt-spec-button-shape-with-label__label span, .yt-spec-button-shape-with-label__label, #text');
    if (!label) return;
    if (!label.hasAttribute('data-lb-ryd-orig')) label.setAttribute('data-lb-ryd-orig', label.textContent);
    if (label.textContent !== text) label.textContent = text;
    host.title = TIP;
  }

  function apply() {
    var v = videoId(); if (!v) return;
    var n = cache[v.id];
    if (n === undefined) { load(v.id); return; }
    var text = fmt.format(n);
    if (v.shorts) { var h = shortsButton(); if (h) setShorts(h, text); }
    else { var b = watchButton(); if (b) setWatch(b, text); }
  }

  // No polling: re-apply only when the page changes (debounced), and only on watch/Shorts pages.
  var moTimer = 0;
  function schedule() { if (moTimer) return; moTimer = setTimeout(function () { moTimer = 0; if (videoId()) apply(); }, 400); }
  var rmo = null;
  function scope() { // observe only while on a watch or Shorts page
    try {
      if (videoId()) { if (!rmo) { rmo = new MutationObserver(schedule); rmo.observe(document.documentElement, { childList: true, subtree: true }); } }
      else if (rmo) { rmo.disconnect(); rmo = null; }
    } catch (e) { }
  }
  document.addEventListener('yt-navigate-finish', function () { scope(); setTimeout(apply, 300); });
  scope();
  document.addEventListener('yt-navigate-finish', function () { setTimeout(apply, 300); });
  apply();

  window.__lbRydStop = function () {
    clearInterval(timer);
    document.querySelectorAll('.lb-ryd').forEach(function (s) { s.remove(); });
    document.querySelectorAll('.lb-ryd-btn').forEach(function (b) { b.classList.remove('yt-spec-button-shape-next--icon-leading', 'lb-ryd-btn'); b.classList.add('yt-spec-button-shape-next--icon-button'); });
    document.querySelectorAll('[data-lb-ryd-orig]').forEach(function (l) { l.textContent = l.getAttribute('data-lb-ryd-orig'); l.removeAttribute('data-lb-ryd-orig'); });
    window.__lbRyd = 0;
  };
})();
