/* Lean Browser: per-tab volume and mute (0.5.1, both editions; StandingInRed Studios). Ported from Lean Browser for Android 0.2.1.
   __LB_AUDIO__ is {v: 0..1 tab volume, m: tab muted}. Runs in every frame. <audio>/<video>: the page still sees and sets
   its own volume/muted; what plays is page volume x tab volume (muted when the tab is muted). Web Audio: anything the page
   connects to the speakers goes through one GainNode per AudioContext that carries the tab volume.
   It also tells the browser when this frame is playing sound (for the speaker icon on the tab). Nothing is sent anywhere else. */
(function () {
  if (window.__lbAudio) { try { window.__lbAudio.set(__LB_AUDIO__); } catch (e) { } return; }
  var C = __LB_AUDIO__;
  var tabV = typeof C.v === 'number' ? Math.max(0, Math.min(1, C.v)) : 1, tabM = !!C.m;
  var P = HTMLMediaElement.prototype;
  var vd = Object.getOwnPropertyDescriptor(P, 'volume'), md = Object.getOwnPropertyDescriptor(P, 'muted');
  var want = new WeakMap();
  var ours = new WeakMap();
  function st(el) { var s = want.get(el); if (!s) { s = { v: vd ? vd.get.call(el) : 1, m: md ? md.get.call(el) : false }; want.set(el, s); } return s; }
  function apply(el, mine) {
    if (!vd || !md) return;
    var s = st(el), v = Math.max(0, Math.min(1, s.v * tabV)), m = s.m || tabM;
    try {
      var n = (vd.get.call(el) !== v ? 1 : 0) + (md.get.call(el) !== m ? 1 : 0);
      vd.set.call(el, v); md.set.call(el, m);
      if (mine && n) ours.set(el, (ours.get(el) || 0) + n);
    } catch (e) { }
  }
  if (vd && md) {
    Object.defineProperty(P, 'volume', { configurable: true, enumerable: vd.enumerable,
      get: function () { return st(this).v; },
      set: function (x) { var n = Number(x); if (!(n >= 0 && n <= 1)) return vd.set.call(this, x); st(this).v = n; apply(this); } });
    Object.defineProperty(P, 'muted', { configurable: true, enumerable: md.enumerable,
      get: function () { return st(this).m; },
      set: function (x) { st(this).m = !!x; apply(this); } });
    var play = P.play;
    P.play = function () { try { apply(this, true); } catch (e) { } return play.apply(this, arguments); };
    document.addEventListener('volumechange', function (e) { var el = e.target, n = el && ours.get(el); if (n) { ours.set(el, n - 1); e.stopImmediatePropagation(); } }, true);
    ['loadstart', 'play', 'playing'].forEach(function (t) { document.addEventListener(t, function (e) { var el = e.target; if (el && el instanceof HTMLMediaElement) apply(el, true); }, true); });
  }
  var gains = [];
  var AN = window.AudioNode && AudioNode.prototype, ADN = window.AudioDestinationNode;
  var realConnect = AN && AN.connect, realDisconnect = AN && AN.disconnect;
  function gainFor(dest) {
    var ctx = dest.context;
    for (var i = 0; i < gains.length; i++) if (gains[i].ctx === ctx) return gains[i].g;
    var g = null;
    try { g = ctx.createGain(); g.gain.value = tabM ? 0 : tabV; realConnect.call(g, dest); gains.push({ ctx: ctx, g: g }); watch(); } catch (e) { g = null; }
    return g;
  }
  if (AN && ADN && realConnect) {
    AN.connect = function (target) {
      if (target instanceof ADN) { var g = gainFor(target); if (g && g !== this) { var a = Array.prototype.slice.call(arguments); a[0] = g; return realConnect.apply(this, a); } }
      return realConnect.apply(this, arguments);
    };
    AN.disconnect = function (target) {
      if (target instanceof ADN) { var g = gainFor(target); if (g) { var a = Array.prototype.slice.call(arguments); a[0] = g; try { return realDisconnect.apply(this, a); } catch (e) { return; } } }
      return realDisconnect.apply(this, arguments);
    };
  }
  // Sound playing in this frame: a media element that is playing and audible to the page, or a running Web Audio context.
  var lastPlaying = null;
  function playing() {
    var els = document.querySelectorAll('audio,video');
    for (var i = 0; i < els.length; i++) { var el = els[i], s = want.get(el); var pv = s ? s.v : el.volume, pm = s ? s.m : el.muted; if (!el.paused && !el.ended && !pm && pv > 0) return true; }
    for (var k = 0; k < gains.length; k++) { try { if (gains[k].ctx.state === 'running') return true; } catch (e) { } }
    return false;
  }
  function report() {
    var p = playing();
    if (p === lastPlaying) return;
    lastPlaying = p;
    try { if (window.CefSharp && CefSharp.PostMessage) CefSharp.PostMessage(JSON.stringify({ kind: 'audio', playing: p })); } catch (e) { }
  }
  var timer = 0;
  function watch() { if (!timer) timer = setInterval(report, 1000); }
  ['play', 'playing', 'pause', 'ended', 'emptied'].forEach(function (t) { document.addEventListener(t, function () { watch(); setTimeout(report, 50); }, true); });
  // Elements that exist before they play (and ones added later) get the tab volume straight away, not only on play.
  function applyAll() { try { var els = document.querySelectorAll('audio,video'); for (var i = 0; i < els.length; i++) apply(els[i], true); } catch (e) { } }
  try {
    var pending = 0;
    var mo = new MutationObserver(function (recs) {
      if (pending) return;
      var hit = false;
      for (var i = 0; i < recs.length && !hit; i++) { var n = recs[i].addedNodes; for (var j = 0; j < n.length; j++) { var x = n[j]; if (x.nodeType === 1 && (x instanceof HTMLMediaElement || (x.querySelector && x.querySelector('audio,video')))) { hit = true; break; } } }
      if (hit) { pending = 1; setTimeout(function () { pending = 0; applyAll(); }, 0); }
    });
    mo.observe(document, { childList: true, subtree: true });
  } catch (e) { }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', applyAll, { once: true }); else applyAll();
  function set(m) {
    if (typeof m.v === 'number') tabV = Math.max(0, Math.min(1, m.v));
    if (m.m != null) tabM = !!m.m;
    var els = document.querySelectorAll('audio,video'); for (var i = 0; i < els.length; i++) apply(els[i], true);
    for (var k = 0; k < gains.length; k++) { try { gains[k].g.gain.value = tabM ? 0 : tabV; } catch (e) { } }
  }
  var api = { set: set, state: function () { return { v: tabV, m: tabM, elements: document.querySelectorAll('audio,video').length, contexts: gains.length, playing: playing() }; } };
  try { Object.defineProperty(window, '__lbAudio', { value: api, enumerable: false }); } catch (e) { window.__lbAudio = api; }
})();
