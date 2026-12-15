'use strict';

const SCAN_DEBOUNCE_MS = 250;
const PERIODIC_SCAN_MS = 4000;
const ROW_CLASS = 'jobalert-emergency';
const BTN_CLASS = 'jobalert-mark-done';

let debounceTimer = null;
let observer = null;
let periodicTimer = null;
let lastSettings = {
  urlFilter: '',
  doneJobs: [],
  statusFilterEnabled: true,
  statusFilterValue: 'New',
};
let lastAllowed = null;

function allowedOnThisPage(urlFilter) {
  const filter = String(urlFilter || '').trim();
  if (!filter) return true;
  return location.href.toLowerCase().includes(filter.toLowerCase());
}

function colSpanOf(cell) {
  const span = Number(cell.colSpan);
  return Number.isFinite(span) && span > 0 ? span : 1;
}

function headerTexts(row) {
  const texts = [];
  let col = 0;
  for (const cell of row.cells) {
    const text = JobAlertDetect.normalizeHeader(cell.textContent);
    const span = colSpanOf(cell);
    for (let i = 0; i < span; i++) {
      texts[col++] = i === 0 ? text : texts[col - 2] || text;
    }
  }
  return texts;
}

function looksLikeHeader(texts) {
  return texts.includes('order') && texts.includes('order target date');
}

function columnMap(texts) {
  return {
    order: texts.indexOf('order'),
    target: texts.indexOf('order target date'),
    address: texts.indexOf('address'),
    status: texts.indexOf('status'),
  };
}

function findHeaderInTable(table) {
  const candidates = [];
  if (table.tHead) {
    for (const row of table.tHead.rows) candidates.push(row);
  }
  const max = Math.min(table.rows.length, 8);
  for (let i = 0; i < max; i++) candidates.push(table.rows[i]);

  for (const row of candidates) {
    if (!row || !row.cells || !row.cells.length) continue;
    const texts = headerTexts(row);
    if (looksLikeHeader(texts)) {
      return { row, texts, cols: columnMap(texts), table };
    }
  }
  return null;
}

/**
 * Find a job list by header text, not by class names or fixed indexes.
 * Also handles a header table sitting next to a body table (same column count).
 */
function findJobTables() {
  const found = [];
  const tables = document.querySelectorAll('table');
  const usedBodies = new Set();

  for (const table of tables) {
    const header = findHeaderInTable(table);
    if (!header) continue;

    const bodyRows = [];
    const start = header.row.parentElement &&
      header.row.parentElement.tagName === 'THEAD'
      ? 0
      : header.row.rowIndex + 1;
    for (let i = start; i < table.rows.length; i++) {
      const row = table.rows[i];
      if (row === header.row) continue;
      if (row.closest('thead')) continue;
      bodyRows.push(row);
    }

    // If this table is header-only, look for a following sibling table as the body.
    if (bodyRows.length === 0) {
      let sibling = table.nextElementSibling;
      while (sibling && sibling.tagName !== 'TABLE') {
        if (sibling.querySelector && sibling.querySelector('table')) {
          sibling = sibling.querySelector('table');
          break;
        }
        sibling = sibling.nextElementSibling;
      }
      if (sibling && sibling.tagName === 'TABLE' && !findHeaderInTable(sibling)) {
        for (const row of sibling.rows) {
          if (row.closest('thead')) continue;
          bodyRows.push(row);
        }
        usedBodies.add(sibling);
      }
    }

    found.push({ header, bodyRows, table });
  }
  return found;
}

function cellAt(row, index) {
  if (index < 0) return null;
  let col = 0;
  for (const cell of row.cells) {
    const span = colSpanOf(cell);
    if (index >= col && index < col + span) return cell;
    col += span;
  }
  return null;
}

function cellText(cell) {
  if (!cell) return '';
  return String(cell.textContent || '').replace(/\u00a0/g, ' ').trim();
}

function collectEmergencies() {
  const tables = findJobTables();
  if (!tables.length) {
    return { tablePresent: false, emergencies: [], rows: [], statusColumnFound: false };
  }

  const done = new Set(
    (lastSettings.doneJobs || []).map((j) => String(j).toUpperCase()),
  );
  const statusFilterOn = lastSettings.statusFilterEnabled !== false;
  const wantedStatus = lastSettings.statusFilterValue || 'New';
  const emergencies = [];
  const rows = [];
  const seen = new Set();
  let statusColumnFound = false;

  for (const { header, bodyRows } of tables) {
    const cols = header.cols;
    const hasStatus = cols.status >= 0;
    if (hasStatus) statusColumnFound = true;
    for (const row of bodyRows) {
      const orderCell = cellAt(row, cols.order);
      const targetCell = cellAt(row, cols.target);
      if (!orderCell || !targetCell) continue;
      const jobNumber = JobAlertDetect.extractJobNumber(cellText(orderCell));
      if (!jobNumber) continue;
      const targetDate = cellText(targetCell);
      const addressCell = cellAt(row, cols.address);
      const address = cellText(addressCell);
      const statusText = hasStatus ? cellText(cellAt(row, cols.status)) : '';
      // If the filter is on but this table has no Status column, fall back to time-only.
      const statusOk =
        !statusFilterOn ||
        !hasStatus ||
        JobAlertDetect.matchesStatus(statusText, wantedStatus);
      const isEmergency =
        JobAlertDetect.hasTime(targetDate) && statusOk && !done.has(jobNumber);
      rows.push({ row, orderCell, jobNumber, isEmergency });
      if (isEmergency && !seen.has(jobNumber)) {
        seen.add(jobNumber);
        emergencies.push({ jobNumber, targetDate, address, status: statusText });
      }
    }
  }

  return { tablePresent: true, emergencies, rows, statusColumnFound };
}

