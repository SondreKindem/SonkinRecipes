// Tries the Android app on an emulator, against a server on this computer. It needs no packages:
//   node tests/app/app.test.mjs path/to/app.apk path/to/folder-for-screenshots
// The app must be built with -p:ForEmulator=true, so its web view can be looked into.
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { createServer } from 'node:http';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { setTimeout as sleep } from 'node:timers/promises';

const [apk, shots] = process.argv.slice(2);
const APP = 'io.github.sondrekindem.sonkinrecipes', LOCAL = 'http://localhost:8080', SERVER = '10.0.2.2:8080', SITE = '10.0.2.2:8090';
const PASSWORD = 'a long password', PICTURE = new URL('../SonkinRecipes.Tests/Pictures/page.png', import.meta.url).pathname;
mkdirSync(shots, { recursive: true });

const adb = (...args) => execFileSync('adb', args, { encoding: 'utf8', maxBuffer: 1 << 28, timeout: 120000 }).trim();
const sh = command => adb('shell', command);

let count = 0;
function shoot(name) {
  sh('sleep 1'); // The screen is a little behind the page.
  writeFileSync(`${shots}/${String(++count).padStart(2, '0')}-${name}.png`, execFileSync('adb', ['exec-out', 'screencap', '-p'], { maxBuffer: 1 << 28, timeout: 30000 }));
}

/** Runs a script in a page that is open on the phone, found by the socket that Android opens for looking into it. */
async function run(socket, script, wanted = () => true) {
  // A new port each time, because fetch keeps connections open, and they would still lead to the page before this one.
  const port = adb('forward', 'tcp:0', `localabstract:${socket}`);
  let ws;
  try {
    const pages = await (await fetch(`http://localhost:${port}/json`)).json();
    const page = pages.find(p => p.type === 'page' && p.webSocketDebuggerUrl && wanted(p.url));
    if (!page) throw new Error(`No page in ${socket}`);
    ws = new WebSocket(page.webSocketDebuggerUrl);
    await new Promise((done, fail) => { ws.onopen = done; ws.onerror = () => fail(new Error('No connection to the page')); });
    const answer = new Promise(done => ws.onmessage = e => { const m = JSON.parse(e.data); if (m.id === 1) done(m); });
    ws.send(JSON.stringify({ id: 1, method: 'Runtime.evaluate', params: { expression: script, awaitPromise: true, returnByValue: true, userGesture: true } }));
    const { result } = await Promise.race([answer, sleep(20000).then(() => { throw new Error('The page did not answer'); })]);
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description ?? result.exceptionDetails.text);
    return result.result.value;
  } finally {
    ws?.close();
    adb('forward', '--remove', `tcp:${port}`);
  }
}
// A website that is open in the app is a page too.
const inApp = script => run(`webview_devtools_remote_${sh(`pidof ${APP}`)}`, script, url => !url.includes(SITE));
const inWebsite = script => run(`webview_devtools_remote_${sh(`pidof ${APP}`)}`, script, url => url.includes(SITE));
const inBrowser = script => run('chrome_devtools_remote', script);

async function until(what, check, seconds = 60) {
  let last;
  for (const end = Date.now() + seconds * 1000; Date.now() < end; await sleep(500)) {
    try {
      const value = await check();
      if (value) return value;
      last = undefined;
    } catch (e) {
      last = e;
    }
  }
  throw new Error(`Waited in vain for: ${what}${last ? ` (${last.message})` : ''}`);
}
const sees = (where, text, seconds) => until(`"${text}"`, () => where(`document.body.innerText.includes(${JSON.stringify(text)})`), seconds);
const press = (where, text) => until(`something to press with "${text}"`, () => where(
  `(e => e && (e.click(), true))([...document.querySelectorAll('button:not(:disabled), a')].find(e => (e.ariaLabel ?? e.innerText).trim().startsWith(${JSON.stringify(text)})))`));
const fill = (where, field, value) => until(field, () => where(
  `(e => e && (e.value = ${JSON.stringify(value)}, e.dispatchEvent(new Event('change', { bubbles: true })), true))(document.querySelector(${JSON.stringify(field)}))`));
