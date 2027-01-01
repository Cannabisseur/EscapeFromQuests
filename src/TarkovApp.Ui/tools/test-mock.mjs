// Runs every contract method against the mock and checks that each answer has exactly the fields
// docs/CONTRACT.md lists, so the interface cannot lean on anything the app will not send.
// Run: node src/TarkovApp.Ui/tools/test-mock.mjs   (after make-mock.mjs)
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { typeKey } from '../wwwroot/js/format.js';
import { createMockTransport } from '../wwwroot/js/mock-transport.js';

const load = async name => JSON.parse(await readFile(new URL(`../wwwroot/mock/${name}`, import.meta.url), 'utf8'));
const mock = createMockTransport({ load });

const SHAPES = {
  About: 'name description disclaimer version',
  AppState: 'mode readLogs readScreenshots readTaskScreens autoUpdate blockWikiAds gameFolder screenshotFolder dataUpdated logsReadUntil raid warnings',
  UpdateState: 'version state newVersion notes progress checkedAt message',
  QuestRow: 'id name known group trader type loyaltyLevel minLevel maps status source since objectivesDone objectivesTotal pinCount removed gameProgress fromGuides likelyNames',
  QuestDetail: 'id name known group trader type loyaltyLevel minLevel maps status source since objectivesDone objectivesTotal pinCount removed gameProgress fromGuides likelyNames description imageUrl wikiUrl objectives requirements requiredKeys startItems rewards unlocks fails closes restartable otherMode',
  QuestRef: 'id name',
  NotSeenQuests: 'quests replaced',
  Replaced: 'id questId',
  WikiState: 'url title loading canGoBack canGoForward error questIds',
  Objective: 'id type text optional done doneSource count target foundInRaid maps items anyItem pinIds conditions build',
  Condition: 'kind text items',
  Build: 'weapon needs needsAnyOf specs',
  BuildSpec: 'name compare value',
  GameProgress: 'percent seenAt',
  Item: 'id name shortName iconUrl count foundInRaid',
  Requirement: 'kind text met questId counted',
  CountedQuest: 'id name done',
  Reward: 'kind text item',
  Suggestion: 'id name reason',
  MapRow: 'map name drawable activeObjectives pinCount',
  MapDetail: 'map name projection floors labels pins unplaced',
  Label: 'text x z rotation size top bottom',
  Projection: 'kind url rotation transform bounds svgBounds tileSize minZoom maxZoom author licence',
  Floor: 'id name svgLayer tileUrl extents',
  Pin: 'id kind x y z top bottom outline title subtitle questId objectiveId objectiveType faction mine',
  Unplaced: 'questId questName objectiveId text type hint anyMap',
  TaskScreenRead: 'id takenAt state rows skipped',
  TaskScreenRow: 'questId name percent objectives nameFor',
  TaskScreenObjective: 'objectiveId text done',
  TaskScreenSkipped: 'text reason',
  NameChoice: 'id trader since',
  TaskScreenOffer: 'count days',
  NeededItems: 'items choices intoRaid keys currency faction',
  NeededItem: 'item need needFir have haveFir sources',
  Source: 'kind id name count foundInRaid notNeededIf',
  Choice: 'list text count foundInRaid items source',
  QuestRef: 'id name',
  HideoutRow: 'id name imageUrl level minLevel maxLevel',
  Chapter: 'id name status automatic howToStart startConfirmed requires keys starts steps wikiUrl',
  ChapterNeed: 'id name met',
  ChapterStart: 'id map mapName x y z title text approximate radius area confirmed',
  ChapterStep: 'id text map done confirmed',
  Operational: 'resetAt total traders recent',
  OperationalTrader: 'trader total lastWeek lastAt',
  OperationalCompletion: 'trader at',
  Trader: 'id name imageUrl',
};
const shape = (value, name, where) => assert.deepEqual(
  Object.keys(value).sort(), SHAPES[name].split(' ').sort(), `${name} at ${where}`);

