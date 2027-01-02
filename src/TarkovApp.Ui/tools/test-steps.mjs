// The list of a quest's steps, shared by the guide and the quest details: which steps make one block, what is
// said once, and that each half of a block keeps its own tick and count.
// Run: node src/TarkovApp.Ui/tools/test-steps.mjs   (after make-mock.mjs)
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createMockTransport } from '../wwwroot/js/mock-transport.js';
import { installDom } from './dom-stub.mjs';

installDom();
const { stepBlocks } = await import('../wwwroot/js/ui/pairs.js');
const { blockContent, mapWords, questMaps, stepRow } = await import('../wwwroot/js/ui/steps.js');
const { questDetail } = await import('../wwwroot/js/screens/quest-detail.js');

const knife = { id: 'knife', name: 'Bars knife', shortName: 'Bars', iconUrl: null, count: 5, foundInRaid: true };
const map = { map: 'lighthouse', name: 'Lighthouse' };
const step = (id, type, extra = {}) => ({
  id, type, text: id, items: [], bring: [], conditions: [], maps: [], optional: false, done: false,
  count: null, target: null, foundInRaid: false, source: 'data', ...extra,
});
const find = (id, extra) => step(id, 'findItem', { items: [knife], target: 5, count: 0, foundInRaid: true, ...extra });
const give = (id, extra) => step(id, 'giveItem', { items: [knife], target: 5, count: 0, foundInRaid: true, ...extra });
const keys = steps => stepBlocks(steps).map(block => block.key);

// ---- which steps make a block -------------------------------------------------------------------
assert.deepEqual(keys([step('a', 'shoot'), find('f'), give('g')]), ['a', 'f+g']);
assert.deepEqual(keys([find('f'), step('v', 'visit'), give('g')]), ['f+g', 'v'], 'a visit between does not part them');
assert.deepEqual(keys([give('g'), step('v', 'visit'), find('f')]), ['f+g', 'v'], 'the find leads the block whichever comes first');
assert.deepEqual(keys([find('f'), step('x', 'extract'), give('g')]), ['f', 'x', 'g'], 'surviving and extracting comes between');
assert.deepEqual(keys([find('f'), step('p', 'plantItem', { bring: [knife] }), give('g')]), ['f', 'p', 'g'], 'a step that uses the item');
assert.deepEqual(keys([find('f'), give('g', { target: 2 })]), ['f', 'g'], 'another number of them');
assert.deepEqual(keys([find('f'), give('g', { foundInRaid: false })]), ['f', 'g']);
assert.deepEqual(keys([find('f'), give('g', { items: [{ ...knife, id: 'axe' }] })]), ['f', 'g']);
assert.deepEqual(keys([find('f'), find('f2'), give('g')]), ['f', 'f2+g'], 'one hand over joins one find, the nearer one');
assert.deepEqual(keys([step('f', 'findItem'), step('g', 'giveItem')]), ['f', 'g'], 'no items named');
assert.deepEqual(keys([find('f'), step('g', 'giveQuestItem', { items: [knife] })]), ['f', 'g']);
assert.deepEqual(keys([step('f', 'findQuestItem', { items: [knife] }), step('g', 'giveQuestItem', { items: [knife] })]), ['f+g']);

// ---- what is said once --------------------------------------------------------------------------
const opened = new Set();
const texts = [find('f', { text: 'Find the item in raid: Bars knife' }), give('g', { text: 'Hand over the items' })];
let content = blockContent(texts, { opened });
assert.deepEqual([...content.pictures.keys()], ['f'], 'the named item is one picture, on the find');
assert.equal(content.pictures.get('f').length, 1);
assert.equal(content.lines.length, 0, 'and no line repeats it');
assert.equal(content.fir, false, 'the text already says found in raid');
content = blockContent([find('f', { text: 'Find them' }), give('g', { text: 'Hand over' })], { opened });
assert.equal(content.fir, true, 'said once where no text says it');
assert.equal(content.lines.length, 1, 'a thing no text names gets one line with its name');
assert.match(content.lines[0].textContent, /^Find.*Bars knife$/, 'its name, the number left to the counter');
assert.doesNotMatch(content.lines[0].textContent, /Found in raid|\(5\)/, 'the words are not repeated beside the name');

// ---- the map words ------------------------------------------------------------------------------
const one = questMaps([step('a', 'visit', { maps: [map] })], [map]);
assert.equal(mapWords(step('a', 'visit', { maps: [map] }), one), '', 'one map is said at the head');
assert.equal(mapWords(step('a', 'shoot'), one), 'Any map', 'a step that differs says so');
assert.equal(mapWords(step('a', 'giveItem'), one), '');
const two = questMaps([step('a', 'visit', { maps: [map] })], [{ map: 'woods', name: 'Woods' }]);
assert.equal(mapWords(step('a', 'visit', { maps: [map] }), two), 'Lighthouse');
assert.equal(questMaps([], [{ map: 'ground-zero' }, { map: 'ground-zero-tutorial' }]).size, 1);

// ---- the rows: each half of a block is ticked and counted on its own ------------------------------
const byFocus = (root, focus) => root.all().find(node => node.dataset.focus === focus);
const press = node => node.listeners.click({ target: node });