/** Presses something that belongs to Android itself, and not to a web page. */
function tap(text) {
  sh('uiautomator dump /sdcard/screen.xml');
  const box = sh('cat /sdcard/screen.xml').match(new RegExp(`text="${text}"[^>]*bounds="\\[(\\d+),(\\d+)\\]\\[(\\d+),(\\d+)\\]"`))?.slice(1).map(Number);
  if (!box) return false;
  sh(`input tap ${(box[0] + box[2]) / 2} ${(box[1] + box[3]) / 2}`);
  return true;
}
const front = () => sh('dumpsys activity activities | grep -m1 -E "topResumedActivity|ResumedActivity"');
const share = args => sh(`am start -W -n ${activity} -a android.intent.action.SEND ${args}`);

// A server with one recipe and one picture.
let cookie;
async function api(path, body, type = 'application/json') {
  const answer = await fetch(`${LOCAL}${path}`, {
    method: body ? 'POST' : 'GET', headers: { 'Content-Type': type, ...(cookie && { Cookie: cookie }) },
    body: body && (type === 'application/json' ? JSON.stringify(body) : body),
  });
  if (!answer.ok) throw new Error(`${path}: ${answer.status} ${await answer.text()}`);
  cookie ??= answer.headers.get('set-cookie')?.split(';')[0];
  return answer.status === 204 ? null : answer.json();
}
await api('/api/setup', { code: 'test-code', userName: 'Sam', password: PASSWORD });
const soup = await api('/api/recipes', {
  title: 'Fiskesuppe', servings: 4, tags: ['Middag'],
  ingredients: [{ items: [{ text: '400 g laks' }, { text: '2 gulrøtter' }] }], steps: [{ items: [{ text: 'Kok suppen.' }] }],
});
await api(`/api/recipes/${soup.id}/images`, readFileSync(PICTURE), 'image/png');

adb('install', '-r', apk);
const activity = sh(`cmd package resolve-activity --brief -c android.intent.category.LAUNCHER ${APP} | tail -1`);
// Keeps Chrome's welcome screens out of the way.
sh(`echo "chrome --disable-fre --remote-allow-origins=* --no-default-browser-check --no-first-run" > /data/local/tmp/chrome-command-line`);
sh('am set-debug-app --persistent com.android.chrome');
const browser = sh('dumpsys package com.android.chrome | grep -m1 versionName').split('=')[1];
// .NET needs Chrome 137 or newer. Real phones update it, but the emulator for an older Android keeps the one it came with.
const oldBrowser = parseInt(browser) < 137;
console.log(`Browser ${browser}, web view ${sh('dumpsys webviewupdate | grep -m1 "Current WebView package"')}`);
adb('logcat', '-c');

