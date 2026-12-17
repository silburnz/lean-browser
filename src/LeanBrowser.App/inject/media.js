/* Lean Browser: notices when a <video> or <audio> on the page can't be played by this browser (decode error or unsupported
   format/codec), so the toolbar can offer "Play in player" (mpv). Read-only: listens for media "error" events only and
   never changes the page or wraps any page functions. */
(function () {
  if (window.__lbMedia) return;
  window.__lbMedia = 1;
  var sent = 0;
  document.addEventListener('error', function (e) {
    var el = e.target;
    if (!el || (el.tagName !== 'VIDEO' && el.tagName !== 'AUDIO' && el.tagName !== 'SOURCE')) return;
    var m = el.tagName === 'SOURCE' ? el.parentElement : el;
    var err = m && m.error;
    var code = err ? err.code : (el.tagName === 'SOURCE' ? 4 : 0);
    if (code !== 3 && code !== 4) return;
    if (sent >= 3) return; sent++;
    var msg = err && err.message ? String(err.message).slice(0, 200) : '';
    try { CefSharp.PostMessage(JSON.stringify({ kind: 'media', code: code, message: msg, tag: m ? m.tagName.toLowerCase() : 'video', frame: location.href.slice(0, 300), top: window === window.top })); } catch (x) { }
  }, true);
})();
