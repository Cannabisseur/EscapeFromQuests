// The STATS screen: the mock answers with exactly the fields the app sends, the numbers are worked out right,
// the charts draw with one, two and many imports, and the screen renders every state.
// Run: node src/TarkovApp.Ui/tools/test-stats.mjs   (after make-mock.mjs)
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { installDom } from './dom-stub.mjs';

installDom();
globalThis.window = { addEventListener() {}, removeEventListener() {} };

const { createApp } = await import('../wwwroot/js/app.js');
const { createMockTransport } = await import('../wwwroot/js/mock-transport.js');
const stats = await import('../wwwroot/js/screens/stats.js');

const load = async name => JSON.parse(await readFile(new URL(`../wwwroot/mock/${name}`, import.meta.url), 'utf8'));
const mockWith = query => createMockTransport({ load, params: new URLSearchParams(query) });

// the field names of the app's records in src/TarkovApp.App/Stats/StatsContract.cs
const SHAPES = {
  PlayerStats: 'current history raids raidsSince',
  Snapshot: 'id takenAt level experience levelProgress side prestige hoursInGame pmc scav skills achievements',
  StatsSide: 'raids survived killed transits runs missing kills deaths pmcKills longestStreak',
  StatsSkill: 'id name level',
  StatsAchievement: 'id name rarity at',
  RaidMap: 'map name pmc scav unknown minutes',
  ImportResult: 'stats added ask already',
  ImportQuestion: 'reason mode takenAt level hoursInGame raids',
  OpenedProfile: 'direct',
};
const shape = (value, name) => assert.deepEqual(Object.keys(value).sort(), SHAPES[name].split(' ').sort(), name);

const contract = await readFile(new URL('../../TarkovApp.App/Stats/StatsContract.cs', import.meta.url), 'utf8');
for (const [name, fields] of Object.entries(SHAPES)) {
  const record = new RegExp(`record ${name}\\(([^)]*)\\)`, 's').exec(contract);
  assert.ok(record, `the app has a record ${name}`);
  const theirs = record[1].split(',').map(part => part.trim().split(/\s+/).pop()).map(n => n[0].toLowerCase() + n.slice(1));
  assert.deepEqual(theirs.sort(), fields.split(' ').sort(), `${name} as the app sends it`);
}

const snapshotShape = snapshot => {
  shape(snapshot, 'Snapshot');
  shape(snapshot.pmc, 'StatsSide');
  shape(snapshot.scav, 'StatsSide');
  snapshot.skills.forEach(skill => shape(skill, 'StatsSkill'));
  snapshot.achievements.forEach(item => shape(item, 'StatsAchievement'));
};

const mock = mockWith('');
const first = await mock.request('stats.get');
shape(first, 'PlayerStats');
assert.ok(first.history.length > 5);
first.history.forEach(snapshotShape);
first.raids.forEach(row => shape(row, 'RaidMap'));
assert.deepEqual(first.current, first.history.at(-1));

const read = await mock.request('stats.import', { path: null });
shape(read, 'ImportResult');
shape(read.ask, 'ImportQuestion');
assert.equal(read.added, false);
const added = await mock.request('stats.confirm', { mode: 'pve', newCharacter: false });
assert.equal(added.added, true);
assert.equal(added.stats.history.length, first.history.length + 1);
const left = await mock.request('stats.forget', { id: added.stats.current.id });
assert.equal(left.history.length, first.history.length);
shape(await mock.request('stats.openProfile'), 'OpenedProfile');
await assert.rejects(mock.request('stats.confirm', { mode: 'pve' }));

// ---- the numbers ----
const side = (raids, survived, transits, kills, deaths) =>
  ({ raids, survived, killed: deaths, transits, runs: 0, missing: 0, kills, deaths, pmcKills: 0, longestStreak: 0 });
assert.equal(stats.percent(stats.survival(side(20, 9, 3, 0, 0))), '45.0%');
assert.equal(stats.percent(stats.survivalWithTransits(side(20, 9, 3, 0, 0))), '60.0%');
assert.equal(stats.percent(stats.survival(side(0, 0, 0, 0, 0))), '–');
assert.equal(stats.kdText(side(10, 5, 0, 21, 6)), '3.50');
assert.equal(stats.kdText(side(3, 3, 0, 4, 0)), 'no deaths');
assert.equal(stats.kdText(side(1, 1, 0, 0, 0)), 'no deaths');
assert.equal(stats.kdText(side(0, 0, 0, 0, 0)), '–');
assert.equal(stats.duration(0), '–');
assert.equal(stats.duration(45), '45 min');
assert.equal(stats.duration(120), '2 h');
assert.equal(stats.duration(185), '3 h 5 min');

const now = Date.parse('2026-06-10T12:00:00Z');
assert.equal(stats.age('2026-06-10T11:30:00Z', now), 'less than an hour ago');
assert.equal(stats.age('2026-06-10T07:00:00Z', now), '5 h ago');
assert.equal(stats.age('2026-06-09T11:00:00Z', now), '1 day ago');
assert.equal(stats.age('2026-06-01T12:00:00Z', now), '9 days ago');
assert.equal(stats.isStale('2026-06-04T12:00:00Z', now), false);
assert.equal(stats.isStale('2026-06-02T12:00:00Z', now), true);