function ensureMarkDoneButton(orderCell, jobNumber) {
  let btn = orderCell.querySelector('.' + BTN_CLASS);
  if (!btn) {
    btn = document.createElement('button');
    btn.type = 'button';
    btn.className = BTN_CLASS;
    btn.textContent = 'Mark done';
    btn.addEventListener('click', (event) => {
      event.preventDefault();
      event.stopPropagation();
      const job = btn.getAttribute('data-job');
      const row = btn.closest('tr');
      if (row) row.classList.remove(ROW_CLASS);
      btn.remove();
      const done = new Set(lastSettings.doneJobs || []);
      done.add(job);
      lastSettings.doneJobs = [...done];
      lastScanPayload = '';
      chrome.runtime.sendMessage({ type: 'markDone', jobNumber: job }).catch(
        () => undefined,
      );
    });
    orderCell.appendChild(btn);
  }
  btn.setAttribute('data-job', jobNumber);
  btn.setAttribute('title', 'Mark ' + jobNumber + ' done and stop alerts for it');
}

function removeMarkDoneButton(orderCell) {
  const btn = orderCell && orderCell.querySelector('.' + BTN_CLASS);
  if (btn) btn.remove();
}

let applyingDom = false;
let lastScanPayload = '';

function applyRowState(scan) {
  applyingDom = true;
  try {
    for (const item of scan.rows) {
      const already = item.row.classList.contains(ROW_CLASS);
      if (item.isEmergency) {
        if (!already) item.row.classList.add(ROW_CLASS);
        ensureMarkDoneButton(item.orderCell, item.jobNumber);
      } else if (already || item.orderCell.querySelector('.' + BTN_CLASS)) {
        item.row.classList.remove(ROW_CLASS);
        removeMarkDoneButton(item.orderCell);
      }
    }
  } finally {
    applyingDom = false;
  }
}

function sendScan(scan) {
  const payload = JSON.stringify({
    tablePresent: scan.tablePresent,
    statusColumnFound: Boolean(scan.statusColumnFound),
    emergencies: scan.emergencies,
  });
  if (payload === lastScanPayload) return;
  lastScanPayload = payload;
  chrome.runtime
    .sendMessage({
      type: 'scan',
      tablePresent: scan.tablePresent,
      statusColumnFound: Boolean(scan.statusColumnFound),
      emergencies: scan.emergencies,
    })
    .catch(() => undefined);
}

function runScan() {
  if (!allowedOnThisPage(lastSettings.urlFilter)) {
    if (lastAllowed !== false) {
      clearPageDecorations();
      lastAllowed = false;
    }
    return;
  }
  lastAllowed = true;
  const scan = collectEmergencies();
  applyRowState(scan);
  if (scan.tablePresent || document.querySelector('.' + ROW_CLASS)) {
    sendScan(scan);
  }
}

function scheduleScan() {
  if (debounceTimer) clearTimeout(debounceTimer);
  debounceTimer = setTimeout(runScan, SCAN_DEBOUNCE_MS);
}

function clearPageDecorations() {
  document.querySelectorAll('tr.' + ROW_CLASS).forEach((row) => {
    row.classList.remove(ROW_CLASS);
  });
  document.querySelectorAll('.' + BTN_CLASS).forEach((btn) => btn.remove());
}

function startObserver() {
  if (observer) observer.disconnect();
  observer = new MutationObserver(() => {
    if (applyingDom) return;
    scheduleScan();
  });
  const root = document.documentElement || document.body;
  if (!root) return;
  observer.observe(root, {
    childList: true,
    subtree: true,
    characterData: true,
  });
}

async function loadSettingsAndScan() {
  try {
    const state = await chrome.runtime.sendMessage({ type: 'getState' });
    if (state && !state.error) {
      lastSettings = {
        urlFilter: state.urlFilter || '',
        doneJobs: Array.isArray(state.doneJobs) ? state.doneJobs : [],
        statusFilterEnabled: state.statusFilterEnabled !== false,
        statusFilterValue: state.statusFilterValue || 'New',
      };
    }
  } catch (_) {
    // Extension context may be restarting; try again on the next scan.
  }
  runScan();
}

chrome.storage.onChanged.addListener((changes, area) => {
  if (area !== 'local') return;
  if (changes.doneJobs) {
    lastSettings.doneJobs = Array.isArray(changes.doneJobs.newValue)
      ? changes.doneJobs.newValue
      : [];
  }
  if (changes.urlFilter) {
    lastSettings.urlFilter = changes.urlFilter.newValue || '';
  }
  if (changes.statusFilterEnabled) {
    lastSettings.statusFilterEnabled = changes.statusFilterEnabled.newValue !== false;
  }
  if (changes.statusFilterValue) {
    lastSettings.statusFilterValue = changes.statusFilterValue.newValue || 'New';
  }
  if (
    changes.doneJobs ||
    changes.urlFilter ||
    changes.statusFilterEnabled ||
    changes.statusFilterValue
  ) {
    lastScanPayload = '';
    scheduleScan();
  }
});

if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', () => {
    startObserver();
    loadSettingsAndScan();
  });
} else {
  startObserver();
  loadSettingsAndScan();
}

periodicTimer = setInterval(() => {
  if (allowedOnThisPage(lastSettings.urlFilter)) runScan();
}, PERIODIC_SCAN_MS);

document.addEventListener('visibilitychange', () => {
  if (!document.hidden) loadSettingsAndScan();
});
