// Checks the map screen's pin filters (with what a raid does to the extract ones), what a pin's
// popup and hover card say, and where the arrow keys lead from a pin.
// Run: node src/TarkovApp.Ui/tools/test-map.mjs
import assert from 'node:assert/strict';
import { FILTERS, filtersNow, questShown, raidChanged, shownBy, switched } from '../wwwroot/js/map/filters.js';
import { pinAfter } from '../wwwroot/js/map/keys.js';
import { renderLists } from '../wwwroot/js/map/lists.js';
import { pinCard, pinPopup } from '../wwwroot/js/map/popups.js';
import { installDom } from './dom-stub.mjs';

/* ---- filters --------------------------------------------------------------------------------- */

const exit = faction => ({ kind: 'extract', faction });
const all = Object.fromEntries(FILTERS.map(filter => [filter.id, true]));
const onlyPmc = shownBy({ ...all, 'extract-scav': false });
assert.equal(onlyPmc(exit('pmc')), true);
assert.equal(onlyPmc(exit('scav')), false);
assert.equal(onlyPmc(exit('shared')), true, 'an exit both sides use stays');
assert.equal(onlyPmc(exit(null)), true, 'so does one whose side the data does not give');
assert.equal(shownBy({ ...all, 'extract-pmc': false, 'extract-scav': false })(exit('shared')), false);
assert.equal(shownBy({ ...all, boss: false })({ kind: 'boss' }), false);

const raid = { side: 'pmc', startedAt: '2026-12-31T10:00:00Z' };
const next = { side: 'scav', startedAt: '2026-12-31T11:00:00Z' };
let choice = { own: all, byHand: null };
const inForce = (during, follow = true) => filtersNow(choice.own, during, follow, choice.byHand);
const sides = filters => [filters['extract-pmc'], filters['extract-scav']];

assert.deepEqual(sides(inForce(null)), [true, true]);
assert.deepEqual(sides(inForce(raid)), [true, false], 'a PMC raid leaves only PMC extracts');
assert.deepEqual(sides(inForce(next)), [false, true], 'a Scav raid only Scav extracts');
assert.deepEqual(sides(inForce({ ...raid, side: null })), [true, true], 'an unknown side changes nothing');
assert.deepEqual(sides(inForce(raid, false)), [true, true], 'switched off');
assert.equal(raidChanged(choice.own, raid, true, choice.byHand), 'pmc');
assert.equal(raidChanged(choice.own, null, true, choice.byHand), null);
assert.equal(raidChanged({ ...all, 'extract-scav': false }, raid, true, null), null, 'nothing to say when nothing changed');

// By hand during a raid: holds for that raid, and the earlier choice is back after it.
choice = switched(choice, 'extract-scav', true, raid, true);
assert.deepEqual(sides(inForce(raid)), [true, true]);
assert.equal(raidChanged(choice.own, raid, true, choice.byHand), null);
choice = switched(choice, 'extract-pmc', false, raid, true);
assert.deepEqual(sides(inForce(raid)), [false, true]);
assert.deepEqual(sides(inForce(null)), [true, true]);
assert.deepEqual(sides(inForce(next)), [false, true], 'the next raid starts fresh');
assert.equal(choice.own, all);

// Any other filter, and any filter outside a raid, is your own choice.
choice = switched(choice, 'boss', false, raid, true);
assert.equal(choice.own.boss, false);
choice = switched(choice, 'extract-scav', false, null, true);
assert.equal(choice.own['extract-scav'], false);
choice = switched(choice, 'extract-pmc', false, { ...raid, side: null }, true);
assert.equal(choice.own['extract-pmc'], false);
console.log('ok  pin filters, and extracts that follow the raid');

/* ---- quests hidden by hand ------------------------------------------------------------------- */

