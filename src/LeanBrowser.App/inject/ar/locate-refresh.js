/**
 * Auto Refresh — locate on-screen Search / Refresh buttons. StandingInRed Studios.
 *
 * Looks up orders-screen toolbar controls by visible labels, placeholders and
 * icon classes, not by brittle generated IDs. Also describes a user-picked
 * button as a resilient selector and refuses booking / allocation controls.
 */
(function (root) {
  'use strict';

  var SEARCH_PLACEHOLDERS = [
    'search order numbers',
    'search name',
    'search address',
  ];

  var SEARCH_ICON_RE = /\b(fa-search|fa-magnifying-glass|glyphicon-search|icon-search|icon-magnifier|k-i-search|ui-icon-search|ms-icon--search|ms-search)\b/i;
  var REFRESH_ICON_RE = /\b(fa-refresh|fa-sync(?:-alt)?|fa-redo(?:-alt)?|fa-rotate|fa-repeat|glyphicon-refresh|glyphicon-repeat|icon-refresh|icon-reload|k-i-reload|k-i-refresh|ms-icon--refresh|ms-icon--sync)\b/i;

  var SEARCH_NAME_RE = /^\s*search\s*$/i;
  var REFRESH_NAME_RE = /^\s*(refresh|reload|re-?query)\s*$/i;

  var TOOLBAR_LABELS = ['filter', 'clear filter', 'order summary', 'order profitability', 'visit checking', 'invoice batches'];

  var UNSAFE_RE = /^\s*(book(\s*appt|\s*appointment)?|book\s+and\s+release|allocate|allocation|manual allocation|release|save\s*order|assign)\s*$/i;

  function tidy(s) {
    return String(s || '')
      .replace(/\u00a0/g, ' ')
      .replace(/\s+/g, ' ')
      .trim();
  }

  function norm(s) {
    return tidy(s).toLowerCase();
  }

  function visible(el) {
    if (!el) return false;
    if (el.hidden) return false;
    if (el.getAttribute && el.getAttribute('aria-hidden') === 'true') return false;
    var st = null;
    try {
      var view = el.ownerDocument && el.ownerDocument.defaultView;
      if (view && view.getComputedStyle) st = view.getComputedStyle(el);
    } catch (_) {
      /* ignore */
    }
    if (st && (st.display === 'none' || st.visibility === 'hidden')) return false;
    if (el.offsetParent === null && st && st.position !== 'fixed') {
      var tag = (el.tagName || '').toLowerCase();
      if (tag !== 'body' && tag !== 'html' && !(el.offsetWidth || el.offsetHeight)) return false;
    }
    return true;
  }

  function accName(el) {
    if (!el) return '';
    var n = tidy(
      (el.getAttribute && (el.getAttribute('aria-label') || el.getAttribute('title'))) || '',
    );
    if (n) return n;
    if (el.id && el.ownerDocument) {
      var lab = null;
      try {
        var esc = el.id;
        if (typeof CSS !== 'undefined' && CSS.escape) esc = CSS.escape(el.id);
        lab = el.ownerDocument.querySelector('label[for="' + esc + '"]');
      } catch (_) {
        /* ignore */
      }
      if (lab) return tidy(lab.textContent);
    }
    if (el.getAttribute && el.getAttribute('aria-labelledby') && el.ownerDocument) {
      var t = el
        .getAttribute('aria-labelledby')
        .split(/\s+/)
        .map(function (id) {
          var node = el.ownerDocument.getElementById(id);
          return node ? node.textContent : '';
        })
        .join(' ');
      if (tidy(t)) return tidy(t);
    }
    return '';
  }

  function textOf(el) {
    return tidy(el && (el.innerText || el.textContent) || '');
  }

  function classOf(el) {
    if (!el) return '';
    var c = el.className;
    if (!c) return '';
    if (typeof c === 'string') return c;
    if (c.baseVal) return c.baseVal;
    return String(c);
  }

  function combinedClass(el) {
    var parts = [classOf(el)];
    if (el && el.querySelectorAll) {
      var inner = el.querySelectorAll('i, span, svg, em, use');
      for (var i = 0; i < Math.min(inner.length, 12); i++) {
        parts.push(classOf(inner[i]));
        if (inner[i].getAttribute) {
          parts.push(inner[i].getAttribute('data-icon') || '');
          parts.push(inner[i].getAttribute('href') || '');
        }
      }
    }
    return parts.join(' ');
  }

  function isClickable(el) {
    if (!el || !el.tagName) return false;
    var tag = el.tagName.toLowerCase();
    if (tag === 'button' || tag === 'a') return true;
    if (tag === 'input') {
      var typ = (el.getAttribute('type') || 'submit').toLowerCase();
      return typ === 'button' || typ === 'submit' || typ === 'image';
    }
    var role = (el.getAttribute && el.getAttribute('role')) || '';
    return role === 'button' || role === 'link';
  }

  function closestClickable(el) {
    var n = el;
    for (var i = 0; i < 5 && n; i++) {
      if (isClickable(n)) return n;
      n = n.parentElement;
    }
    return isClickable(el) ? el : null;
  }

  function isSearchInput(el) {
    if (!el || !el.tagName) return false;
    var tag = el.tagName.toLowerCase();
    if (tag !== 'input' && tag !== 'textarea') return false;
    var typ = (el.getAttribute('type') || 'text').toLowerCase();
    if (typ === 'hidden' || typ === 'checkbox' || typ === 'radio' || typ === 'button' || typ === 'submit') {
      return false;
    }
    var ph = norm(el.getAttribute('placeholder') || accName(el) || el.getAttribute('name') || '');
    for (var i = 0; i < SEARCH_PLACEHOLDERS.length; i++) {
      if (ph.indexOf(SEARCH_PLACEHOLDERS[i]) !== -1) return true;
    }
    return ph === 'search' || typ === 'search';
  }

  function isSearchAddressInput(el) {
    if (!isSearchInput(el)) return false;
    var ph = norm(el.getAttribute('placeholder') || accName(el) || '');
    return ph.indexOf('search address') !== -1;
  }

  function userIsTypingInSearch(doc, lastTypeAt, now, graceMs) {
    var ae = doc && doc.activeElement;
    if (ae && isSearchInput(ae)) return true;
    if (ae && ae.closest) {
      var wrap = ae.closest('input, textarea');
      if (wrap && isSearchInput(wrap)) return true;
    }
    var grace = graceMs == null ? 1500 : graceMs;
    if (lastTypeAt && now - lastTypeAt < grace) return true;
    return false;
  }

  function isUnsafeRefreshTarget(el) {
    if (!el) return false;
    var name = norm(accName(el) || textOf(el));
    if (UNSAFE_RE.test(name)) return true;
    var col = columnHeaderFor(el);
    if (col && /book\s+new\s+appointment/i.test(col)) return true;
    return false;
  }

  function columnHeaderFor(el) {
    var cell = el && el.closest && el.closest('td, th');
    if (!cell || cell.cellIndex == null) return '';
    var table = cell.closest('table');
    if (!table) return '';
    var row = (table.tHead && table.tHead.rows[0]) || table.rows[0];
    if (!row || !row.cells[cell.cellIndex]) return '';
    return tidy(row.cells[cell.cellIndex].textContent);
  }

  function hasSearchIcon(el) {
    return SEARCH_ICON_RE.test(combinedClass(el)) || /magnifying[- ]glass|search/i.test(
      (el && el.querySelector && (el.querySelector('svg title, title') || {}).textContent) || '',
    );
  }

  function hasRefreshIcon(el) {
    return REFRESH_ICON_RE.test(combinedClass(el));
  }

  function clickables(root) {
    if (!root || !root.querySelectorAll) return [];
    return Array.prototype.slice.call(
      root.querySelectorAll('button, a, [role="button"], [role="link"], input[type="button"], input[type="submit"], input[type="image"]'),
    );
  }

  function findSearchInputs(root) {
    var doc = root.querySelectorAll ? root : null;
    if (!doc) return [];
    var nodes = root.querySelectorAll('input, textarea');
    var out = [];
    for (var i = 0; i < nodes.length; i++) {
      if (visible(nodes[i]) && isSearchInput(nodes[i])) out.push(nodes[i]);
    }
    return out;
  }

  function findSearchAddressInput(root) {
    var inputs = findSearchInputs(root);
    for (var i = 0; i < inputs.length; i++) {
      if (isSearchAddressInput(inputs[i])) return inputs[i];
    }
    return null;
  }

  function followingClickable(start) {
    if (!start) return null;
    var n = start.nextElementSibling;
    var hops = 0;
    while (n && hops < 8) {
      if (visible(n) && isClickable(n)) return n;
      if (n.querySelector) {
        var inner = clickables(n).filter(visible);
        if (inner.length) return inner[0];
      }
      n = n.nextElementSibling;
      hops++;
    }
    var parent = start.parentElement;
    if (parent && parent.nextElementSibling) {
      var sib = parent.nextElementSibling;
      if (visible(sib) && isClickable(sib)) return sib;
      if (sib.querySelector) {
        var inner2 = clickables(sib).filter(visible);
        if (inner2.length) return inner2[0];
      }
    }
    return null;
  }

  function looksLikeSearchButton(el) {
    if (!el || !visible(el) || !isClickable(el)) return false;
    if (isSearchInput(el)) return false;
    if (isUnsafeRefreshTarget(el)) return false;
    var name = accName(el);
    var text = textOf(el);
    var label = name || text;
    if (REFRESH_NAME_RE.test(label) && !SEARCH_NAME_RE.test(label)) return false;
    if (hasRefreshIcon(el) && !hasSearchIcon(el) && !SEARCH_NAME_RE.test(label)) return false;
    var nlabel = norm(label);
    if (TOOLBAR_LABELS.indexOf(nlabel) !== -1) return false;
    if (/^search (order numbers|name|address)\b/i.test(label)) return false;
    if (SEARCH_NAME_RE.test(label)) return true;
    if (hasSearchIcon(el) && text.length <= 8) return true;
    if (/\bglyphicon-search\b/i.test(combinedClass(el)) && text.length <= 8) return true;
    return false;
  }

  function looksLikeRefreshButton(el) {
    if (!el || !visible(el) || !isClickable(el)) return false;
    if (isUnsafeRefreshTarget(el)) return false;
    var name = accName(el);
    var text = textOf(el);
    var label = name || text;
    if (SEARCH_NAME_RE.test(label)) return false;
    if (hasSearchIcon(el) && !hasRefreshIcon(el) && !REFRESH_NAME_RE.test(label)) return false;
    if (TOOLBAR_LABELS.indexOf(norm(label)) !== -1) return false;
    if (REFRESH_NAME_RE.test(label)) return true;
    if (hasRefreshIcon(el) && text.length <= 12) return true;
    return false;
  }

  function toolbarRoot(doc) {
    var addr = findSearchAddressInput(doc);
    if (addr) {
      var node = addr.parentElement;
      for (var i = 0; i < 6 && node; i++) {
        var t = norm(textOf(node));
        if (t.length > 4000) break;
        var hasFilter = /\bclear filter\b|\bfilter\b/.test(t);
        if (hasFilter && node.parentElement) return node;
        node = node.parentElement;
      }
      return addr.parentElement || doc;
    }
    return doc;
  }

  function isNearbySearchControl(el) {
    if (!el) return false;
    if (looksLikeSearchButton(el)) return true;
    if (isUnsafeRefreshTarget(el) || looksLikeRefreshButton(el)) return false;
    if (!visible(el) || !isClickable(el)) return false;
    var cls = combinedClass(el);
    return /\bglyphicon(-search)?\b/i.test(cls) && !hasRefreshIcon(el);
  }

  function findSearchButton(doc) {
    if (!doc) return null;
    var addr = findSearchAddressInput(doc);
    if (addr) {
      var near = followingClickable(addr);
      if (near && isNearbySearchControl(near)) return near;
    }
    var inputs = findSearchInputs(doc);
    if (inputs.length) {
      var last = inputs[inputs.length - 1];
      var after = followingClickable(last);
      if (after && isNearbySearchControl(after)) return after;
    }
    var root = toolbarRoot(doc);
    var cands = clickables(root).filter(looksLikeSearchButton);
    if (addr && cands.length) {
      cands.sort(function (a, b) {
        return documentOrderDistance(addr, a) - documentOrderDistance(addr, b);
      });
    }
    return cands[0] || null;
  }

  function documentOrderDistance(from, to) {
    if (!from || !to || !from.compareDocumentPosition) return 9999;
    var pos = from.compareDocumentPosition(to);
    if (pos & 4) return 0;
    return 100;
  }

  function findRefreshButton(doc) {
    if (!doc) return null;
    var root = toolbarRoot(doc);
    var cands = clickables(root).filter(looksLikeRefreshButton);
    if (!cands.length && root !== doc) cands = clickables(doc).filter(looksLikeRefreshButton);
    if (!cands.length) return null;
    var addr = findSearchAddressInput(doc);
    if (addr) {
      var after = cands.filter(function (el) {
        return !!(addr.compareDocumentPosition(el) & 4);
      });
      if (after.length) cands = after;
    }
    return cands[cands.length - 1];
  }

  function iconClassTokens(el) {
    var tokens = combinedClass(el).split(/\s+/).filter(function (t) {
      return SEARCH_ICON_RE.test(t) || REFRESH_ICON_RE.test(t) || /^(fa|glyphicon|k-i-|icon-)/i.test(t);
    });
    var seen = {};
    tokens = tokens.filter(function (t) {
      var k = t.toLowerCase();
      if (seen[k]) return false;
      seen[k] = true;
      return true;
    });
    tokens.sort(function (a, b) { return b.length - a.length; });
    return tokens.slice(0, 8);
  }

  function neighborPlaceholders(el) {
    var out = [];
    var parent = el && el.parentElement;
    var scope = parent && parent.parentElement ? parent.parentElement : parent;
    if (!scope || !scope.querySelectorAll) return out;
    var inputs = scope.querySelectorAll('input, textarea');
    for (var i = 0; i < inputs.length; i++) {
      var ph = tidy(inputs[i].getAttribute('placeholder') || '');
      if (ph) out.push(ph);
    }
    return out.slice(0, 5);
  }

  function cssEscape(s) {
    if (typeof CSS !== 'undefined' && CSS.escape) return CSS.escape(s);
    return String(s).replace(/[^a-zA-Z0-9_\-]/g, '\\$&');
  }

  function buildCss(el) {
    if (!el || !el.tagName) return '';
    if (el.id && /^[A-Za-z][\w\-.:]*$/.test(el.id) && el.ownerDocument &&
        el.ownerDocument.querySelectorAll('#' + cssEscape(el.id)).length === 1) {
      return '#' + cssEscape(el.id);
    }
    var tag = el.tagName.toLowerCase();
    var bits = [tag];
    var aria = el.getAttribute && el.getAttribute('aria-label');
    if (aria && aria.length < 40) bits.push('[aria-label="' + aria.replace(/"/g, '\\"') + '"]');
    var title = el.getAttribute && el.getAttribute('title');
    if (title && title.length < 40 && !aria) bits.push('[title="' + title.replace(/"/g, '\\"') + '"]');
    var name = el.getAttribute && el.getAttribute('name');
    if (name && bits.length === 1) bits.push('[name="' + name.replace(/"/g, '\\"') + '"]');
    var icons = iconClassTokens(el);
    if (icons.length) bits.push('.' + icons[0].replace(/[^a-zA-Z0-9_\-]/g, '\\$&'));
    return bits.join('');
  }

  function describeElement(el) {
    if (!el) return null;
    return {
      tag: el.tagName.toLowerCase(),
      id: el.id || '',
      name: (el.getAttribute && el.getAttribute('name')) || '',
      role: (el.getAttribute && el.getAttribute('role')) || '',
      type: (el.getAttribute && el.getAttribute('type')) || '',
      title: (el.getAttribute && el.getAttribute('title')) || '',
      ariaLabel: (el.getAttribute && el.getAttribute('aria-label')) || '',
      iconClasses: iconClassTokens(el),
      neighborPlaceholders: neighborPlaceholders(el),
      css: buildCss(el),
      text: tidy(textOf(el)).slice(0, 40),
    };
  }

  function resolvePicked(doc, desc) {
    if (!doc || !desc) return null;
    if (desc.id) {
      var byId = doc.getElementById(desc.id);
      if (byId && visible(byId)) return closestClickable(byId) || byId;
    }
    if (desc.css) {
      try {
        var nodes = doc.querySelectorAll(desc.css);
        if (nodes.length === 1 && visible(nodes[0])) return closestClickable(nodes[0]) || nodes[0];
        if (nodes.length > 1) {
          for (var i = 0; i < nodes.length; i++) {
            if (visible(nodes[i]) && (!desc.ariaLabel || accName(nodes[i]) === desc.ariaLabel)) {
              return closestClickable(nodes[i]) || nodes[i];
            }
          }
        }
      } catch (_) {
        /* bad selector */
      }
    }
    if (desc.ariaLabel || desc.title) {
      var all = clickables(doc);
      for (var j = 0; j < all.length; j++) {
        if (!visible(all[j])) continue;
        var name = accName(all[j]);
        if ((desc.ariaLabel && name === desc.ariaLabel) || (desc.title && name === desc.title) ||
            (desc.title && (all[j].getAttribute('title') || '') === desc.title)) {
          return all[j];
        }
      }
    }
    if (desc.neighborPlaceholders && desc.neighborPlaceholders.length) {
      var wanted = desc.neighborPlaceholders.map(norm);
      var inputs = findSearchInputs(doc);
      for (var k = 0; k < inputs.length; k++) {
        var ph = norm(inputs[k].getAttribute('placeholder') || '');
        if (wanted.indexOf(ph) !== -1) {
          var near = followingClickable(inputs[k]);
          if (near && visible(near)) return near;
        }
      }
    }
    if (desc.iconClasses && desc.iconClasses.length) {
      var icon = desc.iconClasses.filter(function (c) {
        return SEARCH_ICON_RE.test(c) || REFRESH_ICON_RE.test(c);
      })[0];
      if (icon) {
        try {
          var hits = doc.querySelectorAll('.' + cssEscape(icon));
          for (var m = 0; m < hits.length; m++) {
            var clk = closestClickable(hits[m]);
            if (clk && visible(clk)) return clk;
          }
        } catch (_) {
          /* ignore */
        }
      }
    }
    return null;
  }

  function describePickedForUi(desc) {
    if (!desc) return '';
    if (desc.ariaLabel) return desc.ariaLabel;
    if (desc.title) return desc.title;
    if (desc.text) return desc.text;
    if (desc.id) return '#' + desc.id;
    if (desc.css) return desc.css;
    return 'a picked button';
  }

  function looksLikeOrdersScreen(doc) {
    if (!doc) return false;
    if (findSearchAddressInput(doc)) return true;
    var t = norm((doc.body && (doc.body.innerText || doc.body.textContent)) || '');
    if (!t) return false;
    if (t.indexOf('search address') !== -1 && (t.indexOf('clear filter') !== -1 || t.indexOf('book ' + 'appt') !== -1)) {
      return true;
    }
    return false;
  }

  var api = {
    tidy: tidy,
    norm: norm,
    visible: visible,
    accName: accName,
    isSearchInput: isSearchInput,
    isSearchAddressInput: isSearchAddressInput,
    userIsTypingInSearch: userIsTypingInSearch,
    isUnsafeRefreshTarget: isUnsafeRefreshTarget,
    looksLikeSearchButton: looksLikeSearchButton,
    looksLikeRefreshButton: looksLikeRefreshButton,
    findSearchInputs: findSearchInputs,
    findSearchAddressInput: findSearchAddressInput,
    findSearchButton: findSearchButton,
    findRefreshButton: findRefreshButton,
    followingClickable: followingClickable,
    describeElement: describeElement,
    resolvePicked: resolvePicked,
    describePickedForUi: describePickedForUi,
    looksLikeOrdersScreen: looksLikeOrdersScreen,
    isClickable: isClickable,
    closestClickable: closestClickable,
    SEARCH_PLACEHOLDERS: SEARCH_PLACEHOLDERS,
  };

  root.ARLocate = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
