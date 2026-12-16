// Shared harness: drives lbadblock-cli (same Rust wrapper code as lbadblock.dll) and wires it into a Playwright context the way
// the app wires the DLL into CefSharp: per-request block/redirect, document-start script per host, generic class/id lookups.
import { spawn } from 'child_process';
import fs from 'fs'; import path from 'path'; import { createRequire } from 'module';
const require = createRequire('/workspace/job-alert/tests/');
export const { chromium } = require('playwright-core');
const here = path.dirname(new URL(import.meta.url).pathname);
const template = fs.readFileSync(path.join(here, '../src/LeanBrowser.App/inject/adblock.js'), 'utf8');

export function startEngine(cli, lists, resources) {
  const proc = spawn(cli, [lists, resources], { stdio: ['pipe', 'pipe', 'pipe'] });
  let buf = '', waiters = [], chain = Promise.resolve();
  proc.stdout.on('data', d => { buf += d; let i; while ((i = buf.indexOf('\n')) >= 0) { const line = buf.slice(0, i); buf = buf.slice(i + 1); waiters.shift()(JSON.parse(line)); } });
  const ask = o => (chain = chain.then(() => new Promise(r => { waiters.push(r); proc.stdin.write(JSON.stringify(o) + '\n'); })));
  return { ask, close: () => proc.kill() };
}

// Must match AdBlock.BuildScript in the app (same template, same placeholder order).
export function compose(host, c, via = 'devtools') {
  const cfg = { hide: c.hide_selectors, proc: c.procedural_actions, generichide: c.generichide };
  return template.split('__LB_HOST__').join(JSON.stringify(host)).split('__LB_CONFIG__').join(JSON.stringify(cfg)).split('__LB_VIA__').join(JSON.stringify(via)).split('__LB_SCRIPTLETS__').join(c.injected_script);
}

const typeMap = { xhr: 'xmlhttprequest', fetch: 'xmlhttprequest', script: 'script', image: 'image', stylesheet: 'stylesheet', media: 'media', font: 'font', websocket: 'websocket', ping: 'ping', beacon: 'ping', document: 'sub_frame', other: 'other' };

export async function installBlocker(ctx, ask, firstUrl, fixtures = null) {
  const stats = { blocked: [], redirected: [], hosts: [] };
  const registered = new Set();
  let topUrl = firstUrl;
  async function ensureHost(url) {
    const host = new URL(url).hostname; if (registered.has(host)) return; registered.add(host); stats.hosts.push(host);
    const c = await ask({ op: 'cosmetic', url }); await ctx.addInitScript({ content: compose(host, c) });
  }
  await ensureHost(firstUrl);
  await ctx.exposeBinding('__lbAbHost', async (src, msg) => {
    const c = await ask({ op: 'cosmetic', url: src.frame.url() });
    const sels = await ask({ op: 'hidden', classes: msg.classes, ids: msg.ids, exceptions: c.exceptions || [] });
    if (sels.length) await src.frame.evaluate(s => window.__lbAbAdd && window.__lbAbAdd(s), sels).catch(() => { });
  });
  await ctx.route('**/*', async route => {
    const req = route.request(); const url = req.url(); const rt = req.resourceType();
    if (!/^https?:/.test(url)) return route.continue();
    const fx = fixtures && fixtures(url);
    if (rt === 'document') {
      ensureHost(url);
      if (req.frame().parentFrame() == null) { topUrl = url; return fx ? route.fulfill(fx) : route.continue(); }
    }
    const r = await ask({ op: 'check', url, source: topUrl, type: typeMap[rt] || 'other' });
    if (r.block) {
      if (r.redirect) { const m = /^data:([^;,]+)(;base64)?,(.*)$/s.exec(r.redirect); stats.redirected.push(url); return route.fulfill({ status: 200, contentType: m[1], body: m[2] ? Buffer.from(m[3], 'base64') : decodeURIComponent(m[3]) }); }
      stats.blocked.push(rt + ' ' + url); return route.abort('blockedbyclient');
    }
    return fx ? route.fulfill(fx) : route.continue();
  });
  return stats;
}

export const launch = () => chromium.launch({ executablePath: process.env.CHROME || '/usr/bin/google-chrome', headless: true, args: ['--autoplay-policy=no-user-gesture-required', '--mute-audio'] });
