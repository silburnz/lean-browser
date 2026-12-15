/* Lean Browser: replaces the chrome.runtime / chrome.storage APIs the ported extension scripts use with a bridge to
   the browser (CefSharp.PostMessage up, frame.ExecuteJavaScriptAsync / EvaluateScript down). StandingInRed Studios. */
(function () {
  'use strict';
  if (window.__lb) return;
  var pending = {}, seq = 0, listeners = [], storageListeners = [];
  var store = __LB_STORE__;
  function post(obj) {
    try { if (window.CefSharp && CefSharp.PostMessage) CefSharp.PostMessage(JSON.stringify(obj)); } catch (e) { /* ignore */ }
  }
  function sendMessage(msg, cb) {
    var p = new Promise(function (resolve) {
      var id = ++seq;
      pending[id] = resolve;
      post({ kind: 'msg', id: id, msg: msg, url: location.href, top: window === window.top });
      setTimeout(function () { if (pending[id]) { delete pending[id]; resolve({}); } }, 8000);
    });
    if (typeof cb === 'function') p.then(cb);
    return p;
  }
  var chromeShim = {
    runtime: {
      sendMessage: sendMessage,
      onMessage: { addListener: function (f) { listeners.push(f); } },
      lastError: undefined,
      getManifest: function () { return { version: 'lean-browser' }; },
    },
    storage: {
      local: {
        get: function (keys) {
          var out = {};
          var list = keys == null ? Object.keys(store) : (typeof keys === 'string' ? [keys] : (Array.isArray(keys) ? keys : Object.keys(keys)));
          list.forEach(function (k) { if (Object.prototype.hasOwnProperty.call(store, k)) out[k] = store[k]; });
          return Promise.resolve(out);
        },
        set: function (obj) { Object.keys(obj || {}).forEach(function (k) { store[k] = obj[k]; }); post({ kind: 'set', data: obj }); return Promise.resolve(); },
      },
      onChanged: { addListener: function (f) { storageListeners.push(f); } },
    },
  };
  function dispatchAsync(msg) {
    return new Promise(function (resolve) {
      var done = false, waiting = false;
      function respond(r) { if (!done) { done = true; resolve(r === undefined ? null : r); } }
      listeners.forEach(function (f) {
        try { if (f(msg, {}, respond) === true) waiting = true; } catch (e) { /* ignore */ }
      });
      if (!waiting) respond(null);
      setTimeout(function () { respond(null); }, 15000);
    });
  }
  window.__lb = {
    chrome: chromeShim,
    reply: function (id, res) { var p = pending[id]; if (p) { delete pending[id]; p(res); } },
    dispatch: function (msg) {
      var out = null;
      listeners.forEach(function (f) { try { f(msg, {}, function (r) { if (out === null) out = r; }); } catch (e) { /* ignore */ } });
      return out === null || out === undefined ? null : JSON.stringify(out);
    },
    dispatchAsync: function (msg) { return dispatchAsync(msg).then(function (r) { return r == null ? null : JSON.stringify(r); }); },
    storageChanged: function (changes) {
      Object.keys(changes).forEach(function (k) { store[k] = changes[k].newValue; });
      storageListeners.forEach(function (f) { try { f(changes, 'local'); } catch (e) { /* ignore */ } });
    },
    addStyle: function (css, id) {
      function add() {
        var root = document.head || document.documentElement;
        if (!root) { setTimeout(add, 10); return; }
        var s = document.getElementById(id);
        if (!s) { s = document.createElement('style'); s.id = id; root.appendChild(s); }
        s.textContent = css;
      }
      add();
    },
  };
})();
