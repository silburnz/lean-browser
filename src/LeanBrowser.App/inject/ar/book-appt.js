/**
 * Auto Refresh — Book Appt detection and URL extraction. StandingInRed Studios.
 *
 * Identifies "Book Appt" controls in the Book New Appointment column and
 * tries to recover a target URL from href, data-* attributes, inline
 * onclick handlers, a row link, data attributes, or an AngularJS scope
 * id (via the main-world page hook). Does not click the button itself.
 */
(function (root) {
  'use strict';

  var Diag = root.ARDiag;
  if (typeof require === 'function') {
    try { Diag = Diag || require('./diagnostics.js'); } catch (e) { /* optional */ }
  }

  var HEADER_RE = /^\s*book\s+new\s+appointment\s*$/i;
  var BTN_RE = /^\s*book\s*appt\s*$/i;
  var NEIGHBOR_RES = [
    /margin\s*%/i,
    /sat\.?\s*score\s*order/i,
    /sat\.?\s*score\s*op/i,
    /f\/b\s*out/i,
  ];

  function tidy(s) {
    return Diag && Diag.tidy ? Diag.tidy(s) : String(s || '').replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').trim();
  }

  function headerTexts(row) {
    var out = [];
    if (!row) return out;
    var cells = row.cells && row.cells.length ? row.cells : (row.querySelectorAll ? row.querySelectorAll('th, td') : []);
    for (var i = 0; i < cells.length; i++) {
      out.push(tidy(cells[i].textContent));
    }
    return out;
  }

  function headerRowOf(table) {
    if (!table) return null;
    if (table.tHead && table.tHead.rows && table.tHead.rows.length) return table.tHead.rows[0];
    if (table.rows && table.rows.length) return table.rows[0];
    if (table.querySelector) {
      return table.querySelector('thead tr') || table.querySelector('tr');
    }
    return null;
  }

  function bookColumnIndex(texts) {
    for (var i = 0; i < texts.length; i++) {
      if (HEADER_RE.test(texts[i])) return i;
    }
    return -1;
  }

  function neighborScore(texts) {
    var n = 0;
    for (var i = 0; i < texts.length; i++) {
      for (var j = 0; j < NEIGHBOR_RES.length; j++) {
        if (NEIGHBOR_RES[j].test(texts[i])) {
          n++;
          break;
        }
      }
    }
    return n;
  }

  function findBookTables(doc) {
    if (!doc || !doc.querySelectorAll) return [];
    var tables = doc.querySelectorAll('table');
    var found = [];
    for (var i = 0; i < tables.length; i++) {
      var row = headerRowOf(tables[i]);
      if (!row) continue;
      var texts = headerTexts(row);
      var idx = bookColumnIndex(texts);
      if (idx < 0) continue;
      found.push({
        table: tables[i],
        headerRow: row,
        texts: texts,
        col: idx,
        neighbors: neighborScore(texts),
      });
    }
    found.sort(function (a, b) { return b.neighbors - a.neighbors; });
    return found;
  }

  function cellAt(row, index) {
    if (!row || !row.cells || index < 0) return null;
    return row.cells[index] || null;
  }

  function labelOf(el) {
    if (!el) return '';
    var aria = tidy(el.getAttribute && (el.getAttribute('aria-label') || el.getAttribute('title')) || '');
    if (aria && BTN_RE.test(aria)) return aria;
    return tidy(el.innerText || el.textContent || '');
  }

  function isApptLinkControl(el, hints) {
    if (!el || !el.tagName) return false;
    var tag = el.tagName.toLowerCase();
    var okTag = tag === 'a' || tag === 'button' || tag === 'input' || (el.getAttribute && el.getAttribute('role') === 'button');
    if (!okTag) return false;
    var label = labelOf(el);
    if (!BTN_RE.test(label) && !(tag === 'input' && BTN_RE.test(el.value || ''))) return false;
    if (!hints || !hints.requireColumn) return true;
    var cell = el.closest && el.closest('td, th');
    if (!cell) return false;
    var table = cell.closest && cell.closest('table');
    if (!table) return false;
    var row = headerRowOf(table);
    var idx = bookColumnIndex(headerTexts(row));
    if (idx < 0) return false;
    return cell === cellAt(cell.parentElement, idx) || (cell.cellIndex === idx);
  }

  function findApptLinkFromEvent(target, doc) {
    if (!target) return null;
    var n = target;
    for (var i = 0; i < 6 && n; i++) {
      if (isApptLinkControl(n, { requireColumn: false })) {
        var cell = n.closest && n.closest('td, th');
        var table = cell && cell.closest && cell.closest('table');
        if (table) {
          var idx = bookColumnIndex(headerTexts(headerRowOf(table)));
          if (idx >= 0 && cell && cell.cellIndex !== idx && cell !== cellAt(cell.parentElement, idx)) {
            n = n.parentElement;
            continue;
          }
        }
        return n;
      }
      n = n.parentElement;
    }
    return null;
  }

  var URL_FROM_JS = [
    /(?:window\.open|open)\(\s*['"]([^'"]+)['"]/i,
    /(?:location\.assign|location\.replace)\(\s*['"]([^'"]+)['"]/i,
    /(?:(?:window|document|self|top)\.)?location(?:\.href)?\s*=\s*['"]([^'"]+)['"]/i,
    /href\s*=\s*['"]([^'"]+)['"]/i,
  ];

  var DATA_KEYS = ['data-url', 'data-href', 'data-link', 'data-target-url', 'data-navigate', 'data-navigation-url', 'data-action-url'];

  function isUsableUrl(raw) {
    if (!raw) return false;
    var s = String(raw).trim();
    if (!s || s === '#' || s === '#!') return false;
    var lower = s.toLowerCase();
    if (lower.indexOf('javascript:') === 0) return false;
    if (lower.indexOf('vbscript:') === 0) return false;
    if (lower.indexOf('data:') === 0) return false;
    if (lower.indexOf('about:') === 0) return false;
    return true;
  }

  function resolveUrl(raw, base) {
    if (!isUsableUrl(raw)) return null;
    try {
      var u = new URL(String(raw).trim(), base || undefined);
      if (u.protocol !== 'http:' && u.protocol !== 'https:' && u.protocol !== 'file:') return null;
      return u.href;
    } catch (_) {
      return null;
    }
  }

  function urlsFromScript(code) {
    var s = String(code || '');
    var out = [];
    for (var i = 0; i < URL_FROM_JS.length; i++) {
      var re = new RegExp(URL_FROM_JS[i].source, 'gi');
      var m;
      while ((m = re.exec(s))) {
        if (m[1]) out.push(m[1]);
      }
    }
    return out;
  }

  function extractUrl(el, base) {
    if (!el) return { url: null, source: null };
    var href = '';
    try {
      if (el.getAttribute) href = el.getAttribute('href') || '';
      if (!href && el.href && el.tagName && el.tagName.toLowerCase() === 'a') href = String(el.href);
    } catch (_) {
      href = '';
    }
    var resolved = resolveUrl(href, base);
    if (resolved) return { url: resolved, source: 'href' };

    if (el.getAttribute) {
      var formaction = el.getAttribute('formaction') || '';
      resolved = resolveUrl(formaction, base);
      if (resolved) return { url: resolved, source: 'formaction' };
      for (var i = 0; i < DATA_KEYS.length; i++) {
        resolved = resolveUrl(el.getAttribute(DATA_KEYS[i]), base);
        if (resolved) return { url: resolved, source: DATA_KEYS[i] };
      }
      var onclick = el.getAttribute('onclick') || '';
      var fromJs = urlsFromScript(onclick);
      for (var j = 0; j < fromJs.length; j++) {
        resolved = resolveUrl(fromJs[j], base);
        if (resolved) return { url: resolved, source: 'onclick' };
      }
    }

    var form = el.form || (el.closest && el.closest('form'));
    if (form) {
      var action = form.getAttribute && form.getAttribute('action');
      resolved = resolveUrl(action, base);
      if (resolved && (form.method || 'get').toLowerCase() === 'get') {
        return { url: resolved, source: 'form-action' };
      }
    }
    return { url: null, source: null };
  }

  function classify(el, base) {
    var extracted = extractUrl(el, base);
    if (extracted.url) {
      var kind = extracted.source === 'href' ? 'link' : 'js-nav';
      return { kind: kind, url: extracted.url, source: extracted.source };
    }
    return { kind: 'no-url', url: null, source: null };
  }

  var INTERNAL_ID_RE = /^\d{1,18}$/;
  var GUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  var DISPLAY_ORDER_RE = /^(CPM|ASC|CAMS|JOB|ORD|WO)[- ]?\d{4,}$/i;
  var DATA_ID_ATTRS = [
    'data-id', 'data-order-id', 'data-orderid', 'data-orderId',
    'data-order-Id', 'data-orderid', 'data-entity-id',
  ];

  function isInternalOrderId(val) {
    if (val == null || val === '') return null;
    if (typeof val === 'number' && isFinite(val) && val > 0 && Math.floor(val) === val) {
      return String(val);
    }
    var s = String(val).trim();
    if (DISPLAY_ORDER_RE.test(s)) return null;
    if (INTERNAL_ID_RE.test(s)) return s;
    if (GUID_RE.test(s)) return s;
    return null;
  }

  function rowOf(el) {
    if (!el || !el.closest) return null;
    return el.closest('tr, [role="row"]');
  }

  function idsFromHref(href) {
    var s = String(href || '');
    var out = [];
    var patterns = [
      /vieworder\.aspx(?:\?|[^#]*&)id=([^&#]+)/i,
      /(?:CombinedDashboard\.aspx)?#\/order\/([^/?#]+)\/?/i,
    ];
    for (var i = 0; i < patterns.length; i++) {
      var m = s.match(patterns[i]);
      if (!m || !m[1]) continue;
      var id = isInternalOrderId(decodeURIComponent(m[1]));
      if (id) out.push({ id: id, source: i === 0 ? 'vieworder-link' : 'hash-order-link', href: s });
    }
    return out;
  }

  function extractOrderIdFromRow(row) {
    if (!row || !row.querySelectorAll) return { id: null, source: null, links: [] };
    var links = [];
    var anchors = row.querySelectorAll('a[href]');
    for (var i = 0; i < anchors.length; i++) {
      var href = '';
      try {
        href = anchors[i].getAttribute('href') || anchors[i].href || '';
      } catch (_) {
        href = '';
      }
      if (href) links.push(href);
      var found = idsFromHref(href);
      if (found.length) {
        return { id: found[0].id, source: found[0].source, links: links };
      }
    }
    return { id: null, source: null, links: links };
  }

  function extractOrderIdFromData(el, row) {
    var nodes = [];
    if (el) nodes.push(el);
    if (el && el.closest) {
      var cell = el.closest('td, th, [role="cell"], [role="gridcell"]');
      if (cell) nodes.push(cell);
    }
    if (row) nodes.push(row);
    for (var i = 0; i < nodes.length; i++) {
      var node = nodes[i];
      if (!node || !node.getAttribute) continue;
      for (var j = 0; j < DATA_ID_ATTRS.length; j++) {
        var id = isInternalOrderId(node.getAttribute(DATA_ID_ATTRS[j]));
        if (id) return { id: id, source: DATA_ID_ATTRS[j] };
      }
      if (node.dataset) {
        var keys = ['id', 'orderId', 'orderid', 'orderID', 'entityId'];
        for (var k = 0; k < keys.length; k++) {
          if (node.dataset[keys[k]]) {
            var did = isInternalOrderId(node.dataset[keys[k]]);
            if (did) return { id: did, source: 'dataset.' + keys[k] };
          }
        }
      }
    }
    return { id: null, source: null };
  }

  function currentReturnUrl(loc) {
    var l = loc || (typeof location !== 'undefined' ? location : null);
    if (!l) return '';
    return String(l.pathname || '') + String(l.search || '') + String(l.hash || '');
  }

  function buildBookAppointmentUrl(orderId, options) {
    options = options || {};
    if (!isInternalOrderId(orderId) && !(options.allowAnyId && orderId)) return null;
    var id = String(orderId).trim();
    var ret = options.returnUrl != null ? options.returnUrl : currentReturnUrl(options.location);
    var encodedRet = encodeURIComponent(ret);
    var encodedId = encodeURIComponent(id);
    var template = options.template || options.bookAppointmentUrl || '';
    var base = options.base || (options.location && options.location.href) || (typeof location !== 'undefined' ? location.href : '');
    var path = null;
    if (template && /\{0\}/.test(template) && !/\{2\}/.test(template)) {
      path = String(template).replace(/\{0\}/g, encodedId);
      if (/\{1\}/.test(path)) path = path.replace(/\{1\}/g, encodedRet);
      else if (ret && !/[?&]returnurl=/i.test(path)) {
        path += (path.indexOf('?') >= 0 ? '&' : '?') + 'returnurl=' + encodedRet;
      }
    }
    if (!path) {
      var dir = '/';
      try {
        dir = new URL(base).pathname.replace(/[^/]*$/, '');
      } catch (_) {
        dir = '/';
      }
      path = dir + 'bookappointment.aspx?id=' + encodedId + '&returnurl=' + encodedRet;
    }
    return resolveUrl(path, base);
  }

  function ngClickOf(el) {
    if (!el || !el.getAttribute) return '';
    return el.getAttribute('ng-click') || el.getAttribute('data-ng-click') || '';
  }

  var api = {
    findBookTables: findBookTables,
    isApptLinkControl: isApptLinkControl,
    findApptLinkFromEvent: findApptLinkFromEvent,
    extractUrl: extractUrl,
    classify: classify,
    resolveUrl: resolveUrl,
    isUsableUrl: isUsableUrl,
    headerTexts: headerTexts,
    bookColumnIndex: bookColumnIndex,
    isInternalOrderId: isInternalOrderId,
    idsFromHref: idsFromHref,
    rowOf: rowOf,
    extractOrderIdFromRow: extractOrderIdFromRow,
    extractOrderIdFromData: extractOrderIdFromData,
    currentReturnUrl: currentReturnUrl,
    buildBookAppointmentUrl: buildBookAppointmentUrl,
    ngClickOf: ngClickOf,
  };

  root.ARApptLink = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
