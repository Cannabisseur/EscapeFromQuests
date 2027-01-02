// Back and Forward: what makes a step, what is put back, and that filters and searches are none.
// Run: node src/TarkovApp.Ui/tools/test-history.mjs   (after make-mock.mjs)
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { installDom, Node } from './dom-stub.mjs';

installDom();
globalThis.window = { matchMedia: () => ({ matches: false, addEventListener() {} }), addEventListener() {}, removeEventListener() {} };
globalThis.CSS = { escape: text => text };
// the screens remember their filters here, as in the app
const stored = new Map();
Object.defineProperty(globalThis, 'localStorage', {
  value: { getItem: key => stored.get(key) ?? null, setItem: (key, value) => stored.set(key, String(value)) },
});

const { bindHistoryInput, createHistory, keepPlace } = await import('../wwwroot/js/history.js');
const { parseHash, setKeeper } = await import('../wwwroot/js/router.js');
const { createHistoryBar } = await import('../wwwroot/js/ui/history-bar.js');
const { createApp } = await import('../wwwroot/js/app.js');
const { createMockTransport } = await import('../wwwroot/js/mock-transport.js');
const { createQuestsScreen } = await import('../wwwroot/js/screens/quests.js');
const { createItemsScreen } = await import('../wwwroot/js/screens/items.js');

const route = hash => parseHash(hash);

// ---- what makes a step ---------------------------------------------------------------------------
// screens that only remember what they were told
const told = [];
function fake(name) {
  const screen = {
    name, thing: '', filter: '', scroll: { scrollTop: 0 },
    place: () => `${name} ${screen.thing}`.trim(),
    isAt: to => !to.arg || to.arg === screen.thing,
    show(to) { if (to.arg) screen.thing = to.arg; told.push(`show ${name}`); },
    snapshot: () => ({ thing: screen.thing, filter: screen.filter }),
    restore(state) { Object.assign(screen, state); told.push(`restore ${name}`); },
    scrollers: () => ({ list: screen.scroll }),
  };
  return screen;
}
const screens = { maps: fake('maps'), items: fake('items'), wiki: fake('wiki') };
const addresses = [];
const kept = [];
let history = createHistory({
  display: name => screens[name],
  address: to => addresses.push(`${to.screen}/${to.arg}`),
  keep: (screen, entry) => { kept.push(entry.scrolls); return null; },
});
const labels = () => [history.before()?.label ?? null, history.after()?.label ?? null];

history.go(route('#/items'));
assert.deepEqual(labels(), [null, null], 'nowhere to go at first');
assert.equal(history.back(), false);
history.go(route('#/items'));
assert.deepEqual(labels(), [null, null], 'the screen you are on is no step');
screens.items.filter = 'keys';
screens.items.scroll.scrollTop = 120;
history.go(route('#/maps/customs'));
assert.deepEqual(labels(), ['items', null], 'another screen is one step');
history.go(route('#/maps/woods'));
assert.deepEqual(labels(), ['maps customs', null], 'so is another map');
history.go(route('#/maps/reserve'), { replace: true });
assert.deepEqual(labels(), ['maps customs', null], 'a move the player did not ask for is none');
assert.equal(screens.maps.thing, 'reserve');

screens.items.filter = 'changed since';
assert.equal(history.back(), true);
assert.equal(screens.maps.thing, 'customs');
assert.deepEqual(labels(), ['items', 'maps reserve']);
assert.equal(history.back(), true);
assert.equal(screens.items.filter, 'keys', 'the state as it was when the screen was left');
assert.deepEqual(kept.at(-1), { list: 120 }, 'with its scroll');
assert.equal(history.forward(), true);
assert.equal(history.forward(), true);
assert.equal(screens.maps.thing, 'reserve');
assert.deepEqual(labels(), ['maps customs', null]);

// a screen that moves by itself to another thing
screens.maps.thing = 'factory';
history.moved(route('#/maps/factory'));
assert.equal(addresses.at(-1), 'maps/factory');
history.go(route('#/wiki/a'));
history.leaving(); // another quest picked on the wiki
screens.wiki.thing = 'b';
assert.equal(history.before().label, 'wiki a');
history.back();
assert.equal(screens.wiki.thing, 'a', 'back to the quest before');
history.go(route('#/items'));
assert.deepEqual(labels(), ['wiki a', null], 'going on from the past drops what lay ahead');

assert.deepEqual(history.earlier().map(place => place.label), ['maps customs', 'maps factory']);
history.jump(history.earlier()[0].index);
assert.equal(screens.maps.thing, 'customs');
assert.equal(history.after().label, 'maps factory');
history.clear(); // the game mode changed
assert.deepEqual(labels(), [null, null]);

history = createHistory({ display: name => screens[name], limit: 3 });
for (const map of ['a', 'b', 'c', 'd', 'e']) history.go(route(`#/maps/${map}`));
assert.equal(history.back() && history.back(), true);
assert.equal(history.back(), false, 'only so many are kept');