shape(await mock.request('app.about'), 'About', 'app.about');
shape(await mock.request('update.state'), 'UpdateState', 'update.state');
const state = await mock.request('app.state');
shape(state, 'AppState', 'app.state');
assert.equal(state.blockWikiAds, true, 'ads are hidden on wiki pages at first');
assert.equal((await mock.request('settings.set', { key: 'blockWikiAds', value: false })).blockWikiAds, false);
assert.equal((await mock.request('app.state')).blockWikiAds, false);
assert.equal(typeof await mock.request('settings.pickFolder', { key: 'gameFolder' }), 'string');

const rows = await mock.request('quests.list');
assert.ok(rows.length > 400);
for (const type of new Set(rows.map(r => r.type))) {
  assert.ok(!type || type === 'other' || typeKey(type) !== 'other', `quest type ${type} has no icon of its own`);
}
rows.forEach(r => shape(r, 'QuestRow', `quests.list ${r.id}`));
const seen = rows.filter(r => r.gameProgress);
assert.ok(seen.length >= 4, 'some quests have progress read from a screenshot');
seen.forEach(r => shape(r.gameProgress, 'GameProgress', r.id));
assert.ok(rows.some(r => r.status === 'active' && !r.gameProgress), 'and some do not');

for (const row of rows) {
  const detail = await mock.request('quests.get', { id: row.id });
  shape(detail, 'QuestDetail', row.id);
  detail.objectives.forEach(o => {
    shape(o, 'Objective', row.id);
    o.items.forEach(i => shape(i, 'Item', row.id));
    o.conditions.forEach(c => { shape(c, 'Condition', row.id); c.items.forEach(i => shape(i, 'Item', row.id)); });
    if (o.build) {
      shape(o.build, 'Build', row.id);
      [o.build.weapon, ...o.build.needs].forEach(i => shape(i, 'Item', row.id));
      o.build.specs.forEach(s => shape(s, 'BuildSpec', row.id));
    }
  });
  detail.requirements.forEach(r => { shape(r, 'Requirement', row.id); r.counted.forEach(q => shape(q, 'CountedQuest', row.id)); });
  detail.rewards.forEach(r => { shape(r, 'Reward', row.id); if (r.item) shape(r.item, 'Item', row.id); });
  [...detail.requiredKeys, ...detail.startItems].forEach(i => shape(i, 'Item', row.id));
  detail.unlocks.forEach(q => shape(q, 'QuestRef', row.id));
}

