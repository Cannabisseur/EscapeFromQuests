// Checks the WebView2 side of wwwroot/js/transport.js against a stand-in for window.chrome.webview,
// following "Messages between interface and app" in docs/CONTRACT.md.
// Run: node src/TarkovApp.Ui/tools/test-transport.mjs
import assert from 'node:assert/strict';
import { createTransport } from '../wwwroot/js/transport.js';

const sent = [];
let receive;
globalThis.window = {
  chrome: {
    webview: {
      addEventListener: (type, listener) => { assert.equal(type, 'message'); receive = listener; },
      postMessage: message => sent.push(message),
    },
  },
};

const transport = await createTransport();
assert.equal(transport.kind, 'app', 'inside the app the mock is never used');

// A request carries an id, a method and params; the answer with that id settles it.
const state = transport.request('app.state');
const list = transport.request('quests.get', { id: 'abc' });
assert.deepEqual(sent, [
  { id: 1, method: 'app.state', params: {} },
  { id: 2, method: 'quests.get', params: { id: 'abc' } },
]);
receive({ data: { id: 2, result: { name: 'second' } } });
receive({ data: JSON.stringify({ id: 1, result: { mode: 'pve' } }) }); // PostWebMessageAsString
assert.deepEqual(await state, { mode: 'pve' });
assert.deepEqual(await list, { name: 'second' });

const failed = transport.request('maps.get', { map: 'nowhere' });
receive({ data: { id: 3, error: { message: 'No such map.' } } });
await assert.rejects(failed, /No such map\./);

// A request that waits on the player (a dialog) is given no time limit.
let limits = 0;
const realTimeout = globalThis.setTimeout;
globalThis.setTimeout = (...args) => { limits += 1; return realTimeout(...args); };
const picked = transport.request('settings.pickFolder', { key: 'gameFolder' }, { untimed: true });
assert.equal(limits, 0);
globalThis.setTimeout = realTimeout;
receive({ data: { id: 4, result: null } });
assert.equal(await picked, null);

// Events reach their listeners; anything else is ignored.
const heard = [];
const off = transport.on('raid.changed', raid => heard.push(raid));
receive({ data: { event: 'raid.changed', data: null } });
receive({ data: 'not json' });
receive({ data: { id: 99, result: 1 } });
receive({ data: null });
off();
receive({ data: { event: 'raid.changed', data: { map: 'customs' } } });
assert.deepEqual(heard, [null]);

console.log('ok  requests, answers, errors and events through window.chrome.webview');
process.exit(0);