const steps = {
  async 'connects to a server from its QR code'() {
    sh(`am start -W -a android.intent.action.VIEW -d "sonkinrecipes://connect?server=${encodeURIComponent('http://nothing.invalid')}"`);
    await sees(inApp, 'Connect to your server', 120);
    await until('the address from the link', () => inApp(`document.querySelector('input').value === 'http://nothing.invalid'`));
    shoot('connect');
    await press(inApp, 'Connect');
    await sees(inApp, 'Nothing answered at this address');
    await fill(inApp, 'input', SERVER);
    await press(inApp, 'Connect');
    if (Number(sh('getprop ro.build.version.sdk')) >= 37) {
      await until('the question about nearby devices', () => tap('Allow'));
    }
    await sees(inApp, 'Sign in with the browser');
    shoot('sign-in');
  },
  async 'signs in through the browser'() {
    await press(inApp, 'Sign in with the browser');
    if (oldBrowser) {
      // The pages do not run in this browser, so this does what they would have done.
      await sees(inBrowser, 'Update your browser');
      shoot('old-browser');
      const asked = new URL(await inBrowser('location.href')).searchParams;
      const { code } = await api('/api/auth/phone/code', { challenge: asked.get('challenge'), name: asked.get('phone') });
      await inBrowser(`void (location.href = 'sonkinrecipes://signed-in?code=${encodeURIComponent(code)}')`);
      await sees(inApp, 'Fiskesuppe');
      return;
    }
    await fill(inBrowser, 'input[autocomplete=username]', 'sam');
    await fill(inBrowser, 'input[type=password]', PASSWORD);
    shoot('browser-sign-in');
    await press(inBrowser, 'Sign in');
    await sees(inBrowser, 'Let the app in?');
    shoot('let-app-in');
    await press(inBrowser, 'Let the app in');
    await sees(inApp, 'Fiskesuppe');
    if (!front().includes(APP)) throw new Error('The app did not come back to the front');
  },
  async 'shows pictures from the server'() {
    await until('the picture', () => inApp(`document.querySelector('.card .plate[src*="/images/"]')?.naturalWidth > 100`));
    shoot('recipes');
  },
  async 'goes back with the back button'() {
    await inApp(`document.querySelector('a.card').click()`);
    await sees(inApp, 'Kok suppen.');
    shoot('recipe');
    sh('input keyevent BACK');
    await until('the list', () => inApp(`!!document.querySelector('a.card')`));
    if (!front().includes(APP)) throw new Error('The app closed instead');
  },
  async 'plans a dinner'() {
    await press(inApp, 'Week');
    await press(inApp, 'Add to Monday, dinner');
    await until('the recipe in the open dialog', () => inApp(`(e => e && (e.click(), true))(document.querySelector('dialog:modal .opt'))`));
    await until('the recipe on Monday', () => inApp(`document.querySelector('.day')?.innerText.includes('Fiskesuppe')`));
    shoot('week');
  },
  async 'takes a shared text while it is open'() {
    share(`-t text/plain --es android.intent.extra.TEXT "'Vafler: 3 egg, 5 dl mjolk og 200 g smor. Stek dem.'"`);
    await sees(inApp, 'Check the recipe');
    shoot('shared-text');
  },
  async 'takes a shared picture while it is closed, and reads it on the phone'() {
    sh(`am force-stop ${APP}`);
    adb('push', PICTURE, '/sdcard/Pictures/page.png');
    sh('content call --uri content://media --method scan_volume --arg external_primary');
    const id = await until('the picture in the gallery', () => sh('content query --uri content://media/external/images/media --projection _id').match(/_id=(\d+)/)?.[1]);
    const picture = `content://media/external/images/media/${id}`;
    // An app that shares a picture lets this one read it. This command only does that for the address in -d.
    sh(`am start -W -n ${activity} -a android.intent.action.SEND -d ${picture} -t image/png --grant-read-uri-permission --eu android.intent.extra.STREAM ${picture}`);
    await until('the picture to cut', () => inApp(`document.querySelector('.cut img')?.naturalWidth > 100`), 120);
    shoot('cut');
    // A photo takes a moment to cut, and the screen has to say so, or people press again.
    await inApp(`void new MutationObserver(() => window.saidSo ||= document.querySelector('.import')?.innerText.includes('Getting ready')).observe(document.body, { childList: true, characterData: true, subtree: true })`);
    await press(inApp, 'Read this');
    await sees(inApp, 'Check the recipe', 120);
    if (!await inApp('window.saidSo')) throw new Error('Nothing showed that the button was pressed');
    const log = adb('logcat', '-d', '-s', 'SonkinRecipes');
    if (!/Read \d+ lines in 1 pictures on this phone/.test(log)) throw new Error(`The phone did not read it:\n${log}`);
    shoot('shared-picture');
  },
  async 'opens the original in the picture viewer'() {
    await press(inApp, 'Original');
    await until('the original', () => inApp(`document.querySelector('.sheets img')?.naturalWidth > 100`));
    shoot('original');
    await inApp(`document.querySelector('.sheets a').click()`);
    await until('another app in front', () => !front().includes('MainActivity'));
    await sleep(2000);
    shoot('viewer');
    sh('input keyevent BACK');
    await until('the app in front', () => front().includes(APP));
    await sees(inApp, 'Check the recipe');
  },
  async 'imports a website that only lets people in'() {
    // The server refuses addresses at home, so this stands in for a site that refuses the server. It forbids eval, as many do.
    const site = createServer((_, answer) => answer.writeHead(200, { 'Content-Type': 'text/html', 'Content-Security-Policy': "script-src 'unsafe-inline'" }).end(`<!DOCTYPE html>
      <meta name="viewport" content="width=device-width"><title>Check</title><button onclick="document.body.innerHTML = document.querySelector('template').innerHTML">I am a person</button>
      <template><h1>Karri</h1><h2>Ingredients</h2><ul><li>1 kg potatoes</li><li>2 carrots</li></ul><h2>Method</h2><ol><li>Kok karrien.</li></ol></template>`)).listen(8090);
    try {
      await inApp(`document.querySelector('a.add').click()`);
      // The screen before this one also has a field for a link.
      await sees(inApp, 'Link to the recipe');
      await fill(inApp, 'input[inputmode=url]', `http://${SITE}/karri`);
      await press(inApp, 'Get recipe');
      await press(inApp, 'Open the page');
      await press(inWebsite, 'I am a person');
      await sees(inWebsite, 'Kok karrien.');
      shoot('website');
      await until('the button under the website', () => tap('Import this page'));
      await sees(inApp, 'Check the recipe');
      await until('the name of the recipe', () => inApp(`[...document.querySelectorAll('input')].some(i => i.value === 'Karri')`));
      shoot('website-imported');
    } finally {
      site.close();
      site.closeAllConnections();
    }
  },
  async 'updates itself'() {
    // Stands in for GitHub, and offers the app that is here already under a higher version.
    const file = readFileSync(apk);
    const github = createServer((request, answer) => {
      if (request.url !== '/latest') return answer.writeHead(200, { 'Content-Length': file.length }).end(file);
      answer.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify({
        tag_name: 'v99.0.0', html_url: 'http://10.0.2.2:8091/page',
        assets: [{ name: 'sonkin-recipes.apk', browser_download_url: 'http://10.0.2.2:8091/app.apk', size: file.length, digest: `sha256:${createHash('sha256').update(file).digest('hex')}` }],
      }));
    }).listen(8091);
    const installed = () => sh(`dumpsys package ${APP} | grep -m1 lastUpdateTime`);
    try {
      const before = installed();
      // On a real phone the person allows this the first time.
      sh(`appops set ${APP} REQUEST_INSTALL_PACKAGES allow`);
      await inApp(`document.querySelector('a.cog').click()`);
      await press(inApp, 'Check for updates');
      await sees(inApp, '99.0.0 is available');
      shoot('update');
      await press(inApp, 'Update');
      await until("Android's question", () => !front().includes('MainActivity'));
      shoot('install');
      await until('the button that installs', () => tap('(?:Update|UPDATE|Install|INSTALL)'));
      await until('the new version', () => installed() !== before);
      // Android closes an app that it updates, and cannot start it until it is done. This button only comes then.
      await until('the button that opens the app again', () => tap('(?:Open|OPEN)'));
      await sees(inApp, 'Fiskesuppe', 120);
    } finally {
      github.close();
      github.closeAllConnections();
    }
  },
  async 'shows the phone in settings, and signs out'() {
    await inApp(`document.querySelector('a.cog').click()`);
    await sees(inApp, 'This phone');
    await sees(inApp, SERVER);
    shoot('settings');
    await press(inApp, 'Sign out');
    await sees(inApp, 'Sign in with the browser');
    const left = await api('/api/phones');
    if (left.length !== 0) throw new Error('The server still knows the phone');
  },
};

