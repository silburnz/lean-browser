/**
 * Total Filters — applies a preset to the live Filter modal. StandingInRed Studios.
 *
 * Opens the toolbar Filter button (Bootstrap modal titled Filter). Each row has
 * Field and Operation <select>s and a custom AngularJS Value(s) multi-select
 * (vm.selection / vm.toggleSelection). Preferred path: a MAIN-world hook that
 * talks to Angular. Fallback: click tags, the caret, and dropdown options.
 * Then click OK and re-parse the summary bar.
 */
(function (root) {
  'use strict';

  var Parse = root.TFParse;
  var Safety = root.TFSafety;
  if (typeof require === 'function') {
    try { Parse = Parse || require('./parse.js'); } catch (e) {}
    try { Safety = Safety || require('./safety.js'); } catch (e) {}
  }

  var ctxPanel = { inFilterPanel: true };

  function tidy(s) { return Parse.tidy(s); }
  function visible(el) { return Parse.visible(el); }

  function sleep(ms) { return new Promise(function (r) { setTimeout(r, ms); }); }

  async function waitFor(fn, ms, step) {
    var t0 = Date.now();
    var last;
    while (Date.now() - t0 < (ms || 2000)) {
      last = fn();
      if (last) return last;
      await sleep(step || 50);
    }
    return last || null;
  }

  function accName(el) {
    if (!el) return '';
    var n = tidy(el.getAttribute && (el.getAttribute('aria-label') || el.getAttribute('title')) || '');
    if (n) return n;
    return tidy(el.innerText || el.textContent || '');
  }

  function ensureHook(doc) {
    if (!doc || !doc.documentElement) return;
    if (doc.documentElement.getAttribute('data-tf-hook') === '1') return;
    if (typeof chrome === 'undefined' || !chrome.runtime || !chrome.runtime.getURL) return;
    try {
      var s = doc.createElement('script');
      s.src = chrome.runtime.getURL('page-hook.js');
      s.onload = function () { if (s.parentNode) s.remove(); };
      (doc.head || doc.documentElement).appendChild(s);
      doc.documentElement.setAttribute('data-tf-hook', '1');
    } catch (e) { /* ignore */ }
  }

  function pageCommand(el, cmd, payload) {
    if (!el) return { ok: false, reason: 'no element' };
    try { el.removeAttribute('data-tf-hook-result'); } catch (e) {}
    try {
      var detail = Object.assign({ cmd: cmd }, payload || {});
      el.dispatchEvent(new CustomEvent('tf-page-command', { bubbles: true, composed: true, detail: detail }));
    } catch (e) {
      return { ok: false, reason: e.message };
    }
    var raw = el.getAttribute && el.getAttribute('data-tf-hook-result');
    if (!raw) return { ok: false, reason: 'no hook result' };
    try { return JSON.parse(raw); } catch (e) { return { ok: false, reason: 'bad hook result' }; }
  }

  async function ensureHookReady(doc) {
    ensureHook(doc);
    var probe = doc.documentElement;
    return !!(await waitFor(function () {
      var r = pageCommand(probe, 'ping');
      return r && r.ok ? r : null;
    }, 1500));
  }

  function findFilterButton(doc) {
    var nodes = doc.querySelectorAll('button, a, [role="button"], input[type="button"], .btn');
    var found = [];
    for (var i = 0; i < nodes.length; i++) {
      var el = nodes[i];
      if (!visible(el)) continue;
      if (el.closest && el.closest('.modal, [role="dialog"], [data-tf-filter-modal]')) continue;
      var name = accName(el);
      if (/^\s*filters?\s*$/i.test(name)) found.push(el);
    }
    return found[0] || null;
  }

  async function ensureModalOpen(doc) {
    // If the Filter modal is already on screen, use it. Do not click the
    // toolbar Filter button again — on the live app that can close the modal.
    var modal = Parse.findFilterModal(doc);
    if (modal) return modal;
    var btn = findFilterButton(doc);
    if (!btn) return null;
    if (!Safety.allow(btn, {})) {
      Safety.recordBlock(btn, 'Filter button blocked');
      return null;
    }
    Safety.safeActivate(btn, {});
    return await waitFor(function () {
      return Parse.findFilterModal(doc);
    }, 3500);
  }

  function findModalButton(modal, re) {
    if (!modal) return null;
    var nodes = modal.querySelectorAll('button, a, [role="button"], input[type="button"], input[type="submit"], .btn');
    var found = [];
    for (var i = 0; i < nodes.length; i++) {
      var el = nodes[i];
      if (!visible(el)) continue;
      var name = accName(el);
      if (re.test(name)) found.push(el);
    }
    if (!found.length) return null;
    var footer = found.filter(function (el) { return el.closest && el.closest('.modal-footer, .modal-body, [class*="footer"]'); });
    return (footer[0] || found[0]);
  }

  function dataRows(modal) {
    var out = [];
    var rows = modal.querySelectorAll('table tbody tr, table tr, [data-tf-filter-row]');
    for (var i = 0; i < rows.length; i++) {
      var row = rows[i];
      if (row.parentElement && row.parentElement.tagName === 'THEAD') continue;
      if (row.closest && row.closest('thead')) continue;
      if (!row.querySelector('select')) continue;
      out.push(row);
    }
    return out;
  }

  function selectedLabel(sel) {
    if (!sel) return '';
    var opt = sel.options && sel.options[sel.selectedIndex];
    return tidy((opt && (opt.text || opt.label || opt.textContent || opt.value)) || sel.value || '');
  }

  function rowFieldKey(row) {
    var sel = row.querySelector('select');
    return Parse.fieldKeyFromLabel(selectedLabel(sel));
  }

  function isBlankRow(row) {
    return !rowFieldKey(row);
  }

  function valuesCell(row) {
    return row.querySelector('td:nth-child(3), .values-cell, [data-tf-values]') || row;
  }

  async function setNativeSelect(sel, wanted) {
    if (!sel || !wanted) return false;
    var hook = pageCommand(sel, 'setSelect', { value: wanted });
    if (hook && hook.ok) return true;
    for (var i = 0; i < (sel.options || []).length; i++) {
      var opt = sel.options[i];
      var label = tidy(opt.text || opt.label || opt.textContent || opt.value || '');
      if (Parse.looseEqual(label, wanted) || Parse.looseEqual(opt.value, wanted)) {
        sel.value = opt.value;
        opt.selected = true;
        try { sel.dispatchEvent(new Event('input', { bubbles: true })); } catch (e) {}
        try { sel.dispatchEvent(new Event('change', { bubbles: true })); } catch (e2) {}
        pageCommand(sel, 'notify');
        return true;
      }
    }
    return false;
  }

  async function ensureRow(modal, key, title) {
    var existing = dataRows(modal).filter(function (r) { return rowFieldKey(r) === key; })[0];
    if (existing) return existing;
    var rows = dataRows(modal);
    var blank = null;
    for (var i = rows.length - 1; i >= 0; i--) {
      if (isBlankRow(rows[i])) { blank = rows[i]; break; }
    }
    if (!blank) return null;
    var sel = blank.querySelector('select');
    if (!sel) return null;
    if (!(await setNativeSelect(sel, title))) return null;
    await waitFor(function () { return rowFieldKey(blank) === key ? blank : null; }, 1500);
    await waitFor(function () {
      return dataRows(modal).some(function (r) { return r !== blank && isBlankRow(r); }) ? true : null;
    }, 1500);
    return rowFieldKey(blank) === key ? blank : null;
  }

  function readCellValues(cell) {
    return Parse ? (function () {
      // Reuse modal tag reader by wrapping a fake row is heavy; call the same selectors.
      var fake = { querySelector: function (s) { return s.indexOf('select[multiple]') >= 0 ? cell.querySelector(s) : cell.querySelector(s); }, querySelectorAll: function (s) { return cell.querySelectorAll(s); } };
      // parse.js readTagValues is not exported. Duplicate a short reader:
      return readTags(cell);
    })() : readTags(cell);
  }

  function readTags(cell) {
    var out = [], seen = {};
    if (!cell) return out;
    var tags = cell.querySelectorAll('span.btn, span.btn-primary, [ng-click*="toggleSelection"], [ng-repeat*="selection"], .tag, .badge');
    for (var i = 0; i < tags.length; i++) {
      if (tags[i].closest && tags[i].closest('.dropdown-menu, [data-tf-dropdown]')) continue;
      var clone = tags[i].cloneNode(true);
      var extras = clone.querySelectorAll('button, i, .glyphicon, [class*="remove"]');
      for (var x = 0; x < extras.length; x++) extras[x].remove();
      var v = tidy(clone.textContent);
      if (!v || /^[×x✕✖]$/i.test(v)) continue;
      var k = Parse.looseKey(v);
      if (seen[k]) continue;
      seen[k] = true;
      out.push(v);
    }
    var multi = cell.querySelector('select[multiple]');
    if (multi) {
      for (var j = 0; j < multi.options.length; j++) {
        if (!multi.options[j].selected) continue;
        var lab = tidy(multi.options[j].text || multi.options[j].value || '');
        var k2 = Parse.looseKey(lab);
        if (lab && !seen[k2]) { seen[k2] = true; out.push(lab); }
      }
    }
    return out;
  }

  function valuesMatch(actual, wanted) {
    if (actual.length !== wanted.length) return false;
    return wanted.every(function (w) {
      return actual.some(function (a) { return Parse.looseEqual(a, w); });
    });
  }

  async function clearTagsByClick(cell, ctx) {
    for (var n = 0; n < 40; n++) {
      var tags = Array.prototype.slice.call(cell.querySelectorAll('span.btn, span.btn-primary, [ng-click*="toggleSelection"]'));
      tags = tags.filter(function (el) {
        return visible(el) && !(el.closest && el.closest('.dropdown-menu, [data-tf-dropdown]'));
      });
      if (!tags.length) return;
      if (!Safety.safeActivate(tags[0], ctx)) return;
      await sleep(40);
    }
  }

  function findOpenOptions(doc, cell) {
    var roots = [];
    if (cell) roots.push(cell);
    var menus = doc.querySelectorAll('.dropdown-menu, [data-tf-dropdown], [class*="dropdown-menu"], .select2-results, .ui-select-choices');
    for (var i = 0; i < menus.length; i++) {
      if (visible(menus[i])) roots.push(menus[i]);
    }
    var opts = [];
    roots.forEach(function (root) {
      var nodes = root.querySelectorAll('a, li, button, [role="option"], [role="menuitem"], [ng-click*="toggleSelection"], [data-tf-option], .dropdown-item');
      for (var j = 0; j < nodes.length; j++) {
        var el = nodes[j];
        if (!visible(el)) continue;
        if (el.closest && el.closest('span.btn-primary') && !el.closest('.dropdown-menu, [data-tf-dropdown]')) continue;
        var t = tidy(el.innerText || el.textContent);
        if (!t || t.length > 200) continue;
        opts.push(el);
      }
    });
    return opts;
  }

  function findCaret(cell) {
    if (!cell) return null;
    var nodes = cell.querySelectorAll('button, a, [role="button"], .caret, .glyphicon-chevron-down, .dropdown-toggle, [data-tf-caret]');
    for (var i = 0; i < nodes.length; i++) {
      var el = nodes[i];
      if (!visible(el)) continue;
      if (el.matches && (el.matches('span.btn, span.btn-primary, [ng-repeat*="selection"]'))) continue;
      if (el.closest && el.closest('span.btn-primary, [ng-repeat*="selection"]') && !el.classList.contains('caret')) continue;
      return el;
    }
    return cell.querySelector('.dropdown-toggle, [data-tf-caret]') || null;
  }

  async function addValueByClick(doc, cell, wanted, ctx) {
    var caret = findCaret(cell);
    if (caret) Safety.safeActivate(caret, ctx);
    else Safety.safeActivate(cell, ctx);
    var opt = await waitFor(function () {
      var opts = findOpenOptions(doc, cell);
      for (var i = 0; i < opts.length; i++) {
        var clone = opts[i].cloneNode(true);
        var extras = clone.querySelectorAll('i, .glyphicon, button');
        for (var x = 0; x < extras.length; x++) extras[x].remove();
        if (Parse.looseEqual(tidy(clone.textContent), wanted)) return opts[i];
      }
      return null;
    }, 1500);
    if (!opt) return false;
    if (!Safety.safeActivate(opt, Object.assign({}, ctx, { wantedNames: [wanted] }))) return false;
    await sleep(40);
    return readTags(cell).some(function (v) { return Parse.looseEqual(v, wanted); });
  }

  async function setValues(doc, row, wanted, ctx) {
    var cell = valuesCell(row);
    var hookEl = cell.querySelector('[ng-click*="toggleSelection"], span.btn-primary, .values-widget, [data-tf-values-widget], select[multiple]') || cell;
    var hook = pageCommand(hookEl, 'setSelection', { values: wanted });
    if (hook && hook.ok && valuesMatch(readTags(cell), wanted)) return { ok: true, via: 'toggleSelection' };
    // Fallback: click tags off, then pick options from the caret list.
    await clearTagsByClick(cell, ctx);
    var missing = [];
    for (var i = 0; i < wanted.length; i++) {
      var already = readTags(cell).some(function (v) { return Parse.looseEqual(v, wanted[i]); });
      if (already) continue;
      var added = await addValueByClick(doc, cell, wanted[i], ctx);
      if (!added) missing.push(wanted[i]);
    }
    return { ok: missing.length === 0 && valuesMatch(readTags(cell), wanted), missing: missing, via: 'clicks' };
  }

  function rowRemoveButton(row) {
    var cells = row.querySelectorAll('td');
    if (!cells.length) return null;
    var last = cells[cells.length - 1];
    if (last === valuesCell(row) && cells.length < 4) return null;
    var btns = last.querySelectorAll('button, a, [role="button"]');
    for (var i = 0; i < btns.length; i++) {
      if (btns[i].closest && btns[i].closest('span.btn-primary, [ng-repeat*="selection"], .values-cell, .values-widget')) continue;
      return btns[i];
    }
    return null;
  }

  async function removeUnwantedRows(modal, wantedKeys, ctx) {
    for (var n = 0; n < 20; n++) {
      var extra = dataRows(modal).filter(function (r) {
        var key = rowFieldKey(r);
        return key && wantedKeys.indexOf(key) < 0;
      })[0];
      if (!extra) return;
      var btn = rowRemoveButton(extra);
      if (!btn) return;
      if (!Safety.safeActivate(btn, ctx)) return;
      await sleep(60);
    }
  }

  async function clickReset(modal, ctx) {
    var btn = findModalButton(modal, /^\s*reset\s*$/i);
    if (!btn) return false;
    if (!Safety.safeActivate(btn, ctx)) return false;
    await waitFor(function () {
      var rows = dataRows(modal);
      var filled = rows.filter(function (r) { return !isBlankRow(r); });
      return filled.length === 0 ? true : null;
    }, 1500);
    return true;
  }

  async function applyPreset(doc, preset, opts) {
    opts = opts || {};
    Safety.clearBlocks();
    var result = {
      ok: false, foundPanel: false, foundBar: false, foundModal: false,
      fields: {}, errors: [], rawBefore: '', rawAfter: '',
      comparison: null, safetyBlocks: [],
    };
    if (!doc) { result.errors.push('no document'); return result; }

    await ensureHookReady(doc);
    result.rawBefore = Parse.findFilterText(doc) || '';
    result.foundBar = !!result.rawBefore;

    var modal = await ensureModalOpen(doc);
    result.foundModal = !!modal;
    result.foundPanel = result.foundModal;
    if (!result.foundModal) {
      result.errors.push('Could not find Totalmobile filter controls (looked for the Filter toolbar button and a Filter modal with Field / Operation / Value(s) rows).');
      result.safetyBlocks = Safety.takeBlocks();
      return result;
    }

    var norm = Parse.normalizeFields(preset.fields || {});
    var wantedKeys = ['contract', 'workStream', 'status', 'team'].filter(function (k) {
      return norm[k] && norm[k].items && norm[k].items.length;
    });

    await clickReset(modal, ctxPanel);
    await removeUnwantedRows(modal, wantedKeys, ctxPanel);

    for (var i = 0; i < wantedKeys.length; i++) {
      var key = wantedKeys[i];
      var spec = norm[key];
      var title = Parse.fieldTitle(key);
      var out = { key: key, ok: false, missing: [], notes: [] };
      try {
        var row = await ensureRow(modal, key, title);
        if (!row) {
          out.notes.push('could not find or create a ' + title + ' row');
          result.fields[key] = out;
          continue;
        }
        var selects = row.querySelectorAll('select');
        if (selects[1]) {
          if (!(await setNativeSelect(selects[1], spec.operation))) {
            out.notes.push('could not set Operation to ' + spec.operation);
          }
        }
        var vals = await setValues(doc, row, spec.values, Object.assign({}, ctxPanel, { wantedNames: spec.values }));
        out.missing = vals.missing || [];
        out.via = vals.via;
        out.ok = !!vals.ok && !out.notes.length;
        if (!out.ok && out.missing.length) out.notes.push('missing values: ' + out.missing.join(', '));
      } catch (e) {
        out.notes.push(e.message);
      }
      result.fields[key] = out;
    }

    await removeUnwantedRows(modal, wantedKeys, ctxPanel);

    var okBtn = findModalButton(modal, /^\s*(ok|okay)\s*$/i);
    if (!okBtn) {
      result.errors.push('No OK button found in the Filter modal.');
    } else if (!Safety.safeActivate(okBtn, ctxPanel)) {
      result.errors.push('OK button was blocked by the safety gate');
    } else {
      await sleep(opts.applyWait || 200);
      await waitFor(function () {
        return Parse.findFilterModal(doc) ? null : true;
      }, opts.verifyWait || 2500);
      await waitFor(function () {
        var text = Parse.findFilterText(doc);
        return text && text !== result.rawBefore ? text : null;
      }, opts.verifyWait || 2500);
    }

    result.rawAfter = Parse.findFilterText(doc) || '';
    result.foundBar = !!result.rawAfter;
    var parsed = result.rawAfter ? Parse.parseFilterText(result.rawAfter) : Parse.parseFromDocument(doc);
    result.comparison = Parse.compareFields(preset.fields, parsed || { fields: {} });
    result.ok = !!(result.comparison && result.comparison.ok);
    result.safetyBlocks = Safety.takeBlocks();
    return result;
  }

  var api = {
    applyPreset: applyPreset,
    ensureModalOpen: ensureModalOpen,
    findFilterButton: findFilterButton,
    findFilterModal: function (doc) { return Parse.findFilterModal(doc); },
    findFilterPanel: function (doc) { return Parse.findFilterModal(doc); },
    findFieldRoot: function (modal, key) {
      if (!modal) return null;
      var rows = dataRows(modal);
      for (var i = 0; i < rows.length; i++) {
        if (rowFieldKey(rows[i]) === key) return rows[i].querySelector('select');
      }
      return null;
    },
    ensureHook: ensureHook,
    pageCommand: pageCommand,
  };
  root.TFApply = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
