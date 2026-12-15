// Runs the exact page bundle Lean Browser injects (dumped by LeanBrowser.Tests --dump-bundle) in Playwright Chromium
// against local mocks of the Totalmobile screens, with a stub standing in for the C# host. Local mocks only.
import { createRequire } from 'module';
import fs from 'fs';
import http from 'http';
import path from 'path';
import { fileURLToPath } from 'url';
const require = createRequire('/workspace/job-alert/tests/node_modules/');
const { chromium } = require('playwright-core');
const here = path.dirname(fileURLToPath(import.meta.url));
const bundle = fs.readFileSync(process.argv[2], 'utf8');
let pass = 0, fail = 0;
const ok = (c, m) => { if (c) { pass++; console.log('  ok   ' + m); } else { fail++; console.log('  FAIL ' + m); } };

const server = http.createServer((req, res) => {
  const u = new URL(req.url, 'http://x');
  const map = { '/ja': 'job-alert-mock.html', '/orders': 'auto-refresh-orders.html', '/tf': 'total-filters-mock.html' };
  if (u.pathname === '/fixtures/filters.js') { res.writeHead(200, { 'content-type': 'text/javascript' }); res.end(fs.readFileSync(path.join(here, 'fixtures', 'total-filters-data.js'))); return; }
  const f = map[u.pathname];
  if (!f) { res.writeHead(200, { 'content-type': 'text/html' }); res.end('<p>other page ' + u.pathname + '</p>'); return; }
  res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' }); res.end(fs.readFileSync(path.join(here, 'fixtures', f)));
});
await new Promise((r) => server.listen(0, '127.0.0.1', r));
const base = 'http://127.0.0.1:' + server.address().port;

// Stand-in for the C# side: records messages and answers like CefTab.HandlePageMessage.
const hostStub = String.raw`
window.__host = [];
window.CefSharp = { PostMessage: function (json) {
  var m = JSON.parse(json); window.__host.push(m);
  if (m.kind !== 'msg') return;
  var t = m.msg.type, reply = {};
  if (t === 'getState') reply = { urlFilter: '', doneJobs: [], statusFilterEnabled: true, statusFilterValue: 'New' };
  if (t === 'CONTENT_READY') reply = { armed: false, bookApptNewWindow: true };
  setTimeout(function () { window.__lb && window.__lb.reply(m.id, reply); }, 0);
} };`;

const browser = await chromium.launch({ headless: true, executablePath: process.env.HOME + '/.cache/ms-playwright/chromium-1148/chrome-linux/chrome' });
async function newPage() {
  const ctx = await browser.newContext();
  const page = await ctx.newPage();
  await page.addInitScript(hostStub);
  await page.addInitScript(bundle);
  return page;
}
const msgs = (page, type) => page.evaluate((t) => window.__host.filter((m) => m.kind === 'msg' && m.msg.type === t).map((m) => m.msg), type);

console.log('Job Alert');
{
  const page = await newPage();
  await page.goto(base + '/ja?emergency=' + encodeURIComponent('CPM1081210=12/09/2026 14:00'));
  await page.waitForSelector('tr.jobalert-emergency', { timeout: 8000 }).catch(() => {});
  const rows = await page.$$eval('tr.jobalert-emergency', (r) => r.length);
  ok(rows === 1, 'emergency row outlined (time + Status New): ' + rows);
  const style = await page.$eval('tr.jobalert-emergency', (r) => { const s = getComputedStyle(r); return s.outlineStyle + ' ' + s.animationName; }).catch(() => '');
  ok(style.startsWith('solid') && style.endsWith('none'), 'steady solid outline, no animation: ' + style);
  const scans = await msgs(page, 'scan');
  const last = scans[scans.length - 1] || {};
  ok(last.tablePresent && (last.emergencies || []).map((e) => e.jobNumber).join() === 'CPM1081210', 'host receives scan with the emergency');
  ok(await page.$('button.jobalert-mark-done') !== null, 'Mark done button shown');
  await page.click('button.jobalert-mark-done');
  await page.waitForTimeout(300);
  ok((await msgs(page, 'markDone')).some((m) => m.jobNumber === 'CPM1081210'), 'Mark done reaches the host');
  const p2 = await newPage();
  await p2.goto(base + '/ja?status=Allocated&emergency=' + encodeURIComponent('CPM1084120=15/09/2026 09:30'));
  await p2.waitForTimeout(1500);
  ok((await p2.$$eval('tr.jobalert-emergency', (r) => r.length)) === 0, 'time but Status not New: no alert');
  const p3 = await newPage();
  await p3.goto(base + '/ja?emergency=' + encodeURIComponent('WO01435318=02/12/2026'));
  await p3.waitForTimeout(1500);
  ok((await p3.$$eval('tr.jobalert-emergency', (r) => r.length)) === 0, 'date only: no alert');
  await p3.evaluate(() => window.__lb.storageChanged({ doneJobs: { newValue: ['CPM1081210'] } }));
  ok(true, 'host can push done-list changes (storageChanged)');
}

