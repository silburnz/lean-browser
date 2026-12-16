// Deterministic checks of the Brave-engine path (lbadblock-cli + the app's inject/adblock.js) on fixture pages served
// at real hostnames (www.youtube.com, a news site), so the real YouTube/generic rules and scriptlets apply.
// usage: node adblock-e2e.mjs <cli> <lists.txt> <resources.json>
import { startEngine, installBlocker, launch } from './adblock-harness.mjs';
const [cli, lists, resources] = process.argv.slice(2);
let pass = 0, fail = 0;
const check = (ok, what, extra = '') => { ok ? pass++ : fail++; console.log((ok ? '  ok   ' : '  FAIL ') + what + (extra ? ': ' + extra : '')); };

const AD_RESPONSE = { videoDetails: { videoId: 'LBTEST00002' }, adPlacements: [{ adPlacementRenderer: { config: { adPlacementConfig: { kind: 'AD_PLACEMENT_KIND_START' } } } }], playerAds: [{ playerLegacyDesktopWatchAdsRenderer: {} }], adSlots: [{ adSlotRenderer: {} }], streamingData: { formats: [] }, playabilityStatus: { status: 'OK' } };
const WATCH = [
  '<!doctype html><html><head><title>fixture</title><script>',
  'var ytInitialPlayerResponse = ' + JSON.stringify({ ...AD_RESPONSE, videoDetails: { videoId: 'LBTEST00001' } }) + ';',
  '<\/script></head><body>',
  '<div id="contents">',
  ' <ytd-rich-item-renderer id="feedAd"><div id="content"><ytd-ad-slot-renderer>Sponsored</ytd-ad-slot-renderer></div></ytd-rich-item-renderer>',
  ' <ytd-rich-item-renderer id="feedVideo"><div id="content"><ytd-rich-grid-media>A normal video</ytd-rich-grid-media></div></ytd-rich-item-renderer>',
  '</div>',
  '<div id="player-ads">player side ad</div>',
  '<ytd-popup-container><tp-yt-paper-dialog class="ytd-popup-container" id="nagPremium">Enjoy YouTube without the ads</tp-yt-paper-dialog></ytd-popup-container>',
  '<tp-yt-paper-dialog id="enfDialog"><ytd-enforcement-message-view-model id="enf">Ad blockers violate YouTube Terms of Service</ytd-enforcement-message-view-model></tp-yt-paper-dialog>',
  '<script>',
  "fetch('/youtubei/v1/player?prettyPrint=false', { method: 'POST', body: '{}' }).then(r => r.json()).then(j => { window.__spa = { adPlacements: !!j.adPlacements, playerAds: !!j.playerAds, adSlots: !!j.adSlots, videoId: j.videoDetails && j.videoDetails.videoId }; }, e => { window.__spa = { err: String(e) }; });",
  "var x = new XMLHttpRequest(); x.open('POST', '/youtubei/v1/player?prettyPrint=false&x=1'); x.onload = function () { try { var j = JSON.parse(x.responseText); window.__xhr = { adPlacements: !!j.adPlacements, playerAds: !!j.playerAds, videoId: j.videoDetails && j.videoDetails.videoId }; } catch (e) { window.__xhr = { err: String(e) }; } }; x.send('{}');",
  '<\/script></body></html>'].join('\n');
const NEWS = [
  '<!doctype html><html><head><title>news</title>',
  '<script src="https://securepubads.g.doubleclick.net/tag/js/gpt.js"><\/script>',
  '<script src="https://imasdk.googleapis.com/js/sdkloader/ima3.js"><\/script>',
  '</head><body><h1>Story</h1>',
  '<div class="banner-ad" id="ins1" style="display:block;height:90px">ad</div>',
  '<div id="ad_wrapper" style="height:90px">ad wrapper</div>',
  '<div class="article-body" id="article">Real text</div>',
  '<img id="pix" src="https://ad.doubleclick.net/ddm/ad/x.gif">',
  "<script>setTimeout(function(){ var d=document.createElement('div'); d.className='ad_unit'; d.id='late'; d.style.height='50px'; document.body.appendChild(d); }, 500);<\/script>",
  '</body></html>'].join('\n');

