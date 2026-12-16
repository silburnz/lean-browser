// YouTube check for the Brave adblock-rust path, on Linux Chromium.
// Uses the same wrapper code as lbadblock.dll (lbadblock-cli, built from native/lbadblock), the same lists and resources,
// and the same inject/adblock.js template the app uses. Network: block/redirect per request. Cosmetic + scriptlets: init script per host.
// usage: node youtube-verify.mjs <cli> <lists.txt> <resources.json> <videoUrl> [--off]
import fs from 'fs'; import path from 'path';
import { startEngine, installBlocker, launch } from './adblock-harness.mjs';
const [cli, lists, resources, videoUrl, flag] = process.argv.slice(2);
const OFF = flag === '--off';
const eng = startEngine(cli, lists, resources);
const browser = await launch();
const ctx = await browser.newContext({ locale: 'en-GB', viewport: { width: 1280, height: 900 }, userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' });
// pre-accept the cookie consent so the watch page loads directly (EU/UK consent wall)
await ctx.addCookies([{ name: 'SOCS', value: 'CAESEwgDEgk0ODE3Nzk3MjQaAmVuIAEaBgiA_LyaBg', domain: '.youtube.com', path: '/' }, { name: 'CONSENT', value: 'YES+cb', domain: '.youtube.com', path: '/' }]);
const st = OFF ? { blocked: [], redirected: [], hosts: [] } : await installBlocker(ctx, eng.ask, videoUrl);
const blocked = st.blocked, redirected = st.redirected, registered = st.hosts;
const adReqSeen = [];
ctx.on('request', q => { const u = q.url(); if (/doubleclick|googlesyndication|googleadservices|\/pagead\/|\/api\/stats\/ads|get_midroll|ad_break|imasdk|\/ptracking/.test(u)) adReqSeen.push(u.slice(0, 120)); });
const page = await ctx.newPage();
const errors = []; page.on('pageerror', e => errors.push(String(e.message).slice(0, 160)));
await page.goto(videoUrl, { waitUntil: 'domcontentloaded', timeout: 60000 });
const samples = [];
const N = parseInt(process.env.SAMPLES || '12', 10);
for (let i = 0; i < N; i++) {
  await page.waitForTimeout(2500);
  samples.push(await page.evaluate(() => {
    const mp = document.querySelector('#movie_player'); const v = document.querySelector('video');
    const pr = window.ytInitialPlayerResponse;
    return {
      t: v ? Math.round(v.currentTime) : null, dur: v ? Math.round(v.duration || 0) : null,
      adShowing: !!(mp && (mp.classList.contains('ad-showing') || mp.classList.contains('ad-interrupting'))),
      adBadge: !!document.querySelector('.ytp-ad-player-overlay, .ytp-ad-text, .ytp-ad-preview-container, .ytp-ad-module .ytp-ad-skip-button-container, .ytp-skip-ad-button'),
      adPlacements: pr ? (pr.adPlacements ? pr.adPlacements.length : 0) : 'no-response',
      playerAds: pr ? (pr.playerAds ? pr.playerAds.length : 0) : 'no-response',
      adSlots: pr ? (pr.adSlots ? pr.adSlots.length : 0) : 'no-response',
      apiAdPlacements: mp && mp.getPlayerResponse ? ((mp.getPlayerResponse() || {}).adPlacements || []).length : 'n/a',
      kinds: pr && pr.adPlacements ? pr.adPlacements.map(a => { try { return a.adPlacementRenderer.config.adPlacementConfig.kind; } catch (e) { return '?'; } }).join(',') : '',
      adSlotsInDom: document.querySelectorAll('ytd-ad-slot-renderer, ytd-in-feed-ad-layout-renderer, ytd-promoted-sparkles-web-renderer, ytd-search-pyv-renderer').length,
      visibleAdSlots: [...document.querySelectorAll('ytd-ad-slot-renderer, ytd-in-feed-ad-layout-renderer, ytd-promoted-sparkles-web-renderer, ytd-search-pyv-renderer, #player-ads')].filter(e => e.offsetParent !== null && e.getBoundingClientRect().height > 0).length,
      nag: !!document.querySelector('ytd-enforcement-message-view-model, tp-yt-paper-dialog #dismiss-button'),
      title: document.title.slice(0, 60), url: location.href.slice(0, 80),
    };
  }));
}
let spa = null;
if (process.env.NAV) {
  // in-page (SPA) navigation: the next video's player response arrives via fetch(/youtubei/v1/player), not the HTML
  const href = await page.evaluate(() => { const a = [...document.querySelectorAll('a[href*="/watch?v="]')].find(x => !x.href.includes(location.search.slice(3, 14)) && x.offsetParent); if (a) { a.click(); return a.href; } return null; });
  await page.waitForTimeout(8000);
  spa = await page.evaluate(() => { const mp = document.querySelector('#movie_player'); const r = mp && mp.getPlayerResponse ? mp.getPlayerResponse() : null; return { url: location.href.slice(0, 80), videoId: r && r.videoDetails ? r.videoDetails.videoId : null, adPlacements: r ? (r.adPlacements || []).length : 'n/a', playerAds: r ? (r.playerAds || []).length : 'n/a', adShowing: !!(mp && mp.classList.contains('ad-showing')) }; });
  spa.clicked = href;
}
const adUrls = blocked.filter(u => /doubleclick|googlesyndication|googleadservices|pagead|\/api\/stats\/ads|ptracking|get_midroll|ad_break|imasdk/.test(u));
console.log(JSON.stringify({ mode: OFF ? 'NO BLOCKER (control)' : 'Brave engine', samples, spa, blockedTotal: blocked.length, adNetworkBlocked: adUrls.length, adExamples: adUrls.slice(0, 8), adRequestsAttempted: adReqSeen.length, adRequestExamples: adReqSeen.slice(0, 6), redirected: redirected.slice(0, 5), hosts: registered, pageErrors: errors.slice(0, 5) }, null, 1));
await page.screenshot({ path: path.join('/workspace/lean-browser-work', OFF ? 'yt-off.png' : 'yt-on.png') });
await browser.close(); eng.close();
