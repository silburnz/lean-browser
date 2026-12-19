/* Lean Browser: per-tab volume, mute, playback speed (0.25x-5x) and A-B video loop (0.6.2, both editions; StandingInRed Studios).
   __LB_AUDIO__ is {v: 0..1 tab volume, m: tab muted, r?: 0.25..5 playbackRate, la?: number, lb?: number, le?: bool}.
   Runs in every frame. <audio>/<video>: page sees its own volume/muted while actual output is page volume x tab volume;
   playbackRate enforces tab speed when r != 1 (including across YouTube quality/ad changes); A-B loop seamlessly repeats [la, lb].
   Web Audio: routed through one GainNode per AudioContext. Reports playing state for the tab speaker icon. Nothing leaves the PC. */
(function () {
  if (window.__lbAudio) { try { window.__lbAudio.set(__LB_AUDIO__); } catch (e) { } return; }
  var C = __LB_AUDIO__;
  function clampR(r) { return typeof r === 'number' && isFinite(r) ? Math.max(0.25, Math.min(5, Math.round(r * 100) / 100)) : 1; }
  var tabV = typeof C.v === 'number' ? Math.max(0, Math.min(1, C.v)) : 1, tabM = !!C.m;
  var tabR = clampR(C.r);
  var loopA = typeof C.la === 'number' && isFinite(C.la) ? C.la : null;
  var loopB = typeof C.lb === 'number' && isFinite(C.lb) ? C.lb : null;
  var loopOn = !!C.le && loopA !== null && loopB !== null && loopB > loopA;
  var P = HTMLMediaElement.prototype;
  var vd = Object.getOwnPropertyDescriptor(P, 'volume'), md = Object.getOwnPropertyDescriptor(P, 'muted');
  var prd = Object.getOwnPropertyDescriptor(P, 'playbackRate');
  var want = new WeakMap();
  var ours = new WeakMap();
  function st(el) { var s = want.get(el); if (!s) { s = { v: vd ? vd.get.call(el) : 1, m: md ? md.get.call(el) : false }; want.set(el, s); } return s; }
  function applyRate(el) {
    if (!prd || !prd.set) return;
    try {
      if (Math.abs(tabR - 1) >= 0.001) {
        if (Math.abs(prd.get.call(el) - tabR) >= 0.005) prd.set.call(el, tabR);
      }
    } catch (e) { }
  }
  function apply(el, mine) {
    if (vd && md) {
      var s = st(el), v = Math.max(0, Math.min(1, s.v * tabV)), m = s.m || tabM;
      try {
        var n = (vd.get.call(el) !== v ? 1 : 0) + (md.get.call(el) !== m ? 1 : 0);
        vd.set.call(el, v); md.set.call(el, m);
        if (mine && n) ours.set(el, (ours.get(el) || 0) + n);
      } catch (e) { }
    }
    applyRate(el);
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
    ['loadstart', 'play', 'playing', 'loadedmetadata', 'durationchange'].forEach(function (t) { document.addEventListener(t, function (e) { var el = e.target; if (el && el instanceof HTMLMediaElement) apply(el, true); }, true); });
    document.addEventListener('ratechange', function (e) {
      var el = e.target;
      if (el && el instanceof HTMLMediaElement && Math.abs(tabR - 1) >= 0.001) applyRate(el);
    }, true);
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
  // Active media element picker (prefers playing <video>, else longest <video>, else playing <audio>, else first media element)
  function pickMedia() {
    var vids = document.querySelectorAll('video'), best = null, bestDur = -1;
    for (var i = 0; i < vids.length; i++) {
      var v = vids[i];
      if (!v.paused && !v.ended && v.readyState > 0) return v;
      var d = isFinite(v.duration) ? v.duration : 0;
      if (v.readyState > 0 && d >= bestDur) { best = v; bestDur = d; }
    }
    if (best) return best;
    var auds = document.querySelectorAll('audio');
    for (var j = 0; j < auds.length; j++) { if (!auds[j].paused && !auds[j].ended) return auds[j]; }
    return vids[0] || auds[0] || null;
  }
  var loopTimer = 0;
  function checkLoop(target) {
    if (!loopOn || loopA === null || loopB === null || !(loopB > loopA)) return;
    var el = (target && target instanceof HTMLMediaElement) ? target : pickMedia();
    if (!el || el.readyState === 0) return;
    try {
      var ct = el.currentTime;
      if (ct >= loopB || ct < loopA - 0.5) {
        el.currentTime = loopA;
        if (el.ended) { var pr = el.play(); if (pr && pr.catch) pr.catch(function () { }); }
      }
    } catch (e) { }
  }
  function syncLoopTimer() {
    if (loopOn && !loopTimer) loopTimer = setInterval(function () { checkLoop(null); }, 120);
    else if (!loopOn && loopTimer) { clearInterval(loopTimer); loopTimer = 0; }
  }
  document.addEventListener('timeupdate', function (e) { if (loopOn) checkLoop(e.target); }, true);
  syncLoopTimer();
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
  // Elements that exist before they play (and ones added later) get the tab volume/speed straight away, not only on play.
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
    var prevR = tabR;
    if (typeof m.v === 'number') tabV = Math.max(0, Math.min(1, m.v));
    if (m.m != null) tabM = !!m.m;
    tabR = typeof m.r === 'number' ? clampR(m.r) : 1;
    loopA = typeof m.la === 'number' && isFinite(m.la) ? m.la : null;
    loopB = typeof m.lb === 'number' && isFinite(m.lb) ? m.lb : null;
    loopOn = !!m.le && loopA !== null && loopB !== null && loopB > loopA;
    var els = document.querySelectorAll('audio,video');
    for (var i = 0; i < els.length; i++) {
      apply(els[i], true);
      if (Math.abs(tabR - 1) < 0.001 && Math.abs(prevR - 1) >= 0.001 && prd && prd.set) {
        try { prd.set.call(els[i], 1); } catch (e) { }
      }
    }
    for (var k = 0; k < gains.length; k++) { try { gains[k].g.gain.value = tabM ? 0 : tabV; } catch (e) { } }
    syncLoopTimer();
    if (loopOn) checkLoop(null);
  }
  function currentTime() {
    var el = pickMedia();
    if (!el || el.readyState === 0) return null;
    return { t: isFinite(el.currentTime) ? el.currentTime : 0, d: isFinite(el.duration) ? el.duration : 0, playing: !el.paused && !el.ended };
  }
  var api = { set: set, currentTime: currentTime, state: function () { return { v: tabV, m: tabM, r: tabR, la: loopA, lb: loopB, le: loopOn, elements: document.querySelectorAll('audio,video').length, contexts: gains.length, playing: playing() }; } };
  try { Object.defineProperty(window, '__lbAudio', { value: api, enumerable: false }); } catch (e) { window.__lbAudio = api; }
})();