// The quests player guides name that are not in the logs: in the wiki and nowhere else, with nothing to keep.
const guides = await mock.request('quests.notSeen');
shape(guides, 'NotSeenQuests', 'quests.notSeen');
guides.quests.forEach(q => shape(q, 'QuestRow', `quests.notSeen ${q.id}`));
guides.replaced.forEach(r => shape(r, 'Replaced', r.id));
assert.ok(guides.quests.length > 20);
assert.ok(guides.quests.every(q => q.status === 'notSeen' && q.id.startsWith('guide:') && q.fromGuides && !q.known));
assert.ok(rows.every(r => r.status !== 'notSeen' && !r.id.startsWith('guide:')), 'and not in the quest list');
for (const name of ['Blind Ones', 'Strategic Reserve', 'Trails']) {
  assert.ok(guides.quests.some(q => q.name.includes(name)), `${name} is found`);
}
for (const { id, questId } of guides.replaced) {
  assert.ok(rows.some(r => r.id === questId), id);
  assert.equal((await mock.request('quests.get', { id })).id, questId, 'an old link leads to the quest');
}
for (const { id, name } of guides.quests) {
  const detail = await mock.request('quests.get', { id });
  shape(detail, 'QuestDetail', id);
  assert.equal(detail.id, id);
  assert.equal(decodeURIComponent(new URL(detail.wikiUrl).pathname), `/wiki/${name.replaceAll(' ', '_')}`);
  detail.requirements.forEach(r => shape(r, 'Requirement', id));
  detail.rewards.forEach(r => shape(r, 'Reward', id));
  detail.unlocks.forEach(q => shape(q, 'QuestRef', id));
  for (const other of [...detail.requirements.map(r => r.questId), ...detail.unlocks.map(q => q.id)]) {
    assert.ok(rows.some(r => r.id === other) || guides.quests.some(q => q.id === other), `${id} links to ${other}`);
  }
}
const unseen = 'guide:blind-ones';
const [firstStep] = (await mock.request('guide.get', { id: unseen })).steps;
const refused = [
  ['objectives.set', { questId: unseen, objectiveId: firstStep.objectiveId, done: true, count: null }],
  ['quests.override', { id: unseen, status: 'active' }],
  ['quests.name', { id: unseen, name: 'Mine' }],
  ['guide.setNote', { questId: unseen, objectiveId: null, text: 'a note' }],
  ['guide.setNote', { questId: unseen, objectiveId: firstStep.objectiveId, text: 'a note' }],
  ['guide.addPicture', { questId: unseen, objectiveId: null, screenshot: null }],
  ['spot.save', { questId: unseen, objectiveId: firstStep.objectiveId, screenshot: 'any' }],
];
for (const [method, params] of refused) await assert.rejects(mock.request(method, params), `${method} is refused`);
const none = createMockTransport({ load, params: new URLSearchParams('state=empty') });
assert.deepEqual(await none.request('quests.notSeen'), { quests: [], replaced: [] });

// The wiki screen: only wiki pages, only back, forward and reload, and no address in a refusal.
const told = [];
mock.on('wiki.changed', state => told.push(state));
const settle = () => new Promise(resolve => setTimeout(resolve, 400));
const pages = [];
for (const row of rows.filter(r => r.known)) {
  const { wikiUrl, unlocks } = await mock.request('quests.get', { id: row.id });
  if (wikiUrl && unlocks.length) pages.push({ id: row.id, url: wikiUrl, unlocks });
  if (pages.length === 2) break;
}
const place = { x: 0, y: 0, width: 800, height: 600, viewport: 1280 };
await mock.request('wiki.show', { url: pages[0].url, ...place });
await settle();
shape(told.at(-1), 'WikiState', 'wiki.changed');
assert.equal(told.at(-1).url, pages[0].url);
assert.deepEqual(told.at(-1).questIds, []);
await mock.request('wiki.show', { url: pages[1].url, ...place });
await settle();
await mock.request('wiki.go', { action: 'back' });
await settle();
assert.equal(told.at(-1).url, pages[0].url);
assert.ok(told.at(-1).questIds.includes(pages[0].id), 'going back names the quest');
assert.equal(told.at(-1).canGoForward, true);
await mock.request('wiki.move', place);
await mock.request('wiki.hide');
await assert.rejects(mock.request('wiki.go', { action: 'browser' }));
await assert.rejects(mock.request('wiki.show', { url: 'https://example.test/', ...place }));
await assert.rejects(mock.request('wiki.move', { x: 1 }));

const suggestions = await mock.request('quests.suggestions');
assert.ok(suggestions.length > 0);
suggestions.forEach(s => shape(s, 'Suggestion', 'suggestions'));
const left = await mock.request('quests.dismissSuggestion', { id: suggestions[0].id });
assert.deepEqual(left.map(s => s.id), suggestions.slice(1).map(s => s.id), 'set aside for good');

const list = await mock.request('maps.list');
list.forEach(m => shape(m, 'MapRow', 'maps.list'));
for (const { map } of list) {
  const detail = await mock.request('maps.get', { map });
  shape(detail, 'MapDetail', map);
  shape(detail.projection, 'Projection', map);
  detail.floors.forEach(f => shape(f, 'Floor', map));
  detail.labels.forEach(l => shape(l, 'Label', map));
  detail.pins.forEach(p => shape(p, 'Pin', map));
  detail.unplaced.forEach(u => shape(u, 'Unplaced', map));
}

