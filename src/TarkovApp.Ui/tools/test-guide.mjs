// The guide.* answers of the mock have the fields of docs/CONTRACT.md ("Own guides") and the few the
// app adds to them, so the interface cannot lean on anything else.
// Run: node src/TarkovApp.Ui/tools/test-guide.mjs   (after make-mock.mjs)
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createMockTransport } from '../wwwroot/js/mock-transport.js';
import { spotPins, wantedSpot } from '../wwwroot/js/guide/map-spot.js';

const load = async name => JSON.parse(await readFile(new URL(`../wwwroot/mock/${name}`, import.meta.url), 'utf8'));
const mock = createMockTransport({ load });

// [fields of the contract, fields added to it]
const SHAPES = {
  Guide: ['questId steps bring keys handIn note pictures missing fails unlock restartable otherMode removed', 'given choices tips closes'],
  GuideStep: ['objectiveId type text optional done count target foundInRaid maps spots bring keys tips note pictures conditions build', 'items anyItem keyGroups source confirmed'],
  Condition: ['kind text items', ''],
  Build: ['weapon needs needsAnyOf specs', ''],
  BuildSpec: ['name compare value', ''],
  GuideSpot: ['id map x y z floor mine', ''],
  Picture: ['id url takenAt', ''],
  Tip: ['text checked', ''],
  Choice: ['', 'list items'],
  MapRef: ['map name', ''],
  RecentScreenshot: ['', 'id takenAt map x y z floor url'],
  SpotStep: ['questId questName objectiveId text hasSpot', ''],
  Item: ['id name shortName iconUrl count foundInRaid', ''],
};
const shape = (value, name, where) => assert.deepEqual(
  Object.keys(value).sort(), SHAPES[name].join(' ').split(' ').filter(Boolean).sort(), `${name} at ${where}`);

const items = (list, where) => list.forEach(item => shape(item, 'Item', where));

export function checkGuide(guide, where) {
  shape(guide, 'Guide', where);
  [guide.bring, guide.keys, guide.handIn, guide.given].forEach(list => items(list, where));
  guide.choices.forEach(choice => {
    shape(choice, 'Choice', where);
    assert.ok(['bring', 'handIn'].includes(choice.list), where);
    items(choice.items, where);
  });
  guide.tips.forEach(tip => shape(tip, 'Tip', where));
  guide.pictures.forEach(picture => shape(picture, 'Picture', where));
  assert.equal(typeof guide.restartable, 'boolean', where);
  assert.ok([null, 'pvp-season', 'regular', 'pve'].includes(guide.otherMode), where);
  [...guide.fails, ...guide.closes, ...guide.unlock].forEach(text => assert.ok(!/[0-9a-f]{24}|_/.test(text), `${where}: ${text}`));
  for (const step of guide.steps) {
    shape(step, 'GuideStep', where);
    assert.ok(['data', 'screenshot', 'guides'].includes(step.source), where);
    assert.equal(step.confirmed !== null, step.source === 'guides', where);
    step.maps.forEach(map => shape(map, 'MapRef', where));
    step.spots.forEach(spot => {
      shape(spot, 'GuideSpot', where);
      assert.equal(spot.mine, spot.id !== null, `${where}: only a saved spot has an id`);
    });
    [step.bring, step.items, step.keys, ...step.keyGroups].forEach(list => items(list, where));
    step.conditions.forEach(condition => {
      shape(condition, 'Condition', where);
      assert.ok(!/[0-9a-f]{24}|_/.test(condition.text), `${where}: ${condition.text}`);
      items(condition.items, where);
    });
    if (step.build) {
      shape(step.build, 'Build', where);
      items([step.build.weapon, ...step.build.needs], where);
      step.build.specs.forEach(spec => shape(spec, 'BuildSpec', where));
    }
    step.tips.forEach(tip => shape(tip, 'Tip', where));
    step.pictures.forEach(picture => shape(picture, 'Picture', where));
  }
}

// every tip belongs to a quest and a step the data has
const details = await load('quest-details.json');
for (const tip of (await load('tips.json')).tips) {
  assert.ok(details[tip.quest], `a tip on an unknown quest ${tip.quest}`);
  assert.ok(!tip.objective || details[tip.quest].objectives.some(o => o.id === tip.objective), `a tip on an unknown step ${tip.objective}`);
}