console.log('Auto Refresh');
{
  const page = await newPage();
  await page.goto(base + '/orders');
  await page.waitForTimeout(500);
  const r1 = JSON.parse(await page.evaluate(() => window.__lb.dispatch({ type: 'CLICK_REFRESH', mode: 'click-search', pickedButton: '' })) || '{}');
  ok(r1.clicked === true, 'click-search clicked: ' + JSON.stringify(r1).slice(0, 80));
  ok(/searches=1/.test(await page.textContent('#status')), 'page saw exactly one Search click');
  const r2 = JSON.parse(await page.evaluate(() => window.__lb.dispatch({ type: 'CLICK_REFRESH', mode: 'click-refresh', pickedButton: '' })) || '{}');
  ok(r2.clicked === true && /refreshes=1/.test(await page.textContent('#status')), 'click-refresh clicked the Refresh control');
  const unsafe = JSON.parse(await page.evaluate(() => {
    const d = window.ARLocate.describeElement(document.getElementById('book-modal'));
    return window.__lb.dispatch({ type: 'CLICK_REFRESH', mode: 'click-picked', pickedButton: d });
  }) || '{}');
  ok(unsafe.clicked !== true, 'a picked Book Appt button is refused: ' + JSON.stringify(unsafe).slice(0, 80));
  ok(await page.$eval('#book-dialog', (d) => d.hidden), 'booking dialog never opened by the browser');
  await page.evaluate(() => window.__lb.dispatch({ type: 'START_PICK' }));
  await page.click('#book-js');
  await page.waitForTimeout(200);
  ok((await msgs(page, 'PICK_CANCELLED')).some((m) => m.reason === 'unsafe'), 'pick mode refuses Book Appt');
  await page.click('#book-angular');
  await page.waitForTimeout(300);
  const ow = await msgs(page, 'OPEN_WINDOW');
  ok(ow.some((m) => /bookappointment\.aspx\?id=4242/.test(m.url)), 'your Book Appt click asks the host for a new window: ' + (ow[0] && ow[0].url));
  ok(/\/orders$/.test(new URL(page.url()).pathname), 'orders tab stays on the orders list');
  const p2 = await newPage();
  await p2.goto(base + '/orders?hideSearch=1');
  const r3 = JSON.parse(await p2.evaluate(() => window.__lb.dispatch({ type: 'CLICK_REFRESH', mode: 'click-search', pickedButton: '' })) || '{}');
  ok(r3.clicked !== true && r3.reason === 'not-found', 'missing Search reported as not-found (host shows "!")');
  await p2.fill('#search-address', 'LS1');
  const r4 = JSON.parse(await (async () => { await p2.goto(base + '/orders'); await p2.type('#search-address', 'LS'); return p2.evaluate(() => window.__lb.dispatch({ type: 'CLICK_REFRESH', mode: 'click-search', pickedButton: '' })); })() || '{}');
  ok(r4.reason === 'typing', 'skips the click while you type in a search box');
}

console.log('Total Filters');
{
  const page = await newPage();
  await page.goto(base + '/tf');
  await page.waitForTimeout(800);
  const presets = await page.evaluate(() => window.TFPresets.builtinPresets().map((p) => p.name));
  ok(presets.includes('Responsive Electrical Work') && presets.includes('MVHR Servicing'), 'built-in presets available to the toolbar');
  const res = JSON.parse(await page.evaluate(() => window.__lb.dispatchAsync({ type: 'tf:apply', preset: window.TFPresets.builtinPresets()[0] })) || '{}');
  const bar = await page.locator('#filter-bar').innerText();
  ok(/Responsive Electrical/.test(bar) && !/Dummy Other Contract/.test(bar), 'Responsive Electrical Work applied via the Filter modal: ' + JSON.stringify(res).slice(0,400));
  const c = await page.evaluate(() => window.__tfMock.getClicks());
  ok(c.book === 0 && c.allocate === 0 && c.release === 0 && c.saveOrder === 0 && c.dangerTotal === 0 && c.apply >= 1, 'no Book/Allocate/Release/Save Order clicks: ' + JSON.stringify(c));
}

console.log('Other sites');
{
  const page = await newPage();
  await page.goto(base + '/news');
  await page.waitForTimeout(500);
  const quiet = await page.evaluate(() => window.__host.filter((m) => m.kind === 'msg' && m.msg.type === 'scan').length);
  ok(quiet === 0, 'no job table: no scans, nothing decorated');
}

await browser.close();
server.close();
console.log('\n' + pass + ' passed, ' + fail + ' failed');
process.exit(fail ? 1 : 0);