const [older, newer] = first.history.slice(-2);
const labels = stats.changes(older, newer).map(([label]) => label);
assert.ok(labels.includes('Experience') && labels.includes('PMC raids'));
assert.deepEqual(stats.changes(newer, newer), []);
assert.equal(stats.wasReset(older, newer), false);
assert.equal(stats.wasReset(newer, older), true);
assert.equal(stats.wasReset(newer, { ...older, prestige: newer.prestige + 1 }), true);

for (const values of [[5], [5, 5], [0.41, 0.43], [78_400, 702_100], [0, 0, 0]]) {
  const scale = stats.niceScale(values, { lowest: 0 });
  assert.ok(scale.to > scale.from, `scale of ${values}`);
  assert.ok(scale.ticks.length >= 2 && scale.ticks.length <= 8, `ticks of ${values}: ${scale.ticks}`);
  assert.ok(scale.from <= Math.min(...values) && scale.to >= Math.max(...values), `${values} inside`);
}

// ---- charts with one, two and many imports, one without deaths, and a reset in the middle ----
const noDeaths = { ...newer, pmc: { ...newer.pmc, deaths: 0 } };
const wiped = { ...newer, experience: 10, takenAt: new Date(Date.parse(newer.takenAt) + 86_400_000).toISOString() };
for (const history of [[newer], [older, newer], first.history, [noDeaths], [older, noDeaths, newer], [...first.history, wiped]]) {
  const charts = stats.historyCharts(history);
  assert.equal(charts.length, 3);
  for (const { figure } of charts) {
    for (const node of figure.all()) {
      for (const [name, value] of Object.entries(node.attributes)) {
        assert.ok(!/NaN|undefined|Infinity/.test(value), `${node.tag} ${name}="${value}" with ${history.length} imports`);
      }
    }
  }
  assert.equal(charts[2].plot === undefined, history.every(entry => !entry.pmc.deaths), 'no kills per death line without deaths');
}
const broken = stats.historyCharts([...first.history, wiped])[0].figure.all().filter(n => n.tag === 'polyline');
assert.equal(broken.length, 1, 'the line stops at the reset');
assert.equal(broken[0].attributes.points.split(' ').length, first.history.length);

// ---- the screen ----
const settle = () => new Promise(resolve => setTimeout(resolve, 20));
async function shown(query) {
  const transport = mockWith(query);
  const app = createApp(transport);
  app.state.appState = await transport.request('app.state');
  const screen = stats.createStatsScreen(app);
  screen.show();
  await settle();
  return { app, screen, text: () => screen.el.textContent, all: () => screen.el.all() };
}

const full = await shown('');
for (const part of ['Numbers as of', '2 days ago', 'PMC and Scav', 'transits not counted as survived',
  'transits counted as survived', 'History', 'Since the import of', 'Raids per map', 'do not say who survived', 'Skills', 'Achievements']) {
  assert.ok(full.text().includes(part), `the screen says "${part}"`);
}
assert.ok(!full.text().includes('more than a week old'));
assert.ok((await shown('stats=old')).text().includes('more than a week old'));
assert.ok((await shown('stats=one')).text().includes('the only import so far'));

const empty = await shown('state=empty');
for (const part of ['No profile imported for PvE yet', 'Save your profile', 'Import the file', 'tarkov.dev does not allow that']) {
  assert.ok(empty.text().includes(part), `the empty screen says "${part}"`);
}

// importing asks for the mode, and the answer adds the numbers
const press = async (screen, label) => {
  const button = screen.all().find(n => n.tag === 'button' && n.textContent.trim() === label);
  assert.ok(button, `there is a button "${label}"`);
  button.listeners.click();
  await settle();
};
const importing = await shown('state=empty');
await press(importing, 'Import file');
assert.ok(importing.text().includes('Which mode is this profile from?'));
await press(importing, 'PvE');
assert.ok(!importing.text().includes('Which mode'), 'answered');
assert.ok(importing.text().includes('Numbers as of'));

// removing takes two presses, and leaving the button in between takes the question back
const two = await shown('stats=two');
const removers = () => two.all().filter(n => n.tag === 'button' && String(n.className).includes('stats-remove'));
const [remover] = removers();
assert.equal(removers().length, 2);
remover.listeners.click();
assert.equal(remover.textContent, 'Really?');
remover.listeners.blur();
assert.equal(remover.textContent, 'Remove');
remover.listeners.click();
remover.listeners.click();
await settle();
assert.equal(removers().length, 1);

// the logs moving on does not draw the same numbers again
const drawn = () => two.all().find(n => n.tag === 'table' && n.className.includes('stats-sides'));
const table = drawn();
two.app.setAppState({ ...two.app.state.appState, logsReadUntil: '2027-01-01T00:00:00Z' });
await settle();
assert.equal(drawn(), table);

const hostile = await shown('hostile=1');
assert.ok(hostile.text().includes('<img src=x'), 'data shows as text');
assert.ok(!hostile.all().some(n => n.tag === 'img'), 'and never becomes an element');
const source = await readFile(new URL('../wwwroot/js/screens/stats.js', import.meta.url), 'utf8');
assert.ok(!/innerHTML|outerHTML|insertAdjacentHTML/.test(source));

console.log('Stats: the mock has the app\'s fields, the numbers, the charts and every screen state are right.');