const rows = await mock.request('quests.list');
let spots = 0;
let floors = 0;
let keyed = 0;
for (const row of rows) {
  const guide = await mock.request('guide.get', { id: row.id });
  assert.equal(guide.questId, row.id);
  checkGuide(guide, row.id);
  spots += guide.steps.reduce((n, step) => n + step.spots.length, 0);
  floors += guide.steps.reduce((n, step) => n + step.spots.filter(spot => spot.floor).length, 0);
  keyed += guide.steps.filter(step => step.keys.length).length;
  if (!row.known) assert.ok(guide.steps.every(step => step.source === (row.fromGuides ? 'guides' : 'screenshot')), row.id);
}
assert.ok(spots > 500 && floors > 100, `places and floors: ${spots}, ${floors}`);
assert.ok(keyed > 10, 'some steps need keys');
// those from player guides that are not in the logs: their steps, none done, nothing kept
for (const row of (await mock.request('quests.notSeen')).quests) {
  const guide = await mock.request('guide.get', { id: row.id });
  assert.equal(guide.questId, row.id);
  checkGuide(guide, row.id);
  assert.ok(guide.steps.length && guide.steps.every(step => step.source === 'guides' && !step.done), row.id);
  assert.match(guide.missing, /From player guides.*(by itself|"Name it")/, row.id);
}
const waiting = rows.find(row => row.likelyNames.length);
assert.equal(waiting.name, '');
const named = await mock.request('quests.name', { id: waiting.id, name: waiting.likelyNames[0] });
assert.deepEqual([named.fromGuides, named.likelyNames], [true, []]);
const guided = await mock.request('guide.get', { id: waiting.id });
checkGuide(guided, waiting.id);
assert.equal(guided.steps[0].source, 'guides');
await mock.request('objectives.set', { questId: waiting.id, objectiveId: guided.steps[0].objectiveId, done: true });
assert.equal((await mock.request('guide.get', { id: waiting.id })).steps[0].done, true);
await assert.rejects(mock.request('guide.get', { id: 'nothing' }));

// keeping a spot: from a recent screenshot onto a step, onto the map, and away again
const active = rows.find(row => row.status === 'active' && row.maps?.includes('customs')) ?? rows.find(row => row.status === 'active');
const before = await mock.request('guide.get', { id: active.id });
const step = before.steps.find(s => s.maps.length && !s.done);
const shots = await mock.request('guide.screenshots', { questId: active.id, objectiveId: step.objectiveId });
assert.ok(shots.length);
shots.forEach(shot => shape(shot, 'RecentScreenshot', active.id));
const after = await mock.request('spot.save', { questId: active.id, objectiveId: step.objectiveId, screenshot: shots[0].id });
checkGuide(after, 'after saving');
const mine = after.steps.find(s => s.objectiveId === step.objectiveId).spots.filter(spot => spot.mine);
assert.equal(mine.length, 1);
const pins = (await mock.request('maps.get', { map: mine[0].map })).pins.filter(pin => pin.mine);
assert.deepEqual(pins.map(pin => pin.id), [`spot:${mine[0].id}`]);
const removed = await mock.request('spot.remove', { id: mine[0].id });
assert.ok(removed.steps.every(s => s.spots.every(spot => !spot.mine)));

// a note and a picture on a step and on the quest, and away again
let kept = await mock.request('guide.setNote', { questId: active.id, objectiveId: step.objectiveId, text: ' behind the crane ' });
assert.equal(kept.steps.find(s => s.objectiveId === step.objectiveId).note, 'behind the crane');
const [recent] = await mock.request('guide.screenshots'); // pictures may come from any of them
kept = await mock.request('guide.addPicture', { questId: active.id, objectiveId: null, screenshot: recent.id });
checkGuide(kept, 'with a picture');
assert.equal(kept.pictures.length, 1);
kept = await mock.request('guide.removePicture', { id: kept.pictures[0].id });
assert.deepEqual(kept.pictures, []);

// the address that opens the full map at a spot
assert.deepEqual(wantedSpot(new URLSearchParams('spot=1.5,-2,30')), { x: 1.5, y: -2, z: 30, mine: false });
assert.deepEqual(wantedSpot(new URLSearchParams('spot=1,2,3,mine')), { x: 1, y: 2, z: 3, mine: true });
for (const bad of ['', 'spot=1,2', 'spot=a,b,c', 'spot=1,,3']) assert.equal(wantedSpot(new URLSearchParams(bad)), null, bad);

// the spot of an extract step stands for the exit pin there, the players' own before a Scav's; any other step draws one
const exitPin = (id, kind, faction) => ({ id, kind, faction, x: 10, y: 0, z: 10 });
const asks = type => ({ call: async () => ({ name: 'Quest', objectives: [{ id: 'o', type, text: 'Text' }] }) });
const wanted = { questId: 'q', objectiveId: 'o', spot: { x: 10, y: 0, z: 10, mine: false } };
const all = [exitPin('scav', 'extract', 'scav'), exitPin('pmc', 'extract', 'pmc'), exitPin('door', 'key', null)];
assert.deepEqual((await spotPins(asks('extract'), [], wanted, all)).pins.map(pin => pin.id), ['pmc']);
assert.deepEqual((await spotPins(asks('extract'), [all[0]], wanted, all)).pins.map(pin => pin.id), ['scav']);
assert.equal((await spotPins(asks('visit'), [], wanted, all)).extra.id, 'guide:spot');

console.log(`ok  guides for ${rows.length} quests, ${spots} spots (${floors} on a named floor)`);
process.exit(0);
