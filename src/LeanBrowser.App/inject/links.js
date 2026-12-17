/* Lean Browser: fallback for middle-click / Ctrl+click / Ctrl+Shift+click on links whose click the page itself swallowed
   (preventDefault), so the engine never offered a new tab. Normal links are opened by the engine; this only reports
   clicks the page cancelled. Read-only: never changes the page. */
(function () {
  if (window.__lbLinks) return;
  window.__lbLinks = 1;
  function link(e) {
    var n = e.target;
    while (n && n.nodeType === 1 && n.tagName !== 'A') n = n.parentElement;
    if (!n || n.tagName !== 'A') return '';
    var h = n.href || '';
    if (typeof h !== 'string' || !/^https?:/i.test(h)) return '';
    return h;
  }
  function report(e, how) {
    if (!e.defaultPrevented) return;
    var url = link(e); if (!url) return;
    var fg = !!e.shiftKey && (e.ctrlKey || e.metaKey);
    try { CefSharp.PostMessage(JSON.stringify({ kind: 'link', url: url.slice(0, 2000), fg: fg, how: how })); } catch (x) { }
  }
  // listen on window in the bubble phase, so page handlers have already run and defaultPrevented is final
  window.addEventListener('auxclick', function (e) { if (e.button === 1) report(e, 'middle-click'); }, false);
  window.addEventListener('click', function (e) { if (e.button === 0 && (e.ctrlKey || e.metaKey)) report(e, e.shiftKey ? 'Ctrl+Shift+click' : 'Ctrl+click'); }, false);
})();