const seen = questShown(new Set(['q1']), new Set(['asked']));
const owned = (questId, kind, id = 'p') => ({ questId, kind, id });
assert.equal(seen(owned('q1', 'objective')), false);
assert.equal(seen(owned('q1', 'key')), false, 'its door goes too');
assert.equal(seen(owned('q2', 'key')), true, 'the same door for another quest stays');
assert.equal(seen(owned('q1', 'extract')), true, 'an exit stays, whoever needs it');
assert.equal(seen(owned('q1', 'transit')), true);
assert.equal(seen(owned(null, 'story')), true);
assert.equal(seen(owned('q1', 'objective', 'asked')), true, 'what you asked to see shows');

/* ---- popups ---------------------------------------------------------------------------------- */

installDom();
const lines = element => [element].flat(9).filter(Boolean)
  .flatMap(node => node.all()).filter(node => ['p', 'button'].includes(node.tag)).map(node => node.textContent);
const floors = [{ id: 'ground', name: 'Ground', extents: [] }];
const detail = {
  floors,
  pins: [
    { id: 'k1', kind: 'key', questId: 'q1', objectiveId: 'o1', title: 'Dorm room 206 key' },
    { id: 'k2', kind: 'key', questId: 'q2', objectiveId: null, title: 'Another quest\'s key' },
  ],
};

const opened = [];
const extract = { id: 'e1', kind: 'extract', title: 'ZB-1011', subtitle: 'Extract', faction: null, questId: 'q1', y: 0 };
const popup = pinPopup(extract, detail, id => opened.push(id));
assert.deepEqual(lines(popup), ['Extract', 'ZB-1011', 'Extract', 'Side not known', 'Open quest']);
popup.all().find(node => node.tag === 'button').listeners.click();
assert.deepEqual(opened, ['q1']);
assert.deepEqual(lines(pinPopup({ ...extract, faction: 'pmc', questId: null }, detail)), ['Extract', 'ZB-1011', 'Extract']);

assert.deepEqual(lines(pinCard({ ...extract, faction: 'scav', subtitle: 'Extract · Needs a paid ticket' }, detail, {})),
  ['Extract', 'ZB-1011', 'Used by: Scav', 'Needs a paid ticket']);
assert.deepEqual(lines(pinCard({ id: 't', kind: 'transit', title: 'To Woods', subtitle: 'Transit' }, detail, {})),
  ['Transit', 'To Woods']);

const spot = { id: 'p1', kind: 'objective', objectiveType: 'plantItem', questId: 'q1', objectiveId: 'o1', title: '<b>Delivery</b>', subtitle: 'Stash the letter', y: 0 };
const asked = [];
const answers = {
  questDetail: id => {
    asked.push(id);
    return { objectives: [{ id: 'o1', count: 1, target: 3, foundInRaid: true, anyItem: false, pinIds: ['p1', 'k1'], items: [{ name: 'Letter', count: 3 }] }], requiredKeys: [] };
  },
  traderOf: () => 'Prapor',
};
assert.deepEqual(lines(pinCard(spot, detail, answers)), [
  'Quest: Plant', '<b>Delivery</b>', 'Trader: Prapor', 'Stash the letter', 'Count: 1 of 3', 'Item: Letter x3',
  'Must be found in raid', 'Key: Dorm room 206 key',
]);
assert.deepEqual(asked, ['q1']);
const title = [pinCard(spot, detail, answers)].flat(9).filter(Boolean)[1];
assert.equal(title.all().filter(node => node.tag === 'b').length, 0, 'a title is text, never markup');
// While the quest is still asked for, the card says what the pin itself knows.
assert.deepEqual(lines(pinCard(spot, detail, { questDetail: () => null, traderOf: () => undefined })),
  ['Quest: Plant', '<b>Delivery</b>', 'Stash the letter']);
console.log('ok  pin popup and hover card');

/* ---- the list beside the map --------------------------------------------------------------------- */