let failed = 0;
for (const [name, step] of Object.entries(steps)) {
  try {
    await step();
    console.log(`✓ ${name}`);
  } catch (e) {
    failed++;
    console.log(`✗ ${name}\n  ${e.message}`);
    try { shoot('failed'); } catch { /* The phone itself may be gone. */ }
    try { console.log(`  The app shows: ${JSON.stringify((await inApp('location.pathname + document.body.innerText + [...document.images].map(i => `${i.currentSrc.slice(0, 80)} ${i.naturalWidth}`).join()')).slice(0, 1500))}`); } catch (gone) { console.log(`  ${gone.message}`); }
  }
}
writeFileSync(`${shots}/log.txt`, adb('logcat', '-d'));
if (failed) {
  console.log(adb('logcat', '-d', '-s', 'SonkinRecipes', 'AndroidRuntime:E', 'chromium', 'DOTNET').split('\n').filter(l => !/child_process|Child process|conscrypt|okhttp/.test(l)).slice(-60).join('\n'));
  // Why the app is gone, if it is: a crash in native code, or Android taking back its memory.
  console.log(adb('logcat', '-d', '-b', 'all', '-s', 'DEBUG', 'libc:F', 'lowmemorykiller', 'ActivityManager', 'am_kill', 'am_proc_died', 'am_crash').split('\n').filter(l => /DEBUG|libc|lowmem/.test(l) || l.includes(APP)).slice(-80).join('\n'));
}
process.exit(failed ? 1 : 0);
