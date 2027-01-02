// Checks the map screen's pin filters (with what a raid does to the extract ones), what a pin's
// popup and hover card say, and where the arrow keys lead from a pin.
// Run: node src/TarkovApp.Ui/tools/test-map.mjs
import assert from 'node:assert/strict';
import { bringNotes, bringRows } from '../wwwroot/js/map/bring.js';
import { fromYou, nearStops, wayTo } from '../wwwroot/js/map/btr.js';
import { FILTERS, filtersNow, pointedAt, questShown, raidChanged, shownBy, switched } from '../wwwroot/js/map/filters.js';
import { pinAfter } from '../wwwroot/js/map/keys.js';
import { renderLists } from '../wwwroot/js/map/lists.js';
import { nextStep, storyRows } from '../wwwroot/js/map/story.js';
import { aboveOf, pinPictures, shotOf } from '../wwwroot/js/map/pictures.js';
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

const beside = (hidden, hide = () => {}, more = {}) => {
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
    bringOpen: true,
    mapName: map => map,
    actions: { hide, focus() {}, open() {}, showObjective() {}, anyToggled() {}, bringToggled() {}, typeIcon: type => type },
    ...more,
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

const held = { quest: 'q1', focus: 'q1', pinIds: new Set(['a', 'b']) };
assert.equal(pointedAt(held, [{ id: 'a' }, { id: 'b' }]), true);
assert.equal(pointedAt(held, [{ id: 'b' }]), false, 'one place of a shown quest is a new choice');
assert.equal(pointedAt(held, [{ id: 'a' }, { id: 'b' }, { id: 'c' }]), false);
assert.equal(pointedAt({ pinIds: new Set() }, []), false);
assert.equal(beside([], undefined, { selection: { quest: 'q2', focus: 'q2', pinIds: new Set(['p2']) } }).querySelector('[data-focus="quest:q2"]').attributes.title, 'Let go of these pins');
console.log('ok  a second click lets go');

/* ---- what to bring ------------------------------------------------------------------------------- */

const need = (questId, objectiveId, type, count, ids, more) => ({
  questId, questName: `Quest ${questId}`, objectiveId, type, text: 'Do it', count, foundInRaid: false, questItem: false,
  findOn: null, anyMap: false, items: ids.map(id => ({ id, name: `Item ${id}`, iconUrl: null, count })), ...more,
});
const bring = {
  lines: [
    need('q1', 'o1', 'plantItem', 2, ['a'], { foundInRaid: true }), need('q2', 'o2', 'mark', 1, ['a']),
    need('q1', 'o1b', 'plantItem', 1, ['a']), need('q2', 'o4', 'useItem', 1, ['c', 'b', 'd', 'e']),
    need('q1', 'o5', 'plantQuestItem', 1, ['Aa'], { questItem: true, findOn: ['Woods'] }),
  ],
  owned: { a: { have: 1, haveFir: 1 } },
};
const say = { questName: () => null, mapName: map => map, map: 'customs' };
const rowsFor = (...off) => bringRows(bring, line => !off.includes(line.questId));
assert.deepEqual(rowsFor().map(row => [row.name, row.count]), [
  ['Any of: Item c, Item b, Item d and 1 more', 1], ['Item a', 4], ['Item Aa', 1],
], 'one row for an item, whatever needs it; quest items last');
assert.deepEqual(rowsFor().map(row => bringNotes(row, say)), [
  ['Use: Quest q2'],
  ['Plant (3): Quest q1', 'Mark a spot: Quest q2', '2 must be found in raid', 'You have 2, which is not enough'],
  ['Plant: Quest q1', 'Quest item: find it first, on Woods'],
]);
assert.deepEqual(rowsFor('q1').map(row => [row.name, row.count, row.enough]).slice(1), [['Item a', 1, true]], 'a hidden quest asks for nothing');
assert.deepEqual(rowsFor('q1', 'q2'), []);
const beforeQuests = beside([], undefined, { bring }).textContent;
assert.match(beforeQuests, /Bring to this map \(3\).*Item a x4.*Pinned here/);
assert.ok(!/Bring to this map/.test(beside(['q1', 'q2'], undefined, { bring }).textContent), 'nothing to bring, no heading');
const holding = { quest: null, focus: 'q1', pinIds: new Set() };
assert.match(beside(['q1', 'q2'], undefined, { bring, selection: holding }).textContent, /Bring to this map \(2\)/);
const shownPins = [];
press(beside([], undefined, { bring, actions: { hide() {}, focus: (pins, quest) => shownPins.push([pins.map(p => p.id), quest]), typeIcon: type => type } }), 'bring:a');
assert.deepEqual(shownPins, [[['p1', 'p2'], null]], 'a line shows where its items go');
assert.match(beside([], undefined, { bring: { error: 'no data' } }).textContent, /Could not load what to bring: no data/);
console.log('ok  what to bring to a map');

/* ---- the BTR's stops ----------------------------------------------------------------------------- */

const me = { x: 100, z: 100, yaw: 90 }; // looking along +x
const stop = (id, x, z) => ({ id, kind: 'btr', title: id, subtitle: 'BTR stop', x, y: 0, z });
assert.equal(wayTo(me, stop('s', 300, 100)), 'ahead');
assert.equal(wayTo(me, stop('s', 100, 0)), 'to your right');
assert.equal(wayTo(me, stop('s', 0, 100)), 'behind you');
assert.equal(wayTo(me, stop('s', 200, 200)), 'ahead to the left');
assert.equal(wayTo({ ...me, yaw: 350 }, stop('s', 100, 300)), 'ahead', 'north is north on both sides of 0');
assert.equal(fromYou(me, stop('s', 100, -44)), '140 m, to your right');
assert.equal(fromYou(me, stop('s', 103, 104)), 'you are at it');
const stops = [stop('far', 900, 100), stop('near', 150, 100), stop('next', 100, 300), { ...stop('exit', 101, 100), kind: 'extract' }];
assert.deepEqual(nearStops(me, stops).map(({ pin, metres }) => [pin.id, metres]), [['near', 50], ['next', 200]]);
assert.deepEqual(nearStops(null, stops), [], 'no screenshot, no guess');
assert.match(lines(pinCard(stops[1], detail, { ...answers, fromYou: pin => fromYou(me, pin) })).join('|'), /^BTR stop\|near\|From your last screenshot: 50 m, ahead\|.*not known/);
console.log('ok  the stops of the BTR near you');

/* ---- what comes next in the main story ------------------------------------------------------------ */

const told = (id, map, done, places = []) => ({ id, text: `Step ${id}`, map, done, confirmed: true, places: places.map((m, i) => ({ id: `${id}:${i}`, map: m, title: `At ${m}`, radius: 5, confirmed: true })) });
const chapter = (id, status, ...steps) => ({ id, name: `Chapter ${id}`, status, steps });
const story = [
  chapter('far', 'active', told('f1', 'woods', true), told('f2', 'reserve', false, ['reserve'])),
  chapter('talk', 'active', told('t1', null, false)),
  chapter('here', 'active', told('h1', null, false, ['woods', 'customs']), told('h2', 'customs', false, ['customs'])),
  chapter('vague', 'active', told('v1', 'customs', false)),
  chapter('later', 'open', told('l1', 'customs', false, ['customs'])), chapter('over', 'active', told('o1', 'customs', true)),
];
assert.equal(nextStep(story.at(-1)), null);
assert.deepEqual(storyRows(story, 'customs').map(row => [row.chapter.id, row.step.id, row.here, row.elsewhere.map(e => `${e.map}=${e.pin}`).join()]), [
  ['vague', 'v1', true, ''], ['here', 'h1', true, 'woods=h1:0'], ['talk', 't1', false, ''], ['far', 'f2', false, 'reserve=f2:0'],
], 'this map, then no map, then others; only chapters you have, and only their next step');
const done = [];
const nextBox = beside([], undefined, {
  story, storyOpen: true, detail: { map: 'customs', floors, unplaced: [], pins: [{ id: 'h1:1', kind: 'story', title: 'x', y: 0 }] },
  actions: { storyDone: (...args) => done.push(args), openMap: (...args) => done.push(args), focus: pins => done.push(pins.map(p => p.id)), typeIcon: type => type },
});
assert.match(nextBox.textContent, /Main story: do next \(4\).*Chapter vague.*no exact spot to show.*Set them under Story/);
press(nextBox, 'story:here');
press(nextBox, 'story-done:here');
press(nextBox, 'story-map:far:reserve');
assert.deepEqual(done, [['h1:1'], ['here', 'h1'], ['reserve', 'f2:0']]);
console.log('ok  what comes next in the main story');

/* ---- the pictures in the card of a pin ------------------------------------------------------------ */

const shotAt = (x, z, yaw, more = {}) => ({ url: 'data:image/png;base64,AA', x, y: 1, z, yaw, takenAt: '', ...more });
const thePlace = { id: 'o', kind: 'objective', questId: 'q1', objectiveId: 'o1', title: 'Here', x: 100, y: 1, z: 50 };
assert.equal(shotOf(thePlace, [shotAt(100, 30, 0), shotAt(85, 50, 90)]).metres, 15, 'the nearest that looks at it');
assert.equal(shotOf(thePlace, [shotAt(85, 50, 270), shotAt(100, 30, 355)]).metres, 20, 'not one that looks away');
assert.equal(shotOf(thePlace, [shotAt(101, 50, 180)]).metres, 1, 'right at it, whichever way');
assert.equal(shotOf(thePlace, [shotAt(100, 15, 0), shotAt(100, 45, 0, { y: 9 })]), null, 'too far, or on another floor');
const tiled = {
  projection: { rotation: 180, transform: [0.2, 100, 0.2, 100], maxZoom: 6 },
  floors: [{ id: 'base', name: 'Ground', tileUrl: 'https://assets.tarkov.dev/maps/x/{z}/{x}/{y}.png' },
    { id: 'two', name: '2nd', tileUrl: 'https://assets.tarkov.dev/maps/x2/{z}/{x}/{y}.png', extents: [{ height: [5, 9], bounds: null }] }],
  pins: [],
};
const above = aboveOf(thePlace, tiled);
assert.equal(above.across, 60);
// the spot, 2^5 (0.2 * -100 + 100) = 2560 and 2^5 (0.2 * 50 + 100) = 3520, is in the middle of the picture
const tileMid = above.tiles.find(tile => tile.left <= 0.5 && tile.left + tile.size > 0.5 && tile.top <= 0.5 && tile.top + tile.size * 1.6 > 0.5);
assert.equal(tileMid.url, 'https://assets.tarkov.dev/maps/x/5/10/13.png');
assert.ok(Math.min(...above.tiles.map(t => t.left)) <= 0 && Math.max(...above.tiles.map(t => t.left + t.size)) >= 1, 'it is covered');
assert.ok(aboveOf({ ...thePlace, y: 6 }, tiled).tiles.some(tile => tile.url.includes('/x2/')), 'the floor of the spot lies on the ground');
assert.equal(aboveOf({ ...thePlace, outline: [{ x: 150, z: 50 }] }, tiled).across, 180, 'an area is shown whole');
assert.equal(aboveOf(thePlace, { ...tiled, floors: [{ id: 'base', tileUrl: null }] }), null, 'a map that is only drawn has none');
assert.equal(aboveOf(thePlace, { ...tiled, floors: [{ id: 'base', tileUrl: 'https://elsewhere.example/{z}/{x}/{y}.png' }] }), null);
const captions = (...args) => pinPictures(...args)?.textContent ?? null;
assert.match(captions(thePlace, tiled, { shots: [shotAt(85, 50, 90)] }), /Your screenshot, from 15 m away.*From above, 60 m across/);
assert.match(captions(thePlace, tiled, { shots: [shotAt(85, 50, 90)], pictures: [{ url: 'data:image/png;base64,AA' }] }), /^Your picture of this stepFrom above/);
assert.equal(captions({ ...thePlace, x: null, y: null, z: null }, tiled, { shots: [shotAt(0, 0, 0)] }), null, 'no place, no picture of it');
assert.equal(captions(thePlace, { ...tiled, floors: [] }, { shots: [shotAt(85, 50, 90, { url: 'https://elsewhere.example/a.jpg' })] }), null);
const peeked = [];
const rowsBeside = beside([], undefined, { actions: { peek: pin => peeked.push(pin.id), unpeek() {}, typeIcon: type => type } });
rowsBeside.querySelector('[data-focus="entry:o1"]').listeners.pointerenter({ currentTarget: null });
assert.deepEqual(peeked, ['p1'], 'a row of the list tells as its pin does');
console.log('ok  pictures in the card of a pin');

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