// ---- the bar -------------------------------------------------------------------------------------
const bar = createHistoryBar(history);
const [back, forward] = bar.el.all().filter(node => node.tag === 'button');
bar.render();
assert.equal(back.textContent, 'Back');
assert.equal(back.attributes['aria-disabled'], 'true');
assert.equal(forward.attributes['aria-disabled'], 'false');
assert.match(forward.attributes['aria-label'], /^Forward to maps d$/);
history.forward();
history.forward();
bar.render();
assert.equal(back.textContent, 'Back to maps d');
assert.equal(forward.attributes['aria-disabled'], 'true');
assert.match(bar.el.textContent, /Earlier:maps c/);

// ---- keys and mouse buttons ----------------------------------------------------------------------
const heard = {};
const target = { addEventListener: (type, handler) => { heard[type] = handler; }, removeEventListener() {} };
const moves = [];
let modal = false;
bindHistoryInput(target, { back: () => moves.push('back'), forward: () => moves.push('forward') }, { blocked: () => modal });
const press = (type, data) => {
  const event = { stopped: 0, prevented: 0, preventDefault() { this.prevented += 1; }, stopImmediatePropagation() { this.stopped += 1; }, ...data };
  heard[type](event);
  return event;
};
const alt = press('keydown', { key: 'ArrowLeft', altKey: true });
assert.deepEqual([alt.prevented, alt.stopped], [1, 1], 'nothing else acts on the press');
press('keydown', { key: 'ArrowRight', altKey: true });
press('keydown', { key: 'BrowserBack' });
assert.equal(press('keydown', { key: 'ArrowLeft' }).prevented, 0, 'an arrow alone is the screen\'s');
press('keydown', { key: 'ArrowLeft', altKey: true, ctrlKey: true });
press('keydown', { key: 'ArrowUp', altKey: true });
assert.deepEqual(moves.splice(0), ['back', 'forward', 'back']);
assert.equal(press('mousedown', { button: 3 }).prevented, 1);
press('mouseup', { button: 3 });
press('auxclick', { button: 3 });
press('mouseup', { button: 4 });
press('mouseup', { button: 0 });
assert.deepEqual(moves.splice(0), ['back', 'forward'], 'one step for one press of a side button');
press('keydown', { key: 'ArrowLeft', altKey: true, repeat: true });
assert.deepEqual(moves, [], 'a key held down is one step, not one for every repeat');
modal = true;
press('keydown', { key: 'ArrowLeft', altKey: true });
press('mouseup', { button: 3 });
assert.deepEqual(moves, [], 'not while a dialog is open');

// ---- scroll is put back while the screen draws itself -------------------------------------------
// a list that cannot be scrolled further than its content is tall
const list = { tall: 0, at: 0, set scrollTop(value) { this.at = Math.min(value, this.tall); }, get scrollTop() { return this.at; } };
const waiting = [];
const players = {};
let time = 0;
const options = {
  target: { addEventListener: (type, handler) => { players[type] = handler; }, removeEventListener: type => delete players[type] },
  wait: step => waiting.push(step),
  now: () => time,
  focusOn: () => true,
};
const tick = (ms = 30) => { time += ms; waiting.shift()?.(); };
keepPlace({ scrollers: () => ({ list }) }, { scrolls: { list: 500 } }, options);
assert.equal(list.scrollTop, 0, 'nothing there yet');
tick();
list.tall = 900;
tick();
assert.equal(list.scrollTop, 500, 'there once the content is');
list.at = 0; // drawn again from the top
tick();
assert.equal(list.scrollTop, 500);
tick(2000);
assert.equal(waiting.length, 0, 'and then let be');
keepPlace({ scrollers: () => ({ list }) }, { scrolls: { list: 100 } }, options);
players.wheel({});
list.at = 40;
tick();
assert.equal(list.scrollTop, 40, 'the player\'s own scrolling ends it');
assert.equal(players.wheel, undefined);

// going from place to place is not taking over; anything else is
const held = keepPlace({ scrollers: () => ({}) }, {}, options);
const plain = { closest: () => null };
players.keydown({ key: 'Alt', altKey: true, target: plain });
players.keydown({ key: 'ArrowLeft', altKey: true, target: plain });
players.keydown({ key: 'BrowserForward', target: plain });
players.pointerdown({ button: 3, target: plain });
players.pointerdown({ button: 0, target: { closest: () => ({}) } }); // the bar, or a link
players.keydown({ key: 'Enter', target: { closest: () => ({}) } });
assert.equal(held.holding(), true);
players.pointerdown({ button: 0, target: plain });
assert.equal(held.holding(), false);
tick(5000);
waiting.length = 0;

// Back twice in a hurry: the place in between was not all there yet, and keeps what it had
const late = []; // what a screen does once its data is in
const slow = name => {
  const screen = fake(name);
  screen.restore = state => {
    Object.assign(screen, { thing: state.thing, filter: '' });
    late.push(() => { screen.filter = state.filter; });
  };
  return screen;
};
const places = { items: slow('items'), maps: slow('maps'), wiki: slow('wiki') };
const hurried = createHistory({ display: name => places[name], keep: (screen, entry) => keepPlace(screen, entry, options) });
for (const name of ['items', 'maps', 'wiki']) {
  hurried.go(route(`#/${name}`));
  places[name].filter = `${name} filter`;
}
hurried.back();
hurried.back(); // before the map's data is in
late.splice(0).forEach(step => step());
hurried.forward();
late.splice(0).forEach(step => step());
assert.equal(places.maps.filter, 'maps filter');
// and once the player has touched it, what is on show counts again
players.wheel({ target: plain });
places.maps.filter = 'changed by hand';
hurried.back();
late.splice(0).forEach(step => step());
hurried.forward();
late.splice(0).forEach(step => step());
assert.equal(places.maps.filter, 'changed by hand');
waiting.length = 0;

