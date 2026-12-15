/**
 * Total Filters — built-in presets, checklist, import/export (pure). StandingInRed Studios.
 * Storage mutations operate on a plain state object so unit tests need no chrome.storage.
 *
 * Field shape: { operation: 'Equals'|'Not Equals', values: [string, ...] }.
 * Older { value, not } arrays are still accepted and normalised.
 */
(function (root) {
  'use strict';

  var Parse = root.TFParse;
  if (!Parse && typeof require === 'function') {
    try { Parse = require('./parse.js'); } catch (e) { /* loaded later */ }
  }

  var BUILTIN_RESPONSIVE_ID = 'builtin-responsive-electrical-work';
  var BUILTIN_MVHR_ID = 'builtin-mvhr-servicing';

  function field(operation, values) {
    return { operation: operation || 'Equals', values: (values || []).slice() };
  }

  var RESPONSIVE_CONTRACTS = [
    'CPM Repairs LBS', 'ASC Repairs', 'CPM Voids', 'CPM Rechargeable', 'External Repairs',
    'Markets Repairs', 'Parks and Countryside Repairs', 'Housing Repairs', 'CAMS Repairs',
    'Facilities Management Repair', 'Catering Repairs', 'Cleaning Repairs', 'Catering Rechargeable',
    'Schools Repairs', 'Housing Commercial Gas', 'Small Quoted Works', 'ASC Minor Works',
    'Housing Communal Electrical',
  ];

  var RESPONSIVE_TEAMS = [
    'CPM MO Pending',
    'Auto Gates Intruder CCTV (Mick Burke)',
    'Air Conditioning Refrigeration Ventilation (John Flinn)',
    'Electrical Periodic Housing (Stuart Newton)',
    'Electrical Periodic Non-Housing (Not In Use)',
    'Electrical Periodic Non-Housing (Gurdial Sor)',
    'Gas Servicing Biomass (Dave Burton)',
  ];

  function builtinPresets() {
    return [
      {
        id: BUILTIN_RESPONSIVE_ID,
        name: 'Responsive Electrical Work',
        builtin: true,
        fields: {
          contract: field('Equals', RESPONSIVE_CONTRACTS),
          workStream: field('Equals', ['Responsive Electrical']),
          status: field('Equals', ['New']),
          team: field('Not Equals', RESPONSIVE_TEAMS),
        },
      },
      {
        id: BUILTIN_MVHR_ID,
        name: 'MVHR Servicing',
        builtin: true,
        fields: {
          contract: field('Equals', ['Housing Cyclical Remedial', 'Housing Cyclical']),
          workStream: field('Equals', ['Cyclical - MVHR']),
          status: field('Equals', ['New']),
          team: field('Equals', []),
        },
      },
    ];
  }

  function uid() {
    if (typeof crypto !== 'undefined' && crypto.randomUUID) return 'user-' + crypto.randomUUID();
    return 'user-' + Date.now().toString(36) + '-' + Math.random().toString(36).slice(2, 10);
  }

  function clone(x) { return JSON.parse(JSON.stringify(x)); }

  function spec(raw) {
    return Parse && Parse.normalizeField ? Parse.normalizeField(raw) : { operation: 'Equals', items: [], values: [] };
  }

  function defaultState() {
    return { version: 1, presets: builtinPresets() };
  }

  /** Re-insert any missing built-ins, keeping the user's order and any renamed titles. */
  function ensureBuiltins(state) {
    state = state && typeof state === 'object' ? state : defaultState();
    state.version = 1;
    state.presets = Array.isArray(state.presets) ? state.presets.slice() : [];
    var have = {};
    state.presets.forEach(function (p) { if (p && p.id) have[p.id] = true; });
    builtinPresets().forEach(function (b) {
      if (!have[b.id]) state.presets.push(clone(b));
    });
    state.presets.forEach(function (p) {
      if (!p || !p.builtin) return;
      var factory = builtinPresets().find(function (b) { return b.id === p.id; });
      if (!factory) return;
      p.fields = clone(factory.fields);
      p.builtin = true;
      if (!p.name) p.name = factory.name;
    });
    return state;
  }

  function findIndex(state, id) {
    return (state.presets || []).findIndex(function (p) { return p && p.id === id; });
  }

  function getPreset(state, id) {
    var i = findIndex(state, id);
    return i < 0 ? null : state.presets[i];
  }

  function workStreamLabel(fields) {
    var s = spec(fields && fields.workStream);
    return (s.values || []).join(', ');
  }

  function addPreset(state, draft) {
    state = ensureBuiltins(state);
    var fields = draft.fields || (draft.raw && Parse ? Parse.parseFilterText(draft.raw).fields : null);
    if (!fields) throw new Error('Preset needs fields or filter-bar text');
    var name = String(draft.name || (Parse && Parse.friendlyName(workStreamLabel(fields))) || 'New preset').trim();
    if (!name) name = 'New preset';
    var preset = { id: draft.id || uid(), name: name, builtin: false, fields: clone(fields) };
    state.presets.push(preset);
    return { state: state, preset: preset };
  }

  function renamePreset(state, id, name) {
    state = ensureBuiltins(state);
    var p = getPreset(state, id);
    if (!p) throw new Error('Preset not found');
    var next = String(name || '').trim();
    if (!next) throw new Error('Name cannot be empty');
    p.name = next;
    return { state: state, preset: p };
  }

  function deletePreset(state, id) {
    state = ensureBuiltins(state);
    var p = getPreset(state, id);
    if (!p) throw new Error('Preset not found');
    if (p.builtin) throw new Error('Built-in presets cannot be deleted');
    state.presets = state.presets.filter(function (x) { return x.id !== id; });
    return { state: state };
  }

  function movePreset(state, id, dir) {
    state = ensureBuiltins(state);
    var i = findIndex(state, id);
    if (i < 0) throw new Error('Preset not found');
    var j = i + (dir < 0 ? -1 : 1);
    if (j < 0 || j >= state.presets.length) return { state: state, moved: false };
    var tmp = state.presets[i];
    state.presets[i] = state.presets[j];
    state.presets[j] = tmp;
    return { state: state, moved: true };
  }

  function exportJSON(state) {
    state = ensureBuiltins(state);
    return JSON.stringify({
      totalFilters: 1,
      exported: new Date().toISOString(),
      presets: state.presets.map(function (p) {
        return { id: p.id, name: p.name, builtin: !!p.builtin, fields: clone(p.fields) };
      }),
    }, null, 2);
  }

  function parseImport(raw) {
    var data = typeof raw === 'string' ? JSON.parse(raw) : raw;
    if (!data || typeof data !== 'object') throw new Error('Invalid JSON');
    var list = Array.isArray(data.presets) ? data.presets
      : Array.isArray(data) ? data
      : null;
    if (!list) throw new Error('JSON needs a presets array');
    return list;
  }

  function importPresets(state, raw) {
    state = ensureBuiltins(state);
    var list = parseImport(raw);
    var added = 0, updated = 0;
    list.forEach(function (src) {
      if (!src || typeof src !== 'object') return;
      var fields = src.fields;
      if (!fields && src.raw && Parse) fields = Parse.parseFilterText(src.raw).fields;
      if (!fields) return;
      var existing = src.id ? getPreset(state, src.id) : null;
      if (existing && existing.builtin) {
        if (src.name) existing.name = String(src.name).trim() || existing.name;
        updated++;
        return;
      }
      if (existing) {
        existing.name = String(src.name || existing.name).trim() || existing.name;
        existing.fields = clone(fields);
        existing.builtin = false;
        updated++;
        return;
      }
      var r = addPreset(state, { name: src.name, fields: fields, id: (src.id && !/^builtin-/.test(src.id)) ? src.id : undefined });
      state = r.state;
      added++;
    });
    return { state: state, added: added, updated: updated };
  }

  function fieldTitle(key) {
    return (Parse && Parse.fieldTitle) ? Parse.fieldTitle(key) : ({ contract: 'Contract', workStream: 'Work stream', status: 'Order status', team: 'Team' })[key] || key;
  }

  function checklistSteps(preset) {
    var steps = [];
    steps.push('Click the Filter button on the toolbar to open the Filter modal.');
    var fields = (preset && preset.fields) || {};
    ['contract', 'workStream', 'status', 'team'].forEach(function (key) {
      var s = spec(fields[key]);
      if (!s.items.length) return;
      var title = fieldTitle(key);
      var op = s.operation || 'Equals';
      steps.push('Add a row with Field ' + title + ', Operation ' + op + ', and Value(s): ' + s.values.join(', ') + '.');
    });
    steps.push('Click OK.');
    return steps;
  }

  function summary(preset) {
    if (!preset) return '';
    var f = preset.fields || {};
    var bits = [];
    var c = spec(f.contract);
    if (c.items.length) bits.push(c.items.length + ' contract' + (c.items.length === 1 ? '' : 's'));
    spec(f.workStream).values.forEach(function (v) { if (v) bits.push(v); });
    spec(f.status).values.forEach(function (v) { if (v) bits.push(v); });
    var t = spec(f.team);
    if (t.items.length) {
      var word = (t.operation === 'Not Equals') ? 'exclusion' : 'team';
      bits.push(t.items.length + ' team ' + (t.items.length === 1 ? word : (word === 'exclusion' ? 'exclusions' : 'teams')));
    }
    return bits.join(' · ');
  }

  var api = {
    BUILTIN_RESPONSIVE_ID: BUILTIN_RESPONSIVE_ID,
    BUILTIN_MVHR_ID: BUILTIN_MVHR_ID,
    RESPONSIVE_CONTRACTS: RESPONSIVE_CONTRACTS,
    RESPONSIVE_TEAMS: RESPONSIVE_TEAMS,
    builtinPresets: builtinPresets,
    defaultState: defaultState,
    ensureBuiltins: ensureBuiltins,
    getPreset: getPreset,
    addPreset: addPreset,
    renamePreset: renamePreset,
    deletePreset: deletePreset,
    movePreset: movePreset,
    exportJSON: exportJSON,
    importPresets: importPresets,
    parseImport: parseImport,
    checklistSteps: checklistSteps,
    summary: summary,
    fieldTitle: fieldTitle,
    uid: uid,
  };
  root.TFPresets = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
