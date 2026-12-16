/* Lean Browser cosmetic + scriptlet injection for Brave's adblock-rust (StandingInRed Studios).
   The host fills in the HOST, CONFIG and SCRIPTLETS placeholders below (the engine's injected_script = uBO/Brave scriptlets).
   Runs in the page's main world at document start (DevTools Page.addScriptToEvaluateOnNewDocument), or as early as possible
   from OnContextCreated for frames the early hook doesn't reach. Nothing here animates, flashes or clicks anything. */
(function () {
  var HOST = __LB_HOST__;
  if (HOST && location.hostname !== HOST) return;
  if (window.__lbAb) return;
  try { Object.defineProperty(window, '__lbAb', { value: 1, enumerable: false }); } catch (e) { window.__lbAb = 1; }
  var C = __LB_CONFIG__;
  var VIA = __LB_VIA__; // how this copy got in: html (response filter), devtools (new-document hook) or context (OnContextCreated)
  var scriptletError = '';

  // 1) Scriptlets first, so they wrap JSON.parse / fetch / XHR etc. before the site's own scripts run.
  try { (function () {
__LB_SCRIPTLETS__
  })(); } catch (e) { scriptletError = String(e && e.message || e).slice(0, 200); }

  // 2) Cosmetic CSS through a constructable stylesheet: works before <html> exists and one bad selector can't void the rest.
  var sheet = null, seen = Object.create(null);
  function addSelectors(list) {
    if (!list || !list.length) return;
    try {
      if (!sheet) { sheet = new CSSStyleSheet(); attach(); }
      for (var i = 0; i < list.length; i++) {
        var s = list[i]; if (!s || seen[s]) continue; seen[s] = 1;
        try { sheet.insertRule(s + '{display:none!important}', sheet.cssRules.length); } catch (e) { /* unsupported selector */ }
      }
    } catch (e) { }
  }
  function attach() {
    try { if (document.adoptedStyleSheets.indexOf(sheet) < 0) document.adoptedStyleSheets = document.adoptedStyleSheets.concat([sheet]); } catch (e) { }
  }
  addSelectors(C.hide);
  window.__lbAbAdd = addSelectors; // host answers generic class/id lookups through this

  // 3) Generic class/id rules: ask the host for selectors matching classes and ids seen in the page (Brave's approach).
  var askedC = Object.create(null), askedI = Object.create(null), pendC = [], pendI = [], timer = 0;
  function collect(el) {
    if (!el || el.nodeType !== 1) return;
    var id = el.id; if (id && !askedI[id]) { askedI[id] = 1; pendI.push(id); }
    var cl = el.classList; if (cl) for (var i = 0; i < cl.length; i++) { var c = cl[i]; if (!askedC[c]) { askedC[c] = 1; pendC.push(c); } }
  }
  function flush() {
    timer = 0;
    if (!pendC.length && !pendI.length) return;
    var msg = { kind: 'ab-hidden', classes: pendC.splice(0, 2000), ids: pendI.splice(0, 2000) };
    try { if (window.CefSharp && CefSharp.PostMessage) CefSharp.PostMessage(JSON.stringify(msg)); else if (window.__lbAbHost) window.__lbAbHost(msg); } catch (e) { }
    if (pendC.length || pendI.length) timer = setTimeout(flush, 50);
  }
  function scanAll(root) {
    collect(root);
    var all = root.querySelectorAll ? root.querySelectorAll('[id],[class]') : [];
    for (var i = 0; i < all.length; i++) collect(all[i]);
  }

  // 4) Procedural filters (:has-text, :upward, :matches-css, :remove() and friends), JSON from adblock-rust.
  var procs = [];
  (C.proc || []).forEach(function (p) { try { procs.push(JSON.parse(p)); } catch (e) { } });
  function toRe(arg) {
    var m = /^\/(.*)\/([a-z]*)$/.exec(arg);
    if (m) { try { return new RegExp(m[1], m[2]); } catch (e) { return null; } }
    return null;
  }
  function textTest(arg) { var re = toRe(arg); return re ? function (s) { return re.test(s); } : function (s) { return s.indexOf(arg) >= 0; }; }
  function cssTest(arg, pseudo) {
    var i = arg.indexOf(':'); if (i < 0) return function () { return false; };
    var prop = arg.slice(0, i).trim(), val = arg.slice(i + 1).trim(), re = toRe(val);
    return function (el) { var v = getComputedStyle(el, pseudo || null).getPropertyValue(prop); return re ? re.test(v) : v === val; };
  }
  function step(nodes, op) {
    var out = [], t = op.type, a = op.arg, i, el;
    if (t === 'css-selector') { for (i = 0; i < nodes.length; i++) { try { out.push.apply(out, nodes[i].querySelectorAll(':scope ' + a)); } catch (e) { } } return out; }
    if (t === 'has-text') { var f = textTest(a); return nodes.filter(function (n) { return f(n.textContent || ''); }); }
    if (t === 'matches-css') { var g = cssTest(a); return nodes.filter(g); }
    if (t === 'matches-css-before') { var gb = cssTest(a, '::before'); return nodes.filter(gb); }
    if (t === 'matches-css-after') { var ga = cssTest(a, '::after'); return nodes.filter(ga); }
    if (t === 'min-text-length') { var n = parseInt(a, 10) || 0; return nodes.filter(function (x) { return (x.textContent || '').length >= n; }); }
    if (t === 'matches-path') { var pt = textTest(a), path = location.pathname + location.search; return pt(path) ? nodes : []; }
    if (t === 'matches-attr') {
      var m = /^"?(.+?)"?="?(.*?)"?$/.exec(a); if (!m) return [];
      var nt = textTest(m[1]), vt = textTest(m[2]);
      return nodes.filter(function (x) { for (var k = 0; k < x.attributes.length; k++) { var at = x.attributes[k]; if (nt(at.name) && vt(at.value)) return true; } return false; });
    }
    if (t === 'upward') {
      var num = /^\d+$/.test(a) ? parseInt(a, 10) : 0;
      for (i = 0; i < nodes.length; i++) {
        el = nodes[i];
        if (num) { for (var k2 = 0; k2 < num && el; k2++) el = el.parentElement; }
        else { el = el.parentElement ? el.parentElement.closest(a) : null; }
        if (el && out.indexOf(el) < 0) out.push(el);
      }
      return out;
    }
    if (t === 'xpath') {
      for (i = 0; i < nodes.length; i++) {
        try { var r = document.evaluate(a, nodes[i], null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null); for (var j = 0; j < r.snapshotLength; j++) if (r.snapshotItem(j).nodeType === 1) out.push(r.snapshotItem(j)); } catch (e) { }
      }
      return out;
    }
    return [];
  }
  function runProcs() {
    for (var p = 0; p < procs.length; p++) {
      var f = procs[p], ops = f.selector || [], nodes;
      if (!ops.length) continue;
      try {
        nodes = ops[0].type === 'css-selector' ? Array.prototype.slice.call(document.querySelectorAll(ops[0].arg)) : step([document.documentElement], ops[0]);
        for (var k = 1; k < ops.length && nodes.length; k++) nodes = step(nodes, ops[k]);
        var act = f.action;
        for (var i = 0; i < nodes.length; i++) {
          var el = nodes[i];
          if (!act) el.style.setProperty('display', 'none', 'important');
          else if (act.type === 'remove') el.remove();
          else if (act.type === 'style') el.style.cssText += ';' + act.arg;
          else if (act.type === 'remove-attr') el.removeAttribute(act.arg);
          else if (act.type === 'remove-class') el.classList.remove(act.arg);
        }
      } catch (e) { }
    }
  }

  var procTimer = 0;
  var mo = null, settleTimer = 0, sleeping = false;
  function armSettle() { if (settleTimer) clearTimeout(settleTimer); settleTimer = setTimeout(settle, 20000); }
  function settle() {
    settleTimer = 0;
    if (!mo || sleeping) return;
    try { onMutations(mo.takeRecords()); } catch (e) { }
    mo.disconnect(); sleeping = true;
  }
  function wake() {
    if (!mo) return;
    if (sleeping) {
      sleeping = false;
      try { mo.observe(document.documentElement, { childList: true, subtree: true, attributes: !C.generichide, attributeFilter: ['class', 'id'] }); } catch (e) { }
      if (!C.generichide) { scanAll(document.documentElement); if (!timer) timer = setTimeout(flush, 250); }
      if (procs.length && !procTimer) procTimer = setTimeout(function () { procTimer = 0; runProcs(); }, 400);
    }
    armSettle();
  }
  function onMutations(muts) {
    if (settleTimer) armSettle();
    if (!C.generichide) {
      for (var i = 0; i < muts.length; i++) {
        var m = muts[i];
        if (m.type === 'attributes') collect(m.target);
        else for (var j = 0; j < m.addedNodes.length; j++) { var n = m.addedNodes[j]; if (n.nodeType === 1) scanAll(n); }
      }
      if (!timer && (pendC.length || pendI.length)) timer = setTimeout(flush, 250); // debounced
    }
    if (procs.length && !procTimer) procTimer = setTimeout(function () { procTimer = 0; runProcs(); }, 400); // debounced
  }
  // Diagnostics for the host's Shield menu and adblock.log: which path injected, how much ran, and on YouTube whether
  // the player data still carries an ad schedule.
  function post(msg) { try { if (window.CefSharp && CefSharp.PostMessage) CefSharp.PostMessage(JSON.stringify(msg)); else if (window.__lbAbHost) window.__lbAbHost(msg); } catch (e) { } }
  function ytAds() {
    try {
      var mp = document.getElementById('movie_player');
      var r = mp && mp.getPlayerResponse ? mp.getPlayerResponse() : window.ytInitialPlayerResponse;
      if (!r) return -1;
      return (r.adPlacements ? r.adPlacements.length : 0) + (r.playerAds ? r.playerAds.length : 0);
    } catch (e) { return -1; }
  }
  function report(when) {
    var m = { kind: 'ab-status', when: when, via: VIA, scriptlets: C.n || 0, hide: (C.hide || []).length, proc: procs.length, top: window === window.top, url: location.href.slice(0, 200), error: scriptletError };
    if (/(^|\.)youtube\.com$/.test(location.hostname)) m.ytAds = ytAds();
    post(m);
  }

  function start() {
    attach();
    report('ready');
    if (window === window.top && /(^|\.)youtube\.com$/.test(location.hostname)) document.addEventListener('yt-navigate-finish', function () { setTimeout(function () { report('yt-navigate'); }, 1500); });
    if (!C.generichide) { scanAll(document.documentElement); flush(); }
    if (procs.length) runProcs();
    if (!C.generichide || procs.length) {
      try {
        mo = new MutationObserver(onMutations);
        mo.observe(document.documentElement, { childList: true, subtree: true, attributes: !C.generichide, attributeFilter: ['class', 'id'] });
        // Once the page has settled (no DOM changes for 20 s) stop observing; wake again on user input or in-page navigation,
        // then settle again. Nothing animates; this only saves CPU on idle pages.
        armSettle();
        ['scroll', 'click', 'keydown', 'pointerdown'].forEach(function (ev) { window.addEventListener(ev, wake, { passive: true, capture: true }); });
        document.addEventListener('yt-navigate-finish', wake);
        window.addEventListener('popstate', wake);
      } catch (e) { }
    }
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true }); else start();
})();