// a folded group the player had opened
const group = title => {
  const box = new Node('details');
  const summary = new Node('summary');
  summary.textContent = title;
  box.append(summary);
  return box;
};
const page = new Node('div');
const [imports, counted] = [group('Every import'), group('Which quests count')];
page.append(imports, counted);
keepPlace({ el: page }, { unfolded: ['Every import'] }, options);
assert.deepEqual([imports.open, Boolean(counted.open)], [true, false]);
tick(2000);
assert.equal(waiting.length, 0);

// ---- the real screens: filters and searches are no step, and all of it comes back ---------------
const load = async name => JSON.parse(await readFile(new URL(`../wwwroot/mock/${name}`, import.meta.url), 'utf8'));
const app = createApp(createMockTransport({ load }));
app.state.appState = await app.call('app.state');
const made = {};
const factories = { quests: createQuestsScreen, items: createItemsScreen };
const scrollDone = [];
history = createHistory({
  display: name => (made[name] ??= factories[name](app)),
  keep: (screen, entry) => keepPlace(screen, entry, {
    target: { addEventListener() {}, removeEventListener() {} }, wait: step => scrollDone.push(step), focusOn: () => true,
  }),
});
setKeeper({ go: (to, how) => history.go(to, how), leaving: () => history.leaving(), moved: to => history.moved(to) });

const settle = async () => { for (let i = 0; i < 6; i += 1) await new Promise(done => setTimeout(done, 5)); };
const nodes = name => made[name].el.all();
const find = (name, test) => nodes(name).find(test);
const search = name => find(name, node => node.tag === 'input' && node.attributes.type === 'search');
const fire = (node, type, more = {}) => node.listeners[type]({ target: { closest: () => null }, preventDefault() {}, ...more });
const type = (name, text) => { search(name).value = text; fire(search(name), 'input'); };
const byClass = (name, cls) => nodes(name).filter(node => node.className.split(' ').includes(cls));
const tab = (name, id) => find(name, node => node.dataset.tab === id);
const rows = () => byClass('quests', 'quest');
const selectedName = () => byClass('quests', 'selected')[0]?.querySelector('.quest-name')?.textContent;

history.go(route('#/quests'));
await settle();
type('quests', 'the');
const filters = nodes('quests').filter(node => node.tag === 'input' && node.attributes.type === 'checkbox');
filters[2].checked = true; // finished and failed
fire(filters[2], 'change');
fire(byClass('quests', 'sort')[3], 'click'); // by name
fire(tab('quests', 'operational'), 'click');
fire(tab('quests', 'side'), 'click');
fire(rows()[4], 'click'); // a row opens in place
await settle();
assert.equal(history.before(), null, 'a search, a filter, a sort, a tab and a row are no steps');
const opened = selectedName();
assert.ok(opened);
const order = rows().map(row => row.dataset.id);
byClass('quests', 'table-scroll')[0].scrollTop = 300;

history.go(route('#/items'));
await settle();
assert.equal(history.before().label, `Quests: ${opened}`);
type('items', 'a');
fire(tab('items', 'keys'), 'click');
const everything = find('items', node => node.dataset.scope === 'all');
fire(everything, 'click');
await settle();
assert.equal(history.before().label, `Quests: ${opened}`, 'still one step');
assert.deepEqual(history.earlier(), []);
byClass('items', 'need-scroll')[0].scrollTop = 80;

byClass('quests', 'table-scroll')[0].scrollTop = 0; // as a screen drawn again would be
type('quests', 'something else');
assert.equal(history.back(), true);
await settle();
scrollDone.splice(0).forEach(step => step());
assert.equal(search('quests').value, 'the');
assert.equal(filters[2].checked, true);
assert.equal(selectedName(), opened, 'the row is open again');
assert.deepEqual(rows().map(row => row.dataset.id), order, 'in the same order');
assert.equal(byClass('quests', 'table-scroll')[0].scrollTop, 300, 'where it was scrolled to');
assert.equal(history.after().label, 'Items: Keys');

byClass('items', 'need-scroll')[0].scrollTop = 0;
assert.equal(history.forward(), true);
await settle();
scrollDone.splice(0).forEach(step => step());
assert.equal(search('items').value, 'a');
assert.equal(tab('items', 'keys').attributes['aria-selected'], 'true');
assert.equal(find('items', node => node.dataset.scope === 'all').attributes['aria-pressed'], 'true');
assert.equal(byClass('items', 'need-scroll')[0].scrollTop, 80);

console.log('ok  steps, what is put back, keys and mouse, and no steps for filters and searches');
process.exit(0);
