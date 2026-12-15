/**
 * Total Filters — content script (all frames). StandingInRed Studios.
 * Applies presets to the page filter bar, records filter interactions, never
 * clicks booking / allocation / release / save-order controls.
 */
(function () {
  'use strict';
  if (window.__tfContentLoaded) return;
  window.__tfContentLoaded = true;

  var Parse = window.TFParse;
  var Apply = window.TFApply;
  var Recorder = window.TFRecorder;
  var Safety = window.TFSafety;

  try { if (Apply && Apply.ensureHook) Apply.ensureHook(document); } catch (e) { /* ignore */ }

  var recorder = Recorder.create({
    onChange: function (events) {
      try {
        chrome.runtime.sendMessage({ type: 'tf:recorderEvents', events: events, frameUrl: location.href }, function () {
          void chrome.runtime.lastError;
        });
      } catch (e) { /* ignore */ }
    },
  });
  recorder.attach(document);

  function probe() {
    var raw = Parse.findFilterText(document) || '';
    var modal = (Apply.findFilterModal && Apply.findFilterModal(document)) || (Parse.findFilterModal && Parse.findFilterModal(document));
    var parsed = Parse.parseFromDocument(document);
    return {
      hasBar: !!(raw || (parsed && parsed.hasRows) || (parsed && parsed.raw)),
      hasPanel: !!modal || !!(parsed && parsed.hasRows),
      raw: (parsed && parsed.raw) || raw,
      href: location.href,
    };
  }

  function pageLabel() {
    try {
      return location.host + location.pathname;
    } catch (e) {
      return '';
    }
  }

  chrome.runtime.onMessage.addListener(function (msg, _sender, sendResponse) {
    if (!msg || typeof msg !== 'object') return;
    if (msg.type === 'tf:request') {
      handle(msg.payload || msg).then(function (data) {
        chrome.runtime.sendMessage({ tfReply: msg.id, data: data }, function () { void chrome.runtime.lastError; });
      }).catch(function (e) {
        chrome.runtime.sendMessage({ tfReply: msg.id, data: { error: e.message } }, function () { void chrome.runtime.lastError; });
      });
      sendResponse({ accepted: true });
      return true;
    }
    if (msg.type === 'tf:probe' || msg.type === 'tf:getFilterBar' || msg.type === 'tf:apply' || msg.type === 'tf:diagnostics' || msg.type === 'tf:recorderDump') {
      handle(msg).then(sendResponse).catch(function (e) { sendResponse({ error: e.message }); });
      return true;
    }
  });

  async function handle(msg) {
    if (msg.type === 'tf:probe' || msg.type === 'probe') {
      return Object.assign({ type: 'probe' }, probe());
    }
    if (msg.type === 'tf:getFilterBar' || msg.type === 'getFilterBar') {
      var p = probe();
      var parsed = Parse.parseFromDocument(document);
      return {
        raw: (parsed && parsed.raw) || p.raw,
        parsed: parsed,
        hasBar: !!(parsed || p.hasBar),
        hasPanel: p.hasPanel,
        href: p.href,
        source: parsed && parsed.source,
      };
    }
    if (msg.type === 'tf:apply' || msg.type === 'apply') {
      var preset = msg.preset;
      if (!preset || !preset.fields) return { error: 'No preset to apply', ok: false };
      var result = await Apply.applyPreset(document, preset, {});
      result.page = pageLabel();
      return result;
    }
    if (msg.type === 'tf:diagnostics' || msg.type === 'diagnostics' || msg.type === 'tf:recorderDump') {
      var pr = probe();
      var text = recorder.report({
        version: chrome.runtime.getManifest().version,
        time: new Date().toISOString(),
        page: pageLabel(),
        foundBar: pr.hasBar,
        raw: pr.raw,
        lastApply: msg.lastApply,
        safetyBlocks: (Safety.takeBlocks && Safety.takeBlocks()) || [],
      });
      return { text: text, events: recorder.events(), probe: pr };
    }
    return { error: 'unknown message' };
  }
})();
