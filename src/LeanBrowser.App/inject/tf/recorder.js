/**
 * Total Filters — filter-interaction recorder (diagnostics). StandingInRed Studios.
 *
 * When Neil changes filters by hand, we log the elements he touches: tag, role,
 * label text, classes, aria. No personal or order data (order numbers, addresses,
 * postcodes are redacted). Used to tune the applier to the live DOM.
 */
(function (root) {
  'use strict';

  var Safety = root.TFSafety;
  var Parse = root.TFParse;
  if (typeof require === 'function') {
    try { Safety = Safety || require('./safety.js'); } catch (e) {}
    try { Parse = Parse || require('./parse.js'); } catch (e) {}
  }

  var MAX = 50;
  var ORDER_RE = /\b(CPM|ASC|CAMS|JOB|ORD|WO)[- ]?\d{4,}\b/ig;
  var POSTCODE_RE = /\b[A-Z]{1,2}\d[A-Z\d]?\s*\d[A-Z]{2}\b/ig;
  var LONG_NUM_RE = /\b\d{6,}\b/g;

  function tidy(s) { return String(s || '').replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').trim(); }

  function redact(s) {
    return tidy(s)
      .replace(ORDER_RE, '[order]')
      .replace(POSTCODE_RE, '[postcode]')
      .replace(LONG_NUM_RE, '[number]')
      .slice(0, 160);
  }

  function classNames(el) {
    var c = el && el.className;
    if (!c) return '';
    if (typeof c === 'string') return redact(c);
    if (c.baseVal) return redact(c.baseVal);
    return redact(String(c));
  }

  function snapshot(el) {
    if (!el || !el.tagName) return null;
    var aria = {};
    ['label', 'labelledby', 'describedby', 'haspopup', 'expanded', 'pressed', 'checked', 'selected', 'controls', 'owns'].forEach(function (k) {
      var v = el.getAttribute && el.getAttribute('aria-' + k);
      if (v) aria[k] = redact(v);
    });
    var role = (el.getAttribute && el.getAttribute('role')) || '';
    var name = '';
    if (Safety && Safety.descriptorFromElement) {
      var d = Safety.descriptorFromElement(el);
      name = d && d.name ? redact(d.name) : '';
    }
    if (!name) name = redact(el.getAttribute && (el.getAttribute('aria-label') || el.getAttribute('title')) || '');
    var text = redact(el.innerText || el.textContent || '');
    if (text.length > 80) text = text.slice(0, 80);
    return {
      tag: el.tagName.toLowerCase(),
      role: role,
      type: (el.getAttribute && el.getAttribute('type')) || '',
      id: redact(el.id || ''),
      name: name,
      text: text,
      className: classNames(el),
      aria: aria,
      href: '', // never keep href (could contain order ids)
    };
  }

  function inFilterContext(el) {
    if (!el || !el.closest) return false;
    if (el.closest('[data-tf-filter-panel], [data-tf-filter-modal], .tm-filter-panel, .modal, .tm-dropdown, [data-tf-dropdown], [class*="filter"], [id*="filter"]')) return true;
    if (window.TFParse && typeof window.TFParse.isInsideFilterModal === 'function' && window.TFParse.isInsideFilterModal(el)) return true;
    if (window.TFSafety && typeof window.TFSafety.isInFilterUi === 'function' && window.TFSafety.isInFilterUi(el)) return true;
    if (el.closest('table') && !el.closest('[role="listbox"], [role="menu"]')) return false;
    var name = '';
    if (Safety && Safety.descriptorFromElement) {
      var d = Safety.descriptorFromElement(el);
      name = (d && (d.name || d.text)) || '';
    }
    if (Safety && Safety.isFilterFieldName && Safety.isFilterFieldName(name)) return true;
    if (Safety && Safety.isApplyName && Safety.isApplyName(name)) return true;
    // Ancestor text is a weak signal — only if a tight parent looks like a field row.
    var row = el.closest('label, .tm-field, [data-field], [class*="field"]');
    if (row) {
      var t = tidy(row.textContent).slice(0, 40);
      if (/contract|work\s*stream|order\s*status|^team\b/i.test(t)) return true;
    }
    return false;
  }

  function formatLine(ev) {
    var s = ev.snapshot || {};
    var bits = [ev.type, (s.tag || '').toUpperCase()];
    if (s.role) bits.push('role=' + s.role);
    if (s.name) bits.push('"' + s.name + '"');
    else if (s.text) bits.push('"' + s.text + '"');
    if (s.id) bits.push('#' + s.id);
    if (s.className) bits.push('class="' + s.className + '"');
    var aria = s.aria || {};
    Object.keys(aria).forEach(function (k) { bits.push('aria-' + k + '=' + aria[k]); });
    if (ev.kind === 'ignored') bits.push('(ignored non-filter control)');
    return bits.join(' ');
  }

  function create(options) {
    options = options || {};
    var events = [];
    var attached = false;
    var doc = options.document;

    function push(rec) {
      events.push(rec);
      if (events.length > MAX) events = events.slice(-MAX);
      if (typeof options.onChange === 'function') options.onChange(events.slice());
    }

    function onEvent(e) {
      var el = e.target;
      if (!el || !el.tagName) return;
      if (el.closest && el.closest('[data-tf]')) return; // our own UI
      var kind = inFilterContext(el) ? 'filter' : 'ignored';
      // For ignored clicks, keep only a coarse record (no text that might be order data).
      var rec = {
        at: new Date().toISOString(),
        type: e.type,
        kind: kind,
        snapshot: kind === 'filter' ? snapshot(el) : {
          tag: el.tagName.toLowerCase(),
          role: (el.getAttribute && el.getAttribute('role')) || '',
          className: classNames(el),
          name: '',
          text: '',
          id: '',
          aria: {},
        },
      };
      if (kind === 'ignored') {
        // Do not log most ignored clicks — only dangerous-looking actions, so
        // we can show they were left alone.
        var desc = Safety ? Safety.descriptorFromElement(el) : null;
        if (!(Safety && desc && Safety.looksDangerousAction(desc))) return;
        rec.kind = 'ignored';
      }
      push(rec);
    }

    function attach(d) {
      if (attached) return;
      doc = d || doc;
      if (!doc || !doc.addEventListener) return;
      doc.addEventListener('click', onEvent, true);
      doc.addEventListener('change', onEvent, true);
      attached = true;
    }

    function detach() {
      if (!attached || !doc) return;
      doc.removeEventListener('click', onEvent, true);
      doc.removeEventListener('change', onEvent, true);
      attached = false;
    }

    function report(extra) {
      extra = extra || {};
      var lines = [];
      lines.push(('Total Filters ' + (extra.version || '') + ' diagnostics').replace(/\s+/g, ' ').trim());
      if (extra.time) lines.push('Time: ' + extra.time);
      if (extra.page) lines.push('Page: ' + extra.page);
      lines.push('Filter bar found: ' + (extra.foundBar ? 'yes' : 'no'));
      if (extra.raw) lines.push('Current filter bar: ' + redact(extra.raw));
      if (extra.lastApply) {
        lines.push('Last apply: ' + (extra.lastApply.name || '') + ' — ' + (extra.lastApply.ok ? 'matched' : 'mismatched or failed'));
        if (extra.lastApply.detail) lines.push(extra.lastApply.detail);
      }
      var blocks = extra.safetyBlocks || [];
      lines.push('Safety blocks: ' + blocks.length);
      blocks.forEach(function (b, i) {
        lines.push('  ' + (i + 1) + '. ' + (b.reason || '') + ' ' + (b.tag || '') + ' "' + redact(b.name || '') + '"');
      });
      var evs = events.slice();
      var filterEvs = evs.filter(function (e) { return e.kind === 'filter'; });
      lines.push('Recorder: ' + filterEvs.length + ' filter interaction' + (filterEvs.length === 1 ? '' : 's') +
        (evs.length - filterEvs.length ? ', ' + (evs.length - filterEvs.length) + ' ignored non-filter' : ''));
      evs.forEach(function (ev, i) {
        lines.push('  ' + (i + 1) + '. ' + formatLine(ev));
      });
      return lines.join('\n');
    }

    return {
      attach: attach,
      detach: detach,
      events: function () { return events.slice(); },
      clear: function () { events = []; },
      report: report,
      formatLine: formatLine,
      redact: redact,
      snapshot: snapshot,
      inFilterContext: inFilterContext,
    };
  }

  var api = { create: create, redact: redact, formatLine: formatLine, MAX: MAX };
  root.TFRecorder = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
