// Checks the one script the app adds to the wiki view (src/TarkovApp.App/WikiAds/page.js): it adds
// the style sheet to the wiki's own top-level pages, once their body says they are such, and does
// nothing anywhere else or besides.
// Run: node src/TarkovApp.Ui/tools/test-wikiads.mjs
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';

const read = name => readFile(new URL(`../../TarkovApp.App/WikiAds/${name}`, import.meta.url), 'utf8');
const script = (await read('page.js')).trimEnd();
const css = await read('page.css');
const WIKI = 'escapefromtarkov.fandom.com';

// Runs the script as the app does, as a document at this address is created, then lets the parser
// add a head and a body with this class (no body at all when null). The document is only as much as
// the script may touch: reaching for anything else of it fails.
function run(address, { frame = false, bodyClass = 'is-gamepedia mediawiki ltr', parsed = false } = {}) {
  const window = {};
  window.top = frame ? {} : window;
  const before = { name: 'the page\'s own sheet' };
  const body = bodyClass === null ? null : { classList: { contains: name => bodyClass.split(' ').includes(name) } };
  let there = parsed ? body : null;
  const held = { adoptedStyleSheets: [before], get body() { return there; } };
  const only = name => assert.ok(['adoptedStyleSheets', 'body'].includes(name), `the script reached for document.${String(name)}`);
  const document = new Proxy(held, {
    get: (target, name) => { only(name); return target[name]; },
    set: (target, name, value) => { assert.equal(name, 'adoptedStyleSheets'); target[name] = value; return true; },
  });
  class CSSStyleSheet {
    replaceSync(text) { this.text = text; }
  }
  const watchers = [];
  class MutationObserver {
    constructor(changed) { this.changed = changed; }
    observe() { watchers.push(this); this.on = true; }
    disconnect() { this.on = false; }
  }
  const { protocol, hostname } = new URL(address);
  vm.runInNewContext(`${script}(${JSON.stringify(css)}, ${JSON.stringify(WIKI)});`,
    { window, location: { protocol, hostname }, document, CSSStyleSheet, MutationObserver });
  const sheets = () => {
    assert.equal(held.adoptedStyleSheets[0], before, 'the page keeps its own style sheets');
    // copied into an array of this realm, or the comparison would see two kinds of array
    return Array.from(held.adoptedStyleSheets).slice(1).map(sheet => sheet.text);
  };
  const early = sheets();
  for (const parse of [() => {}, () => { there = body; }, () => {}]) {
    parse();
    for (const watcher of watchers.filter(w => w.on)) watcher.changed();
  }
  if (body) assert.ok(watchers.every(w => !w.on), 'nothing keeps watching a page that has its body');
  return { early, sheets: sheets(), watched: watchers.length };
}

for (const address of [`https://${WIKI}/wiki/Booze`, `https://${WIKI}/wiki/Booze#Guide`]) {
  assert.deepEqual(run(address), { early: [], sheets: [css], watched: 1 }, address);
}
assert.deepEqual(run(`https://${WIKI}/wiki/Booze`, { parsed: true }), { early: [css], sheets: [css], watched: 0 });
console.log('ok  the style sheet is added to a page of the wiki, as its body arrives');

for (const bodyClass of ['', 'no-js', 'cf-challenge', 'not-mediawiki mediawiki-like']) {
  assert.deepEqual(run(`https://${WIKI}/wiki/Booze`, { bodyClass }).sheets, [], `body class "${bodyClass}"`);
}
assert.deepEqual(run(`https://${WIKI}/wiki/Booze`, { bodyClass: null }).sheets, [], 'no body');
console.log('ok  a check page or any other page of the host gets nothing');

const nothing = { early: [], sheets: [], watched: 0 };
assert.deepEqual(run(`https://${WIKI}/wiki/Booze`, { frame: true }), nothing, 'a frame, even of the wiki');
for (const address of [
  'https://auth.fandom.com/signin', 'https://www.fandom.com/', 'https://community.fandom.com/wiki/Help',
  `https://sub.${WIKI}/wiki/A`, `https://${WIKI}.example.org/wiki/A`, 'https://challenges.cloudflare.com/x',
  'https://geo.captcha-delivery.com/captcha/', `http://${WIKI}/wiki/A`, 'about:blank', 'data:text/html,x',
]) {
  assert.deepEqual(run(address), nothing, address);
}
console.log('ok  and to no frame, other site or other kind of address');