const fixtures = url => {
  if (url.startsWith('https://www.youtube.com/watch?v=LBTEST00001')) return { status: 200, contentType: 'text/html', body: WATCH };
  if (url.startsWith('https://www.youtube.com/youtubei/v1/player')) return { status: 200, contentType: 'application/json', body: JSON.stringify(AD_RESPONSE) };
  if (url.startsWith('https://news.lbtest.example/')) return { status: 200, contentType: 'text/html', body: NEWS };
  return null;
};

const eng = startEngine(cli, lists, resources);
const browser = await launch();

async function run(url, fn) {
  const ctx = await browser.newContext();
  const stats = await installBlocker(ctx, eng.ask, url, fixtures);
  const page = await ctx.newPage(); const errors = []; page.on('pageerror', e => errors.push(e.message));
  await page.goto(url, { waitUntil: 'load' }); await page.waitForTimeout(2500);
  await fn(page, stats, errors); await ctx.close();
}
const hidden = (page, sel) => page.evaluate(s => { const e = document.querySelector(s); return !e || getComputedStyle(e).display === 'none'; }, sel);

console.log('YouTube fixture at https://www.youtube.com/watch (real YouTube rules + scriptlets)');
await run('https://www.youtube.com/watch?v=LBTEST00001', async (page, st, errors) => {
  const r = await page.evaluate(() => { const p = window.ytInitialPlayerResponse || {}; return { ad: !!p.adPlacements, pa: !!p.playerAds, slots: !!p.adSlots, vid: p.videoDetails && p.videoDetails.videoId, spa: window.__spa, xhr: window.__xhr }; });
  check(r.vid === 'LBTEST00001' && !r.ad && !r.pa, 'inline ytInitialPlayerResponse: adPlacements + playerAds pruned, video kept', JSON.stringify(r));
  check(!!r.spa && r.spa.videoId === 'LBTEST00002' && !r.spa.adPlacements, 'fetch /youtubei/v1/player (in-page navigation): adPlacements (pre/mid-roll schedule) pruned, video kept', JSON.stringify(r.spa));
  check(!!r.xhr && r.xhr.videoId === 'LBTEST00002' && !r.xhr.adPlacements, 'XHR /youtubei/v1/player: ads pruned', JSON.stringify(r.xhr));
  check(await hidden(page, '#feedAd'), 'feed ad (rich item holding ytd-ad-slot-renderer) hidden');
  check(!(await hidden(page, '#feedVideo')), 'normal feed video still visible');
  console.log('  info #player-ads hidden: ' + (await hidden(page, '#player-ads')) + ' (uBO has youtube.com#@##player-ads, an intentional exception)');
  check(await hidden(page, '#nagPremium'), 'Premium upsell dialog hidden (procedural :has-text)');
  const enf = (await hidden(page, '#enfDialog')) || (await hidden(page, '#enf'));
  console.log('  info enforcement ("ad blockers violate...") dialog hidden by a cosmetic rule: ' + enf);
  check(errors.length === 0, 'no page errors', errors.join(' | '));
});

console.log('Generic news site (network blocking, redirects, generic cosmetic rules)');
await run('https://news.lbtest.example/story', async (page, st, errors) => {
  const r = await page.evaluate(() => ({ gt: typeof window.googletag, ima: !!(window.google && window.google.ima) }));
  check(st.blocked.some(u => u.includes('ad.doubleclick.net')), 'ad.doubleclick.net pixel blocked');
  check(st.redirected.some(u => u.includes('gpt.js')) || st.blocked.some(u => u.includes('gpt.js')), 'gpt.js blocked or swapped for the stub', 'redirected: ' + st.redirected.map(u => u.split('/').pop()).join(', '));
  check(r.gt === 'object', 'page still gets a googletag object from the gpt stub (sites that call googletag do not break)', JSON.stringify(r));
  console.log('  info ima3.js: ' + (st.redirected.some(u => u.includes('ima3.js')) ? 'redirected to stub' : st.blocked.some(u => u.includes('ima3.js')) ? 'blocked' : 'allowed (lists only neuter it on specific sites)'));
  check(await hidden(page, '#ins1'), 'generic .banner-ad hidden (class lookup)');
  check(await hidden(page, '#ad_wrapper'), 'generic #ad_wrapper hidden (class/id lookup)');
  check(await hidden(page, '#late'), 'element added later hidden (MutationObserver lookup)');
  check(!(await hidden(page, '#article')), 'article text visible');
});

await browser.close(); eng.close();
console.log('\n' + pass + ' passed, ' + fail + ' failed');
process.exit(fail ? 1 : 0);
