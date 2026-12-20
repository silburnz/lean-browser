/* Lean Browser: per-tab volume, mute, playback speed (0.25x-5x) and A-B video loop (0.6.3: near-seamless rAF loop, inline YouTube A/B/x controls, both editions; StandingInRed Studios).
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
  var myRev = typeof C.rev === 'number' ? C.rev : 0;
  function num(x) { return typeof x === 'number' && isFinite(x) && x >= 0 ? x : null; }
  var loopA = num(C.la);
  var loopB = num(C.lb);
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
  // ----- A-B loop engine (0.6.3) -----
  // Near-seamless: a requestAnimationFrame loop runs ONLY while the A-B loop is on, the media is playing and this frame is
  // visible; it jumps back to A just before B (loopB - lead, lead grows with playback speed). timeupdate stays as a cheap
  // fallback. Nothing runs (zero idle overhead) while paused, cleared, ended or hidden.
  var rafId = 0, guardUntil = 0, loopWraps = 0;
  function now() { try { return performance.now(); } catch (e) { return Date.now(); } }
  function lead(el) { var r = 1; try { r = el.playbackRate || 1; } catch (e) { } return Math.max(0.025, 0.018 * r); }
  function checkLoop(target) {
    if (!loopOn || loopA === null || loopB === null || !(loopB > loopA)) return false;
    var el = (target && target instanceof HTMLMediaElement) ? target : pickMedia();
    if (!el || el.readyState === 0) return false;
    try {
      var ct = el.currentTime, t = now();
      if (t < guardUntil) return false; // a jump back to A is still settling: never seek twice
      var dur = el.duration;
      var hit = ct >= loopB - lead(el) || (el.ended && isFinite(dur) && loopB >= dur - 0.05);
      if (!hit) return false;
      guardUntil = t + 150;
      el.currentTime = loopA;
      loopWraps++;
      if (el.ended) { var pr = el.play(); if (pr && pr.catch) pr.catch(function () { }); }
      return true;
    } catch (e) { return false; }
  }
  function rafWanted() {
    if (!loopOn || document.hidden) return false;
    var el = pickMedia();
    return !!(el && el.readyState > 0 && !el.paused && !el.ended);
  }
  function rafTick() {
    rafId = 0;
    if (!rafWanted()) { ytSync(); return; }
    checkLoop(null);
    rafId = requestAnimationFrame(rafTick);
  }
  function syncRaf() {
    if (rafWanted()) { if (!rafId && window.requestAnimationFrame) rafId = requestAnimationFrame(rafTick); }
    else if (rafId) { try { cancelAnimationFrame(rafId); } catch (e) { } rafId = 0; }
  }
  document.addEventListener('timeupdate', function (e) { if (loopOn) checkLoop(e.target); }, true);
  document.addEventListener('ended', function (e) { if (loopOn) { checkLoop(e.target); syncRaf(); } }, true);
  ['play', 'playing', 'pause', 'seeked', 'emptied', 'loadedmetadata'].forEach(function (t) { document.addEventListener(t, function () { syncRaf(); ytSoon(); }, true); });
  document.addEventListener('visibilitychange', function () { syncRaf(); });

  // ----- loop state changes made in the page (YouTube buttons, hotkeys) -> Lean Browser -----
  var seq = 0;
  function post(action) {
    seq++;
    try {
      if (window.CefSharp && CefSharp.PostMessage)
        CefSharp.PostMessage(JSON.stringify({ kind: 'abloop', la: loopA, lb: loopB, le: loopOn, action: action, seq: seq, rev: myRev }));
    } catch (e) { }
  }
  function fmt(t) {
    if (t === null || t === undefined || !isFinite(t) || t < 0) return '';
    t = Math.round(t * 10) / 10;
    var h = Math.floor(t / 3600), m = Math.floor((t % 3600) / 60), s = t - h * 3600 - m * 60;
    var ws = Math.floor(s), tenths = Math.round((s - ws) * 10);
    if (tenths >= 10) { ws++; tenths = 0; }
    var ss = (ws < 10 ? '0' : '') + ws + (tenths > 0 ? '.' + tenths : '');
    if (h > 0) return h + ':' + (m < 10 ? '0' : '') + m + ':' + ss;
    return m + ':' + ss;
  }
  function round2(t) { return Math.round(t * 100) / 100; }
  function mediaTime() { var el = pickMedia(); if (!el || el.readyState === 0 || !isFinite(el.currentTime)) return null; return el; }
  // action: 'a' set A now, 'b' set B now, 'x' toggle off/on (clears when nothing valid is set), 'clear'
  function act(action, silent) {
    var el, t;
    if (action === 'a') {
      el = mediaTime(); if (!el) return api.state();
      loopA = round2(el.currentTime);
      if (loopB !== null && loopB <= loopA) loopB = null; // B must come after the new A
      loopOn = loopA !== null && loopB !== null && loopB > loopA;
    } else if (action === 'b') {
      el = mediaTime(); if (!el) return api.state();
      t = round2(el.currentTime);
      if (loopA !== null && t <= loopA) return api.state(); // B must be after A: ignore
      loopB = t;
      loopOn = loopA !== null && loopB > loopA;
    } else if (action === 'x') {
      if (loopOn) loopOn = false;
      else if (loopA !== null && loopB !== null && loopB > loopA) loopOn = true;
      else { loopA = null; loopB = null; loopOn = false; }
    } else if (action === 'clear') {
      loopA = null; loopB = null; loopOn = false;
    }
    guardUntil = 0;
    syncRaf();
    ytSync();
    if (!silent) post(action);
    return api.state();
  }

  // ----- inline YouTube player-bar controls + scrub-bar range highlight (0.6.3) -----
  var ytGroup = null, ytBtns = null, ytRange = null, ytTickA = null, ytTickB = null, ytBar = null, ytTimer = 0, ytSoonT = 0;
  var ytKey = null, ytObs = null;
  function isYouTubeDoc() {
    try { var h = location.hostname; return /(^|\.)youtube\.com$/.test(h) || /(^|\.)youtube-nocookie\.com$/.test(h) || h === 'youtu.be'; } catch (e) { return false; }
  }
  function ytVideoKey() {
    try {
      var u = new URL(location.href), v = u.searchParams.get('v');
      if (v) return 'v:' + v;
      var m = u.pathname.match(/\/(shorts|embed|live|v)\/([^\/?#]+)/);
      if (m) return m[1] + ':' + m[2];
      var el = pickMedia();
      return 'p:' + u.pathname + '|' + (el ? (el.currentSrc || el.src || '') : '');
    } catch (e) { return location.href; }
  }
  function ytStyle() {
    if (document.getElementById('lb-ab-style')) return;
    var st = document.createElement('style');
    st.id = 'lb-ab-style';
    st.textContent = '.lb-ab-group{display:inline-flex;align-items:center;height:100%;vertical-align:top;padding:0 2px}' +
      '.lb-ab-btn{background:transparent;border:0;color:#fff;opacity:.9;font:600 15px/1 Roboto,Arial,sans-serif;min-width:30px;height:100%;padding:0 6px;margin:0;cursor:pointer;text-shadow:0 0 2px rgba(0,0,0,.5)}' +
      '.lb-ab-btn:hover{opacity:1}.lb-ab-btn.lb-set{opacity:1;box-shadow:inset 0 -3px 0 rgba(255,255,255,.75)}' +
      '.lb-ab-btn.lb-on{color:#3ea6ff;opacity:1;box-shadow:inset 0 -3px 0 #3ea6ff}' +
      '.ytp-small-mode .lb-ab-btn{font-size:13px;min-width:24px;padding:0 4px}' +
      '.lb-ab-range{position:absolute;top:0;bottom:0;background:rgba(62,166,255,.55);pointer-events:none;z-index:31;display:none}' +
      '.lb-ab-tick{position:absolute;top:-3px;bottom:-3px;width:2px;margin-left:-1px;background:#3ea6ff;pointer-events:none;z-index:32;display:none}' +
      '.lb-ab-tick.lb-off{opacity:.55}';
    (document.head || document.documentElement).appendChild(st);
  }
  function ytButton(label, tip, action) {
    var b = document.createElement('button');
    b.type = 'button';
    b.className = 'ytp-button lb-ab-btn';
    b.textContent = label;
    b.title = tip;
    b.setAttribute('aria-label', tip);
    b.addEventListener('click', function (e) { e.preventDefault(); e.stopPropagation(); act(action); }, true);
    b.addEventListener('mousedown', function (e) { e.stopPropagation(); }, true);
    return b;
  }
  function ytEnsure() {
    if (!isYouTubeDoc()) return false;
    var right = document.querySelector('.ytp-right-controls');
    var bar = document.querySelector('.ytp-progress-bar');
    if (!right && !document.querySelector('.ytp-left-controls')) return false;
    ytStyle();
    if (!ytGroup || !ytGroup.isConnected) {
      ytGroup = document.createElement('div');
      ytGroup.className = 'lb-ab-group';
      ytBtns = { a: ytButton('A', 'Set A (loop start) at the current time  -  Alt+[', 'a'),
                 b: ytButton('B', 'Set B (loop end) at the current time  -  Alt+]', 'b'),
                 x: ytButton('\u00d7', 'Clear / toggle A-B loop  -  Alt+\\', 'x') };
      ytGroup.appendChild(ytBtns.a); ytGroup.appendChild(ytBtns.b); ytGroup.appendChild(ytBtns.x);
      var host = right || document.querySelector('.ytp-left-controls');
      if (right) right.insertBefore(ytGroup, right.firstChild); else host.appendChild(ytGroup);
    }
    if (bar && (ytBar !== bar || !ytRange || !ytRange.isConnected)) {
      ytBar = bar;
      if (ytRange && ytRange.parentNode) ytRange.parentNode.removeChild(ytRange);
      if (ytTickA && ytTickA.parentNode) ytTickA.parentNode.removeChild(ytTickA);
      if (ytTickB && ytTickB.parentNode) ytTickB.parentNode.removeChild(ytTickB);
      ytRange = document.createElement('div'); ytRange.className = 'lb-ab-range';
      ytTickA = document.createElement('div'); ytTickA.className = 'lb-ab-tick';
      ytTickB = document.createElement('div'); ytTickB.className = 'lb-ab-tick';
      try { if (getComputedStyle(bar).position === 'static') bar.style.position = 'relative'; } catch (e) { }
      bar.appendChild(ytRange); bar.appendChild(ytTickA); bar.appendChild(ytTickB);
    }
    return true;
  }
  function cls(el, name, on) { if (!el) return; if (on) el.classList.add(name); else el.classList.remove(name); }
  function ytSync() {
    if (!isYouTubeDoc()) return;
    if (!ytEnsure()) return;
    var a = loopA, b = loopB;
    var ta = a !== null ? 'A ' + fmt(a) : 'Set A (loop start) at the current time';
    var tb = b !== null ? 'B ' + fmt(b) : 'Set B (loop end) at the current time';
    var tx = loopOn ? 'A-B loop on (' + fmt(a) + ' - ' + fmt(b) + '): click to pause it' : (a !== null && b !== null && b > a ? 'A-B loop paused: click to resume it' : 'Clear A-B loop');
    function tip(el, t) { t += '  -  Alt+[ set A, Alt+] set B, Alt+\\ toggle'; if (el.title !== t) { el.title = t; el.setAttribute('aria-label', t); } }
    tip(ytBtns.a, ta); tip(ytBtns.b, tb); tip(ytBtns.x, tx);
    cls(ytBtns.a, 'lb-set', a !== null && !loopOn); cls(ytBtns.a, 'lb-on', a !== null && loopOn);
    cls(ytBtns.b, 'lb-set', b !== null && !loopOn); cls(ytBtns.b, 'lb-on', b !== null && loopOn);
    cls(ytBtns.x, 'lb-on', loopOn);
    if (!ytRange || !ytBar) return;
    var el = pickMedia(), dur = el && isFinite(el.duration) ? el.duration : 0;
    if (a === null || !(dur > 0)) { ytRange.style.display = 'none'; ytTickA.style.display = 'none'; ytTickB.style.display = 'none'; return; }
    var pa = Math.max(0, Math.min(100, a / dur * 100));
    ytTickA.style.display = 'block'; ytTickA.style.left = pa + '%'; cls(ytTickA, 'lb-off', !loopOn);
    if (b === null || !(b > a)) { ytRange.style.display = 'none'; ytTickB.style.display = 'none'; return; }
    var pb = Math.max(0, Math.min(100, b / dur * 100));
    ytTickB.style.display = 'block'; ytTickB.style.left = pb + '%'; cls(ytTickB, 'lb-off', !loopOn);
    ytRange.style.display = 'block'; ytRange.style.left = pa + '%'; ytRange.style.width = Math.max(0, pb - pa) + '%';
    ytRange.style.opacity = loopOn ? '1' : '.5';
  }
  function ytSoon() { if (!isYouTubeDoc() || ytSoonT) return; ytSoonT = setTimeout(function () { ytSoonT = 0; ytCheckVideo(); ytSync(); }, 120); }
  // YouTube is a single-page app: when the video changes, a loop set for the previous video is cleared.
  function ytCheckVideo() {
    if (!isYouTubeDoc()) return;
    var k = ytVideoKey();
    if (ytKey === null) { ytKey = k; return; }
    if (k === ytKey) return;
    ytKey = k;
    if (loopA !== null || loopB !== null || loopOn) {
      loopA = null; loopB = null; loopOn = false;
      syncRaf();
      post('video-changed');
    }
    ytSync();
  }
  function ytInit() {
    if (!isYouTubeDoc() || ytTimer) return;
    ytKey = ytVideoKey();
    ['yt-navigate-finish', 'yt-page-data-updated', 'popstate'].forEach(function (t) { document.addEventListener(t, ytSoon, true); window.addEventListener(t, ytSoon, true); });
    // light 1 s check while the page is open: re-adds the buttons if YouTube rebuilds its controls, catches video changes
    ytTimer = setInterval(function () { if (!document.hidden) { ytCheckVideo(); ytSync(); } }, 1000);
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', ytSoon, { once: true }); else ytSoon();
  }
  ytInit();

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
    if (typeof m.rev === 'number') {
      if (m.rev < myRev) return; // an older state arriving late must not undo a newer one
      myRev = m.rev;
    }
    if (typeof m.v === 'number') tabV = Math.max(0, Math.min(1, m.v));
    if (m.m != null) tabM = !!m.m;
    tabR = typeof m.r === 'number' ? clampR(m.r) : 1;
    loopA = num(m.la);
    loopB = num(m.lb);
    loopOn = !!m.le && loopA !== null && loopB !== null && loopB > loopA;
    var els = document.querySelectorAll('audio,video');
    for (var i = 0; i < els.length; i++) {
      apply(els[i], true);
      if (Math.abs(tabR - 1) < 0.001 && Math.abs(prevR - 1) >= 0.001 && prd && prd.set) {
        try { prd.set.call(els[i], 1); } catch (e) { }
      }
    }
    for (var k = 0; k < gains.length; k++) { try { gains[k].g.gain.value = tabM ? 0 : tabV; } catch (e) { } }
    guardUntil = 0;
    syncRaf();
    ytSync();
  }
  function currentTime() {
    var el = pickMedia();
    if (!el || el.readyState === 0) return null;
    return { t: isFinite(el.currentTime) ? el.currentTime : 0, d: isFinite(el.duration) ? el.duration : 0, playing: !el.paused && !el.ended };
  }
  var api = { set: set, act: act, currentTime: currentTime, rafActive: function () { return !!rafId; }, wraps: function () { return loopWraps; }, state: function () { return { v: tabV, m: tabM, r: tabR, la: loopA, lb: loopB, le: loopOn, seq: seq, rev: myRev, elements: document.querySelectorAll('audio,video').length, contexts: gains.length, playing: playing() }; } };
  try { Object.defineProperty(window, '__lbAudio', { value: api, enumerable: false }); } catch (e) { window.__lbAudio = api; }
})();
