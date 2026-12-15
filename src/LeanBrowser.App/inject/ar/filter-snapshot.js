/**
 * Auto Refresh — snapshot the visible filter bar text. StandingInRed Studios.
 *
 * Used to notice if a click-refresh (or a later reload) changed the filters
 * on this tab. Ignores the job table itself, which is expected to change.
 */
(function (root) {
  'use strict';

  function tidy(s) {
    return String(s || '')
      .replace(/\u00a0/g, ' ')
      .replace(/\s+/g, ' ')
      .trim();
  }

  function visible(el) {
    if (!el || el.hidden) return false;
    if (el.getAttribute && el.getAttribute('aria-hidden') === 'true') return false;
    return true;
  }

  function fieldishText(el) {
    if (!el || !visible(el)) return '';
    if (el.closest && (el.closest('table') || el.closest('script') || el.closest('style'))) return '';
    var clone = null;
    try {
      clone = el.cloneNode(true);
      var drop = clone.querySelectorAll('input, textarea, select, button, a, svg, script, style');
      for (var i = 0; i < drop.length; i++) {
        if (drop[i].parentNode) drop[i].parentNode.removeChild(drop[i]);
      }
    } catch (_) {
      clone = null;
    }
    return tidy((clone && clone.textContent) || el.textContent || '');
  }

  function findFilterBar(doc) {
    if (!doc || !doc.querySelectorAll) return null;
    var marked = doc.querySelector('[data-tm-filter-bar], .filter-bar, .tm-filter-bar, [class*="filterbar" i], [id*="filterbar" i], [class*="filter-bar" i], [id*="active-filter" i]');
    if (marked && visible(marked)) return marked;

    var nodes = doc.querySelectorAll('div, section, aside, form, [role="region"]');
    var best = null;
    var bestScore = 0;
    var bestLen = Infinity;
    for (var i = 0; i < nodes.length; i++) {
      var el = nodes[i];
      if (!visible(el)) continue;
      if (el.closest && el.closest('table')) continue;
      var t = tidy(el.textContent || '');
      if (t.length < 12 || t.length > 2500) continue;
      var score = 0;
      if (/contract/i.test(t)) score++;
      if (/work\s*stream/i.test(t)) score++;
      if (/order\s*status/i.test(t)) score++;
      if (/\bteam\b/i.test(t)) score++;
      if (/filters?\s*active/i.test(t)) score++;
      if (score >= 2 && (score > bestScore || (score === bestScore && t.length < bestLen))) {
        best = el;
        bestScore = score;
        bestLen = t.length;
      }
    }
    return best;
  }

  function snapshot(doc) {
    var bar = findFilterBar(doc);
    if (!bar) return '';
    return fieldishText(bar);
  }

  function changed(before, after) {
    var a = tidy(before);
    var b = tidy(after);
    if (!a || !b) return false;
    return a !== b;
  }

  var api = {
    findFilterBar: findFilterBar,
    snapshot: snapshot,
    changed: changed,
  };

  root.ARFilterSnap = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