// Changing things round-trips and counts stay consistent.
const active = rows.find(r => r.status === 'active' && r.pinCount > 0);
const before = await mock.request('quests.get', { id: active.id });
const pinned = before.objectives.find(o => o.pinIds.length > 0);
const after = await mock.request('objectives.set', { questId: active.id, objectiveId: pinned.id, done: true, count: null });
assert.equal(after.objectives.find(o => o.id === pinned.id).done, true);
assert.equal(after.objectives.find(o => o.id === pinned.id).pinIds.length, 0, 'a ticked objective loses its pins');
assert.equal(after.pinCount, active.pinCount - pinned.pinIds.length);

const sources = new Set();
for (const row of seen) {
  for (const o of (await mock.request('quests.get', { id: row.id })).objectives) sources.add(o.doneSource);
}
assert.ok(sources.has('screenshot'), 'some ticks came from screenshots');
assert.equal(after.objectives.find(o => o.id === pinned.id).doneSource, 'manual');

const changed = await mock.request('quests.override', { id: active.id, status: 'complete' });
assert.equal(changed.status, 'complete');
assert.equal(changed.source, 'manual');
const restored = await mock.request('quests.override', { id: active.id, status: null });
assert.equal(restored.status, 'active');
assert.equal(restored.source, active.source);

const reading = createMockTransport({ load, params: new URLSearchParams('tasks=pending') });
const [waiting] = await reading.request('taskscreen.pending');
shape(waiting, 'TaskScreenRead', 'taskscreen.pending');
waiting.rows.forEach(r => {
  shape(r, 'TaskScreenRow', 'taskscreen.pending');
  r.objectives.forEach(o => shape(o, 'TaskScreenObjective', 'taskscreen.pending'));
  r.nameFor.forEach(c => shape(c, 'NameChoice', 'taskscreen.pending'));
});
waiting.skipped.forEach(s => shape(s, 'TaskScreenSkipped', 'taskscreen.pending'));
assert.equal((await reading.request('taskscreen.apply', { id: waiting.id })).state, 'applied');
assert.equal((await reading.request('taskscreen.recent')).length, 1);
assert.equal(await reading.request('taskscreen.discard', { id: waiting.id }), null);
assert.deepEqual(await reading.request('taskscreen.recent'), []);
const offering = createMockTransport({ load, params: new URLSearchParams('tasks=offer') });
shape(await offering.request('taskscreen.existing'), 'TaskScreenOffer', 'taskscreen.existing');
await offering.request('taskscreen.readExisting', { read: false });
assert.equal(await offering.request('taskscreen.existing'), null);

const unknown = rows.find(r => !r.known);
const named = await mock.request('quests.name', { id: unknown.id, name: '  My quest ' });
assert.equal(named.name, 'My quest');

