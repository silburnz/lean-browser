/**
 * Total Filters — parse and compare Totalmobile filters (pure). StandingInRed Studios.
 *
 * The summary bar looks like:
 *   Contract : A, B | Work stream : X | Order status : New | Team : Not Y, Not Z
 * The Filter modal has rows of Field, Operation (Equals / Not Equals) and Value(s)
 * tags, without a "Not " prefix on each team name.
 */
(function (root) {
  'use strict';

  var LABELS = [
    { key: 'contract', re: /Contract\s*:/i, title: 'Contract' },
    { key: 'workStream', re: /Work\s*streams?\s*:/i, title: 'Work stream' },
    { key: 'status', re: /Order\s*status\s*:/i, title: 'Order status' },
    { key: 'team', re: /Team\s*:/i, title: 'Team' },
  ];

  var FIELD_NAMES = [
    { key: 'contract', re: /^\s*contracts?\s*$/i, title: 'Contract' },
    { key: 'workStream', re: /^\s*work\s*streams?\s*$/i, title: 'Work stream' },
    { key: 'status', re: /^\s*order\s*status\s*$/i, title: 'Order status' },
    { key: 'team', re: /^\s*teams?\s*$/i, title: 'Team' },
  ];

  var FRIENDLY = {
    'Responsive Electrical': 'Responsive Electrical Work',
    'Cyclical - MVHR': 'MVHR Servicing',
  };

  var PLACEHOLDER_NAME = /^(not in use|n\/?a|none|unused|tbc|tbd|unassigned|\s*)$/i;

  function tidy(s) {
    return String(s || '').replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').trim();
  }

  function stripPipes(s) {
    return tidy(String(s || '')).replace(/^\|+/g, '').replace(/\|+$/g, '').trim();
  }

  /** Case-insensitive key that ignores hyphens, punctuation and extra spaces. */
  function looseKey(s) {
    return tidy(s)
      .toLowerCase()
      .replace(/[\u2010-\u2015\u2212]/g, '-')
      .replace(/[^a-z0-9]+/g, ' ')
      .replace(/\s+/g, ' ')
      .trim();
  }

  function looseEqual(a, b) {
    var ka = looseKey(a);
    var kb = looseKey(b);
    return !!ka && ka === kb;
  }

  function friendlyName(workStream, fallback) {
    var ws = tidy(workStream);
    return FRIENDLY[ws] || fallback || ws || 'Untitled preset';
  }

  function fieldTitle(key) {
    var hit = FIELD_NAMES.filter(function (f) { return f.key === key; })[0];
    return (hit && hit.title) || key;
  }

  function fieldKeyFromLabel(text) {
    var t = tidy(text).replace(/[:…]+$/, '');
    for (var i = 0; i < FIELD_NAMES.length; i++) {
      if (FIELD_NAMES[i].re.test(t)) return FIELD_NAMES[i].key;
    }
    return null;
  }

  function normalizeOp(raw) {
    var t = looseKey(raw);
    if (!t) return 'Equals';
    if (/^(not equals|not equal|not equal to|does not equal|is not|not|ne|neq)$/.test(t) || t.indexOf('not equal') >= 0) {
      return 'Not Equals';
    }
    return 'Equals';
  }

  function isNotEquals(op) {
    return normalizeOp(op) === 'Not Equals';
  }

  function asItem(x) {
    if (x == null) return null;
    if (typeof x === 'string') {
      var text = tidy(x);
      if (!text) return null;
      var excluded = /^not\s+/i.test(text);
      return { value: excluded ? tidy(text.replace(/^not\s+/i, '')) : text, not: excluded };
    }
    var v = tidy(x.value || x.raw || '');
    if (!v) return null;
    return { value: v, not: !!(x.not || x.excluded) };
  }

  /**
   * Canonical field: { operation: 'Equals'|'Not Equals', items: [{value, not}] }.
   * Accepts an array of items, a { operation, values } object, or a tagged array.
   */
  function normalizeField(raw) {
    if (!raw) return { operation: 'Equals', items: [] };
    var operation = null;
    var list = [];
    if (Array.isArray(raw)) {
      list = raw;
      operation = raw.operation || null;
    } else if (typeof raw === 'object') {
      operation = raw.operation || raw.op || null;
      list = raw.values || raw.items || raw.list || [];
    }
    var items = (list || []).map(asItem).filter(Boolean);
    if (!operation) {
      var flagged = items.length && items.every(function (i) { return i.not; });
      operation = flagged ? 'Not Equals' : 'Equals';
    }
    operation = normalizeOp(operation);
    // Field-level Not Equals: values are plain names, not "Not " prefixes.
    if (isNotEquals(operation)) {
      items = items.map(function (i) { return { value: i.value, not: false }; });
    }
    return { operation: operation, items: items, values: items.map(function (i) { return i.value; }) };
  }

  function normalizeFields(fields) {
    fields = fields || {};
    var out = {};
    ['contract', 'workStream', 'status', 'team'].forEach(function (key) {
      out[key] = normalizeField(fields[key]);
    });
    return out;
  }

  function splitByLabels(text) {
    var s = tidy(text);
    var hits = [];
    LABELS.forEach(function (lab) {
      var m = lab.re.exec(s);
      if (m) hits.push({ key: lab.key, at: m.index, end: m.index + m[0].length });
    });
    hits.sort(function (a, b) { return a.at - b.at; });
    var out = { contract: '', workStream: '', status: '', team: '' };
    for (var i = 0; i < hits.length; i++) {
      var stop = i + 1 < hits.length ? hits[i + 1].at : s.length;
      out[hits[i].key] = stripPipes(s.slice(hits[i].end, stop));
    }
    return out;
  }

  function splitCommaList(raw) {
    return stripPipes(raw).split(',').map(function (x) { return tidy(x); }).filter(Boolean);
  }

  function parseTeamItem(raw) {
    var text = tidy(raw);
    var excluded = /^not\s+/i.test(text);
    var rest = excluded ? tidy(text.replace(/^not\s+/i, '')) : text;
    var name = null;
    var team = rest;
    var m = /^(.*?)\s*\(([^)]+)\)\s*$/.exec(rest);
    if (m) {
      team = tidy(m[1]);
      var inside = tidy(m[2]);
      if (inside && !PLACEHOLDER_NAME.test(inside)) name = inside;
    }
    return { raw: text, value: rest, team: team, excluded: excluded, not: excluded, name: name };
  }

  function itemsFromList(raw, asTeam) {
    return splitCommaList(raw).map(function (part) {
      if (asTeam) return parseTeamItem(part);
      var excluded = /^not\s+/i.test(part);
      var value = excluded ? tidy(part.replace(/^not\s+/i, '')) : part;
      return { raw: part, value: value, not: excluded, excluded: excluded };
    });
  }

  function parseFilterText(text, opts) {
    opts = opts || {};
    var parts = splitByLabels(text);
    var contracts = itemsFromList(parts.contract, false);
    var workStream = itemsFromList(parts.workStream, false);
    var status = itemsFromList(parts.status, false);
    var teams = itemsFromList(parts.team, true);
    var wsLabel = workStream.length ? workStream.map(function (i) { return i.value; }).join(', ') : '';
    var fields = {
      contract: contracts,
      workStream: workStream,
      status: status,
      team: teams,
    };
    return {
      workStream: wsLabel,
      displayName: friendlyName(wsLabel, opts.displayName),
      status: status.length ? status.map(function (i) { return i.value; }).join(', ') : '',
      contracts: contracts.map(function (i) { return i.value; }),
      teams: teams,
      fields: fields,
      raw: tidy(text),
    };
  }

  function looksLikeFilterText(text) {
    var s = String(text || '');
    return /Contract\s*:/i.test(s) && /Work\s*streams?\s*:/i.test(s);
  }

  function findFilterText(doc) {
    if (!doc || !doc.body) return '';
    var best = '';
    var nodes = doc.querySelectorAll('body *');
    for (var i = 0; i < nodes.length; i++) {
      var el = nodes[i];
      if (el.closest && (el.closest('table') || el.closest('.modal') || el.closest('[data-tf-filter-modal]') || el.closest('[data-tf]') || el.closest('script') || el.closest('style'))) continue;
      var t = tidy(el.innerText || el.textContent || '');
      if (!looksLikeFilterText(t)) continue;
      if (!best || t.length < best.length) best = t;
    }
    if (!best && looksLikeFilterText(doc.body.innerText || '')) best = tidy(doc.body.innerText || '');
    return best;
  }

  function computedStyle(el) {
    try {
      var view = el.ownerDocument && el.ownerDocument.defaultView;
      return (view && view.getComputedStyle) ? view.getComputedStyle(el) : null;
    } catch (e) { return null; }
  }

  function visible(el) {
    if (!el) return false;
    if (el.hidden) return false;
    if (el.getAttribute && el.getAttribute('aria-hidden') === 'true') return false;
    var st = computedStyle(el);
    if (st && (st.display === 'none' || st.visibility === 'hidden')) return false;
    if (typeof el.getClientRects === 'function' && el.getClientRects().length === 0 && st && st.position !== 'fixed') {
      if (!(el.offsetWidth || el.offsetHeight)) return false;
    }
    return true;
  }

  /**
   * Whether a Bootstrap (or similar) modal is actually on screen.
   * Ignores a stale aria-hidden="true", which the live Totalmobile Filter
   * modal can keep set even while display:block and class "in"/"show".
   */
  function isModalOpen(el) {
    if (!el) return false;
    if (el.hidden) return false;
    var st = computedStyle(el);
    if (st && (st.display === 'none' || st.visibility === 'hidden')) return false;
    var styleBlock = !!(el.style && /block/i.test(el.style.display));
    var cls = !!(el.classList && (el.classList.contains('in') || el.classList.contains('show')));
    var hasBox = (el.offsetWidth || el.offsetHeight || (typeof el.getClientRects === 'function' && el.getClientRects().length));
    if (styleBlock || cls || hasBox) return true;
    var inner = el.querySelector && el.querySelector('.modal-dialog, .modal-content');
    if (inner) {
      var ist = computedStyle(inner);
      if (!(ist && (ist.display === 'none' || ist.visibility === 'hidden'))) {
        if (inner.offsetWidth || inner.offsetHeight) return true;
      }
    }
    return visible(el);
  }

  function modalTitle(el) {
    var node = el.querySelector && el.querySelector('.modal-title, .modal-header h1, .modal-header h2, .modal-header h3, .modal-header h4, .modal-header h5, [class*="modal-title"]');
    return tidy(node && (node.innerText || node.textContent) || '');
  }

  function looksLikeFilterModal(el) {
    if (!el) return false;
    if (el.getAttribute && el.getAttribute('data-tf-filter-modal') != null) return true;
    var title = modalTitle(el);
    if (/^\s*filters?\s*$/i.test(title)) return true;
    var t = tidy(el.innerText || el.textContent || '');
    if (t.length > 8000) t = t.slice(0, 8000);
    return /\bField\b/i.test(t) && /\bOperation\b/i.test(t) && /Value/i.test(t);
  }

  /** The open Bootstrap (or similar) Filter modal, or null. */
  function findFilterModal(doc) {
    if (!doc) return null;
    var nodes = doc.querySelectorAll('[data-tf-filter-modal], .modal, [role="dialog"], .modal-dialog');
    var best = null;
    for (var i = 0; i < nodes.length; i++) {
      var el = nodes[i];
      var root = el;
      if (el.classList && el.classList.contains('modal-dialog') && el.closest) {
        root = el.closest('.modal') || el;
      }
      if (!isModalOpen(root) && !isModalOpen(el)) continue;
      if (!looksLikeFilterModal(root) && !looksLikeFilterModal(el)) continue;
      if (!best || (root.querySelectorAll && root.querySelectorAll('select, tr').length > (best.querySelectorAll('select, tr').length || 0))) {
        best = root;
      }
    }
    return best;
  }

  function isInsideFilterModal(el) {
    if (!el || !el.closest) return false;
    if (el.closest('[data-tf-filter-modal], [data-tf-filter-panel], [data-tf-safe]')) return true;
    var modal = el.closest('.modal, [role="dialog"], .modal-dialog, .modal-content');
    if (!modal) return false;
    var root = (modal.classList && modal.classList.contains('modal-dialog') && modal.closest) ? (modal.closest('.modal') || modal) : modal;
    if (root.classList && root.classList.contains('modal-content') && root.closest) root = root.closest('.modal') || root;
    return looksLikeFilterModal(root);
  }

  function optionLabel(opt) {
    if (!opt) return '';
    return tidy(opt.text || opt.label || opt.textContent || opt.value || '');
  }

  function selectedSelectValue(sel) {
    if (!sel) return '';
    if (sel.multiple) return '';
    var opt = sel.options && sel.options[sel.selectedIndex];
    return optionLabel(opt) || tidy(sel.value);
  }

  function readTagValues(cell) {
    var out = [];
    var seen = {};
    function add(text) {
      var v = tidy(text);
      if (!v) return;
      if (/^[×x✕✖]$/i.test(v)) return;
      var k = looseKey(v);
      if (!k || seen[k]) return;
      seen[k] = true;
      out.push(v);
    }
    if (!cell) return out;
    var tags = cell.querySelectorAll(
      'span.btn, span.btn-primary, [ng-click*="toggleSelection"], [ng-repeat*="selection"], ' +
      '.select2-selection__choice, .select2-search-choice, .search-choice, .ui-select-match-item, ' +
      '.tag, .badge, [class*="choice"], [class*="tag-item"]'
    );
    for (var i = 0; i < tags.length; i++) {
      var clone = tags[i].cloneNode(true);
      var extras = clone.querySelectorAll ? clone.querySelectorAll('button, i, .glyphicon, .select2-selection__choice__remove, .select2-search-choice-close, .search-choice-close, .ui-select-match-close, [class*="remove"]') : [];
      for (var x = 0; x < extras.length; x++) extras[x].remove();
      add(clone.textContent);
    }
    var multi = cell.querySelector('select[multiple]');
    if (multi) {
      for (var j = 0; j < multi.options.length; j++) {
        if (multi.options[j].selected) add(optionLabel(multi.options[j]));
      }
    }
    return out;
  }

  function parseModal(doc) {
    var modal = findFilterModal(doc);
    if (!modal) return null;
    var rows = modal.querySelectorAll('tbody tr, tr');
    var fields = { contract: null, workStream: null, status: null, team: null };
    var hasRows = false;
    for (var i = 0; i < rows.length; i++) {
      var row = rows[i];
      if (row.closest && row.closest('thead')) continue;
      var selects = row.querySelectorAll('select');
      if (!selects.length) continue;
      var fieldLabel = selectedSelectValue(selects[0]);
      var key = fieldKeyFromLabel(fieldLabel);
      if (!key) continue;
      var op = selects[1] ? selectedSelectValue(selects[1]) : 'Equals';
      var cell = row.querySelector('td:nth-child(3), .values-cell, [data-tf-values]') || (selects[2] && selects[2].closest('td')) || row;
      var values = readTagValues(cell);
      if (selects[2] && !values.length) {
        var sel = selects[2];
        for (var j = 0; j < (sel.options || []).length; j++) {
          if (sel.options[j].selected) values.push(optionLabel(sel.options[j]));
        }
      }
      fields[key] = { operation: normalizeOp(op), values: values };
      hasRows = true;
    }
    if (!hasRows) return { hasRows: false, fields: {}, raw: '', source: 'modal' };
    var norm = normalizeFields(fields);
    var contracts = (norm.contract.items || []).map(function (i) { return i.value; });
    var workStream = (norm.workStream.items || []).map(function (i) { return i.value; }).join(', ');
    var status = (norm.status.items || []).map(function (i) { return i.value; }).join(', ');
    var teams = (norm.team.items || []).map(function (i) {
      return { value: i.value, not: isNotEquals(norm.team.operation), excluded: isNotEquals(norm.team.operation), raw: i.value };
    });
    return {
      workStream: workStream,
      displayName: friendlyName(workStream),
      status: status,
      contracts: contracts,
      teams: teams,
      fields: fields,
      raw: formatFilterText(fields),
      source: 'modal',
      hasRows: true,
    };
  }

  function parseFromDocument(doc) {
    var modalParsed = parseModal(doc);
    if (modalParsed && modalParsed.hasRows) return modalParsed;
    var text = findFilterText(doc);
    if (!text) return null;
    var parsed = parseFilterText(text);
    parsed.source = 'page';
    return parsed;
  }

  function formatFilterText(fields) {
    var norm = normalizeFields(fields);
    var bits = [];
    ['contract', 'workStream', 'status', 'team'].forEach(function (key) {
      var spec = norm[key];
      if (!spec || !spec.items.length) return;
      var not = isNotEquals(spec.operation);
      var vals = spec.items.map(function (i) { return (not ? 'Not ' : '') + i.value; }).filter(Boolean);
      if (vals.length) bits.push(fieldTitle(key) + ' : ' + vals.join(', '));
    });
    return bits.join(' | ');
  }

  function norm(s) {
    return tidy(s).toLowerCase();
  }

  function itemKey(item, operation) {
    var parsed = asItem(item);
    if (!parsed) return '';
    var not = isNotEquals(operation) || parsed.not;
    return (not ? 'not:' : '') + looseKey(parsed.value);
  }

  /**
   * Compare a preset's fields to a parsed filter bar or modal.
   * Fields omitted from the preset (e.g. MVHR has no Team) are not scored.
   * Value text is compared loosely (hyphens and punctuation ignored).
   */
  function compareFields(wantedFields, parsed) {
    var wantedNorm = normalizeFields(wantedFields);
    var actualSrc = (parsed && parsed.fields) ? parsed.fields : parsed;
    var actualNorm = normalizeFields(actualSrc);
    var out = { fields: {}, ok: true, specified: 0, matched: 0 };
    ['contract', 'workStream', 'status', 'team'].forEach(function (key) {
      var wanted = wantedNorm[key];
      var actual = actualNorm[key];
      if (!wanted || !wanted.items.length) {
        out.fields[key] = { specified: false, matched: true, wanted: [], actual: (actual && actual.items) || [], missing: [], extra: [], operation: null, actualOperation: actual && actual.operation };
        return;
      }
      out.specified++;
      var wset = {};
      wanted.items.forEach(function (i) { wset[itemKey(i, wanted.operation)] = i.value; });
      var aset = {};
      (actual.items || []).forEach(function (i) { aset[itemKey(i, actual.operation)] = i.value; });
      var missing = [];
      var extra = [];
      Object.keys(wset).forEach(function (k) { if (!aset[k]) missing.push(wset[k] + (k.indexOf('not:') === 0 ? ' (Not Equals)' : '')); });
      Object.keys(aset).forEach(function (k) { if (!wset[k]) extra.push(aset[k] + (k.indexOf('not:') === 0 ? ' (Not Equals)' : '')); });
      var opOk = normalizeOp(wanted.operation) === normalizeOp(actual.operation);
      if (!opOk && wanted.items.length) {
        missing.push('operation ' + wanted.operation + ' (got ' + (actual.operation || 'Equals') + ')');
      }
      var ok = missing.length === 0 && extra.length === 0 && opOk;
      if (ok) out.matched++;
      else out.ok = false;
      out.fields[key] = {
        specified: true, matched: ok,
        wanted: wanted.items.slice(), actual: (actual.items || []).slice(),
        missing: missing, extra: extra,
        operation: wanted.operation, actualOperation: actual.operation,
      };
    });
    if (out.specified && out.matched !== out.specified) out.ok = false;
    return out;
  }

  var api = {
    LABELS: LABELS, FRIENDLY: FRIENDLY, FIELD_NAMES: FIELD_NAMES,
    tidy: tidy, norm: norm, looseKey: looseKey, looseEqual: looseEqual,
    friendlyName: friendlyName, fieldTitle: fieldTitle, fieldKeyFromLabel: fieldKeyFromLabel,
    normalizeOp: normalizeOp, isNotEquals: isNotEquals,
    normalizeField: normalizeField, normalizeFields: normalizeFields,
    splitByLabels: splitByLabels, splitCommaList: splitCommaList, parseTeamItem: parseTeamItem,
    parseFilterText: parseFilterText, looksLikeFilterText: looksLikeFilterText,
    findFilterText: findFilterText, findFilterModal: findFilterModal, isModalOpen: isModalOpen,
    isInsideFilterModal: isInsideFilterModal, parseModal: parseModal,
    parseFromDocument: parseFromDocument, formatFilterText: formatFilterText,
    compareFields: compareFields, itemKey: itemKey, visible: visible,
  };
  root.TFParse = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