const ticked = [];
const row = (id, extra) => stepRow(step(id, 'findItem', { target: 5, count: 0, ...extra }), {
  number: 1, focus: `step:${id}`, tick: (done, count) => ticked.push([id, done, count]),
});
press(byFocus(row('f'), 'step:f'));
press(byFocus(row('g'), 'step:g'));
press(byFocus(row('g', { done: true, count: 5 }), 'step:g'));
press(byFocus(row('f', { count: 4 }), 'step:f:plus'));
press(byFocus(row('f', { count: 2 }), 'step:f:minus'));
press(byFocus(row('f'), 'step:f:minus'));
assert.deepEqual(ticked, [['f', true, 5], ['g', true, 5], ['g', false, 0], ['f', true, 5], ['f', false, 1]],
  'nothing below none, and the last one ticks the step');
assert.equal(byFocus(row('f', { target: 1 }), 'step:f:plus'), undefined, 'one thing needs no counter');
const quiet = stepRow(step('f', 'findItem', { done: true, target: 5, count: 5 }), {
  number: 1, focus: 'step:f', closed: true, tick: () => {},
});
assert.equal(byFocus(quiet, 'step:f:minus'), undefined, 'a finished line has its tick only');
assert.ok(byFocus(quiet, 'step:f'));

// the quest details tick each step by its own id too
const objective = (id, type, extra) => ({
  id, type, text: id, optional: false, done: false, doneSource: null, count: 0, target: 5, foundInRaid: true,
  maps: [], items: [knife], anyItem: false, pinIds: [], conditions: [], build: null, ...extra,
});
const detail = objectives => ({
  description: null, imageUrl: null, wikiUrl: null, objectives, requirements: [], requiredKeys: [], startItems: [], rewards: [],
});
const quest = {
  id: 'q', name: 'Quest', known: true, trader: { name: 'Prapor' }, type: 'find', maps: [map], status: 'active', source: 'log',
};
const calls = [];
const opens = new Set();
const handlers = {
  busy: new Set(), opened: opens, taskScreens: false, fold: key => { if (!opens.delete(key)) opens.add(key); },
  tick: (o, done, count) => calls.push([o.id, done, count]), mapName: id => id,
  nameDraft: { get: () => undefined, set: () => {} },
};
let panel = questDetail(quest, detail([objective('f', 'findItem'), objective('g', 'giveItem')]), handlers);
const blocks = () => panel.all().filter(node => node.className.split(' ').includes('qblock'));
assert.equal(blocks().length, 1, 'one block');
assert.ok(blocks()[0].className.includes('pair'));
press(byFocus(panel, 'obj:g'));
press(byFocus(panel, 'obj:f:plus'));
assert.deepEqual(calls, [['g', true, 5], ['f', false, 1]]);
panel = questDetail(quest, detail([objective('f', 'findItem', { done: true, count: 5 }), objective('g', 'giveItem')]), handlers);
assert.ok(!blocks()[0].className.includes('closed'), 'open while one half is to do');
panel = questDetail(quest, detail([
  objective('f', 'findItem', { done: true, count: 5 }), objective('g', 'giveItem', { done: true, count: 5 }),
]), handlers);
assert.ok(blocks()[0].className.includes('closed'), 'both done: one quiet line');
assert.ok(byFocus(panel, 'obj:f') && byFocus(panel, 'obj:g'), 'with both ticks on it');
press(byFocus(panel, 'fold:done:q:f+g'));
panel = questDetail(quest, detail([
  objective('f', 'findItem', { done: true, count: 5 }), objective('g', 'giveItem', { done: true, count: 5 }),
]), handlers);
assert.ok(!blocks()[0].className.includes('closed'), 'opened again');
press(byFocus(panel, 'obj:g'));
assert.deepEqual(calls.at(-1), ['g', false, 0], 'and untickable');

// ---- every quest of the mock data ---------------------------------------------------------------
const load = async name => JSON.parse(await readFile(new URL(`../wwwroot/mock/${name}`, import.meta.url), 'utf8'));
const mock = createMockTransport({ load });
let pairs = 0;
let quests = 0;
for (const listed of await mock.request('quests.list')) {
  if (!listed.known) continue;
  const guide = await mock.request('guide.get', { id: listed.id });
  const steps = guide.steps.map(s => ({ ...s, id: s.objectiveId }));
  const made = stepBlocks(steps);
  const ids = made.flatMap(block => block.steps.map(s => s.id));
  assert.deepEqual([...ids].sort(), steps.map(s => s.id).sort(), `every step once in ${listed.name}`);
  assert.deepEqual(made.map(block => block.steps.length > 2), made.map(() => false));
  // the quest details number the steps as the guide does
  const { objectives } = await mock.request('quests.get', { id: listed.id });
  assert.deepEqual(objectives.map(o => o.id), steps.map(s => s.id), `one order in ${listed.name}`);
  pairs += made.filter(block => block.steps.length === 2).length;
  quests += 1;
}
assert.ok(pairs > 150, `pairs: ${pairs}`);

console.log(`ok  step blocks for ${quests} quests, ${pairs} of them a find with its hand over`);
process.exit(0);