// Needed items and the hideout.
const shapeSource = (source, where) => {
  shape(source, 'Source', where);
  assert.ok(['quest', 'hideout'].includes(source.kind));
  source.notNeededIf.forEach(q => shape(q, 'QuestRef', where));
};
const shapeNeeded = (needed, where) => {
  shape(needed, 'NeededItems', where);
  for (const list of ['items', 'intoRaid', 'keys', 'currency']) {
    for (const row of needed[list]) {
      shape(row, 'NeededItem', where);
      shape(row.item, 'Item', where);
      row.sources.forEach(s => shapeSource(s, where));
      assert.ok(row.need > 0 && row.needFir <= row.need, `${row.item.name} in ${list}: ${row.need} / ${row.needFir}`);
    }
  }
  for (const choice of needed.choices) {
    shape(choice, 'Choice', where);
    assert.ok(['items', 'intoRaid', 'keys'].includes(choice.list));
    choice.items.forEach(i => shape(i, 'Item', where));
    shapeSource(choice.source, where);
  }
};
const open = await mock.request('items.needed', { scope: 'active' });
shapeNeeded(open, 'items.needed active');
const all = await mock.request('items.needed', { scope: 'all' });
shapeNeeded(all, 'items.needed all');
for (const name of ['items', 'intoRaid', 'keys', 'currency', 'choices']) assert.ok(all[name].length > 0, `${name} has rows`);
assert.ok(all.items.length > open.items.length);
const wanted = open.items[0];
const had = await mock.request('items.setHave', { id: wanted.item.id, have: 3, haveFir: 2 });
shape(had, 'NeededItem', 'items.setHave');
assert.deepEqual([had.have, had.haveFir], [3, 2]);
const stations = await mock.request('hideout.list');
stations.forEach(s => shape(s, 'HideoutRow', 'hideout.list'));
const station = stations.find(s => s.level < s.maxLevel);
const raised = await mock.request('hideout.set', { id: station.id, level: station.maxLevel });
raised.forEach(s => shape(s, 'HideoutRow', 'hideout.set'));
assert.equal(raised.find(s => s.id === station.id).level, station.maxLevel);
const everything = await mock.request('items.needed', { scope: 'all' });
assert.ok(!everything.items.some(row => row.sources.some(s => s.kind === 'hideout' && s.id === station.id)), 'built levels are left out');

// The main story: ten chapters, and start pins only while a chapter is not begun.
const chapters = await mock.request('story.list');
assert.equal(chapters.length, 10);
const shapeStory = (list, where) => list.forEach(chapter => {
  shape(chapter, 'Chapter', where);
  chapter.requires.forEach(need => shape(need, 'ChapterNeed', where));
  chapter.keys.forEach(key => shape(key, 'Item', where));
  chapter.starts.forEach(start => shape(start, 'ChapterStart', where));
  chapter.steps.forEach(step => shape(step, 'ChapterStep', where));
});
shapeStory(chapters, 'story.list');
assert.equal(chapters[0].status, 'active', 'the Tour starts by itself');
const startPins = async map => (await mock.request('maps.get', { map })).pins.filter(p => p.kind === 'story').map(p => p.id);
const batya = chapters.find(c => c.id === 'batya');
assert.ok((await startPins('customs')).includes(batya.starts[0].id));
shapeStory(await mock.request('story.set', { id: 'batya', status: 'active' }), 'story.set');
assert.ok(!(await startPins('customs')).includes(batya.starts[0].id), 'a begun chapter has no start pin');
const fire = chapters.find(c => c.id === 'blue-fire');
const stepped = await mock.request('story.setStep', { id: fire.id, stepId: fire.steps[0].id, done: true });
shapeStory(stepped, 'story.setStep');
assert.equal(stepped.find(c => c.id === fire.id).status, 'active', 'a ticked step begins the chapter');
await assert.rejects(mock.request('story.set', { id: fire.id, status: 'lost' }));

// Daily and weekly tasks: only completions, newest first.
const tasks = await mock.request('operational.get');
shape(tasks, 'Operational', 'operational.get');
assert.ok(tasks.total > 0 && tasks.traders.length > 1);
tasks.traders.forEach(t => { shape(t, 'OperationalTrader', 'traders'); shape(t.trader, 'Trader', 'traders'); });
tasks.recent.forEach(c => { shape(c, 'OperationalCompletion', 'recent'); shape(c.trader, 'Trader', 'recent'); });
assert.equal(tasks.traders.reduce((sum, t) => sum + t.total, 0), tasks.total);
assert.deepEqual(tasks.recent.map(c => c.at), tasks.recent.map(c => c.at).sort().reverse());

console.log(`ok  ${rows.length} quests, ${list.length} maps and ${all.items.length} items match the contract's shapes`);
process.exit(0);