const beside = (hidden, hide = () => {}) => {
  const box = document.createElement('div');
  renderLists(box, {
    detail: {
      floors,
      pins: [{ ...spot, title: 'Delivery' }, { ...spot, id: 'p2', questId: 'q2', objectiveId: 'o2', title: 'Other', subtitle: 'Find it' },
        { id: 'k1', kind: 'key', questId: 'q1', title: 'Dorm key', y: 0 }],
      unplaced: [{ questId: 'q1', objectiveId: 'o3', questName: 'Delivery', text: 'Survive', hint: '', anyMap: false }],
    },
    questName: () => null,
    selection: { quest: null, focus: null, pinIds: new Set() },
    anyOpen: false,
    hidden: new Set(hidden),
    actions: { hide, focus() {}, open() {}, showObjective() {}, anyToggled() {}, typeIcon: type => type },
  });
  return box;
};
const eyes = box => box.querySelectorAll('.group-eye').map(eye => [eye.dataset.focus, eye.attributes['aria-pressed']]);
assert.deepEqual(eyes(beside([])), [['eye:q1:pin', 'true'], ['eye:q2:pin', 'true'], ['eye:q1:list', 'true']]);
assert.deepEqual(eyes(beside(['q1'])), [['eye:q1:pin', 'false'], ['eye:q2:pin', 'true'], ['eye:q1:list', 'false']]);
assert.match(beside([]).textContent, /Stash the letter.*Find it.*Dorm key.*Survive/);
const folded = beside(['q1']).textContent;
assert.ok(/Delivery/.test(folded) && /Find it/.test(folded), 'a hidden quest keeps its name, and others their objectives');
assert.ok(!/Stash the letter|Survive|Dorm key/.test(folded), 'its own objectives are folded away in both lists');
assert.match(folded, /1 quest hidden/);

const calls = [];
const press = (box, focus) => box.querySelector(`[data-focus="${focus}"]`).listeners.click();
press(beside([], (ids, on) => calls.push([ids, on])), 'eye:q2:pin');
press(beside(['q2'], (ids, on) => calls.push([ids, on])), 'eye:q2:pin');
press(beside(['q2', 'elsewhere'], (ids, on) => calls.push([ids, on])), 'eyes-show');
press(beside(['q2'], (ids, on) => calls.push([ids, on])), 'eyes-hide');
assert.deepEqual(calls, [[['q2'], true], [['q2'], false], [['q2'], false], [['q1', 'q2'], true]], 'all means those of this map');
console.log('ok  quests shown and hidden one by one');

/* ---- the arrow keys on pins ------------------------------------------------------------------ */

const points = [
  { id: 'east', x: 300, y: 50 }, { id: 'west', x: 10, y: 200 }, { id: 'north', x: 120, y: 5 },
  { id: 'twin-b', x: 120, y: 90 }, { id: 'twin-a', x: 120, y: 90 }, { id: 'south', x: 90, y: 400 },
];
const walk = key => {
  const seen = [pinAfter(points, null, key === 'ArrowRight' || key === 'ArrowDown' ? 'Home' : 'End')];
  for (let i = 1; i < points.length; i += 1) seen.push(pinAfter(points, seen.at(-1), key));
  return seen;
};
assert.deepEqual(walk('ArrowRight'), ['west', 'south', 'north', 'twin-a', 'twin-b', 'east'], 'across the screen');
assert.deepEqual(walk('ArrowLeft'), walk('ArrowRight').toReversed());
assert.equal(pinAfter(points, 'north', 'ArrowDown'), 'east', 'and from top to bottom');
assert.equal(pinAfter(points, 'west', 'ArrowDown'), 'south');
assert.equal(pinAfter(points, 'east', 'ArrowUp'), 'north');
assert.equal(pinAfter(points, 'east', 'ArrowRight'), 'east', 'the ends hold');
assert.equal(pinAfter(points, 'west', 'ArrowLeft'), 'west');
assert.equal(pinAfter(points, 'twin-a', 'Home'), 'west');
assert.equal(pinAfter(points, 'twin-a', 'End'), 'east');
assert.equal(pinAfter([], null, 'Home'), null);
console.log('ok  arrow keys lead from pin to pin, to every one of them');
