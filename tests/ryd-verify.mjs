// Return YouTube Dislike check: loads a live watch page and a Short in Chrome, runs inject/ryd.js exactly as the app does
// (after the page's context exists), and reads the dislike count it puts next to the dislike button.
import { createRequire } from 'module';
const { chromium } = createRequire('/workspace/job-alert/tests/')('playwright-core');
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';
const here = path.dirname(fileURLToPath(import.meta.url));
const ryd = fs.readFileSync(path.join(here, '../src/LeanBrowser.App/inject/ryd.js'), 'utf8');
const out = process.argv[2] || '/tmp';
const browser = await chromium.launch({ executablePath: '/usr/bin/google-chrome', args: ['--autoplay-policy=no-user-gesture-required', '--lang=en-GB'] });
const ctx = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'en-GB' });
await ctx.addCookies([{ name: 'SOCS', value: 'CAI', domain: '.youtube.com', path: '/' }]); // skip the consent wall
let fail = 0;
for (const [label, url, id] of [['watch', 'https://www.youtube.com/watch?v=dQw4w9WgXcQ', 'dQw4w9WgXcQ'], ['shorts', 'https://www.youtube.com/shorts/tPEE9ZwTmy0', 'tPEE9ZwTmy0']]) {
  const page = await ctx.newPage();
  await page.goto(url, { waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.evaluate(ryd);
  let text = '';
  for (let i = 0; i < 30 && !/\d/.test(text); i++) {
    await page.waitForTimeout(1000);
    text = await page.evaluate(() => { const e = document.querySelector('.lb-ryd'); return e ? e.textContent : ''; });
  }
  const api = await (await fetch('https://returnyoutubedislikeapi.com/votes?videoId=' + id)).json();
  const ok = /\d/.test(text);
  if (!ok) fail++;
  console.log((ok ? 'ok   ' : 'FAIL ') + label + ': shown "' + text + '" (API dislikes ' + api.dislikes + ')');
  await page.screenshot({ path: path.join(out, 'ryd-' + label + '.png') });
  await page.close();
}
await browser.close();
process.exit(fail ? 1 : 0);
