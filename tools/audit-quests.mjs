// Says what the quest data holds that the app does not know or does not use, and what the guides still lack.
// Run it after a game patch, on freshly downloaded files: the app's own copies are trimmed to what it reads,
// so new fields would not show in them.
//   node tools/audit-quests.mjs [folder] [--all]
// Without a folder: TARKOV_FULL_DATA, else local/tarkov-data (tools/get-data.mjs --all-modes fills it). --all
// lists every case and not only the first few.
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
const all = args.includes('--all');
const folder = args.find(arg => !arg.startsWith('--')) ?? process.env.TARKOV_FULL_DATA ?? path.join(root, 'local', 'tarkov-data');

const load = name => {
  const file = path.join(folder, name);
  return existsSync(file) ? JSON.parse(readFileSync(file, 'utf8')).data : null;
};
const need = name => {
  const data = load(name);
  if (data) return data;
  console.error(`${name} is not in ${folder}. Download the files first: node tools/get-data.mjs --all-modes`);
  process.exit(1);
};

const tasks = Object.values(need('tasks_pve.json').tasks);
const questItems = need('tasks_pve.json').questItems ?? {};
const en = need('tasks_en_pve.json');
const maps = Object.values(need('maps.json').maps);
const mapsEn = need('maps_en.json');
const itemsEn = need('items_en.json');

// ---- what the app does with each field: true is "used", text is why it is left out ----------------

const TASK = {
  id: true, name: true, normalizedName: true, trader: true, map: true, wikiLink: true, taskImageLink: true,
  minPlayerLevel: true, factionName: true, experience: true, taskRequirements: true, traderRequirements: true,
  otherRequirements: true, objectives: true, failConditions: true, neededKeys: true, startRewards: true,
  finishRewards: true, restartable: true, availableDelaySecondsMin: true, availableDelaySecondsMax: true,
  failureOutcome: 'what failing takes away; so far always nothing',
  gameMode: 'each mode has its own list anyway',
  kappaRequired: 'the app shows no Kappa progress',
  lightkeeperRequired: 'the app shows no Lightkeeper progress',
};

const OBJECTIVE = {
  id: true, description: true, type: true, optional: true, count: true, maps: true, items: true, questItem: true,
  markerItem: true, useAny: true, item: true, containsAll: true, containsCategory: true, buildAttributes: true,
  foundInRaid: true, zones: true, possibleLocations: true, requiredKeys: true, targetNames: true, exitName: true,
  exitStatus: true, bodyParts: true, distance: true, timeFromHour: true, timeUntilHour: true, usingWeapon: true,
  usingWeaponMods: true, wearing: true, notWearing: true, shotType: true, playerHealthEffect: true,
  enemyHealthEffect: true, healthEffect: true, dogTagLevel: true, minDurability: true, maxDurability: true,
  skill: true, level: true, trader: true,
  effects: 'the same as playerHealthEffect and healthEffect (checked below)',
  status: "the step's text says what the other quest must be",
  task: "the step's text names the quest",
  traders: "the step's text names who to talk to",
  globalVariable: 'a counter inside the game',
  questPool: 'a number of finished quests out of a list',
  compareMethod: "the step's text says it",
  value: "the step's text says it",
};

const FAIL = {
  type: true, task: true, status: true, maps: true, items: true, useAny: true, exitName: true, exitStatus: true,
  targetNames: true, shotType: true, value: true, trader: true,
  id: 'not shown', description: 'the app words it from the other fields', optional: 'no way to fail is optional',
  compareMethod: 'read as "or lower" for standing (checked below) and as any use for items',
  count: 'one is enough to fail',
  zones: 'the words of the step that warns of it are shown',
  bodyParts: 'never set so far', distance: 'never set so far', dogTagLevel: 'never set so far',
  enemyHealthEffect: 'never set so far', playerHealthEffect: 'never set so far', foundInRaid: 'never set so far',
  minDurability: 'never set so far', maxDurability: 'never set so far', notWearing: 'never set so far',
  wearing: 'never set so far', timeFromHour: 'never set so far', timeUntilHour: 'never set so far',
  usingWeapon: 'never set so far', usingWeaponMods: 'never set so far',
};

const REWARDS = [
  'traderStanding', 'items', 'offerUnlock', 'skillLevelReward', 'craftUnlock', 'customization', 'traderUnlock',
  'achievement', 'traderDialogueUnlock', 'locationUnlock',
];

const KNOWN = {
  'step types': ['visit', 'shoot', 'findItem', 'giveItem', 'findQuestItem', 'giveQuestItem', 'plantItem',
    'plantQuestItem', 'mark', 'extract', 'buildWeapon', 'sellItem', 'useItem', 'skill', 'traderLevel', 'taskStatus',
    'experience', 'dialogue', 'globalVariable', 'questPool', 'traderStanding'],
  'ways to fail': ['taskStatus', 'extract', 'shoot', 'traderStanding', 'useItem', 'plantItem', 'visit'],
  'quest requirement states': ['complete', 'active', 'failed'],
  'trader requirements': ['level', 'reputation'],
  'other requirements': ['globalVariable', 'questPool', 'dialogue'],
  'raid endings': ['ExpBonusSurvived', 'ExpBonusRunner', 'ExpBonusKilled', 'ExpBonusMissingInAction', 'ExpBonusLeft',
    'marathon Name'],
  'weapon build specs': ['durability', 'ergonomics', 'recoil', 'sightingRange', 'magazineCapacity', 'muzzleVelocity',
    'weight', 'width', 'height', 'accuracy', 'effectiveDistance'],
};

// ---- helpers ------------------------------------------------------------------------------------

// A value that says something: not empty, not zero and not the usual default of its field.
function isSet(value) {
  if (value === undefined || value === null || value === false || value === '' || value === 0 || value === '0') return false;
  if (Array.isArray(value)) return value.some(isSet);
  if (typeof value === 'object') return Object.entries(value).some(([key, inner]) => key !== 'compareMethod' && isSet(inner));
  return true;
}
const DEFAULTS = { count: 1, maxDurability: 100 };
const carries = (field, value) => isSet(value) && value !== DEFAULTS[field];

const text = key => (key === undefined || key === null ? null : en[key] ?? mapsEn[key] ?? null);
const questName = task => text(task.name) ?? task.normalizedName ?? task.id;
const stepText = objective => text(objective.description) ?? `(no text: ${objective.type})`;
const mapName = id => {
  const map = maps.find(m => m.id === id);
  return map ? mapsEn[map.name] ?? map.normalizedName : id;
};
const itemKnown = id => itemsEn[`${id} Name`] !== undefined || questItems[id] !== undefined;

const tipFolder = path.join(root, 'src', 'TarkovApp.App', 'Guides', 'tips');
const tips = existsSync(tipFolder)
  ? readdirSync(tipFolder).filter(name => name.endsWith('.json')).sort()
    .flatMap(name => (JSON.parse(readFileSync(path.join(tipFolder, name), 'utf8')).tips ?? []).map(tip => ({ ...tip, file: name })))
  : [];
const tipped = new Set(tips.map(tip => `${tip.quest}/${tip.objective ?? ''}`));

const out = [];
const section = title => out.push('', `== ${title} ==`);
function list(title, cases, { note } = {}) {
  if (!cases.length) return;
  const shown = all ? cases : cases.slice(0, 6);
  out.push(`${title}: ${cases.length}${note ? ` (${note})` : ''}`);
  shown.forEach(line => out.push(`  - ${line}`));
  if (cases.length > shown.length) out.push(`  ... and ${cases.length - shown.length} more (--all)`);
}

const steps = tasks.flatMap(task => task.objectives.map(objective => ({ task, objective })));
const fails = tasks.flatMap(task => (task.failConditions ?? []).map(condition => ({ task, condition })));

// ---- new in the data ----------------------------------------------------------------------------

section('New in the data: the app does not know it');
const fresh = [];
const unknownKeys = (label, table, records) => {
  const found = new Map();
  for (const record of records) {
    for (const key of Object.keys(record)) {
      if (!(key in table)) found.set(key, (found.get(key) ?? 0) + 1);
    }
  }
  for (const [key, count] of found) fresh.push(`${label} "${key}" (${count} records)`);
};
unknownKeys('quest field', TASK, tasks);
unknownKeys('step field', OBJECTIVE, steps.map(step => step.objective));
unknownKeys('fail condition field', FAIL, fails.map(fail => fail.condition));
const unknownValues = (label, values) => {
  const found = new Map();
  for (const value of values) {
    if (!KNOWN[label].includes(value)) found.set(value, (found.get(value) ?? 0) + 1);
  }
  for (const [value, count] of found) fresh.push(`${label}: "${value}" (${count})`);
};
unknownValues('step types', steps.map(step => step.objective.type));
unknownValues('ways to fail', fails.map(fail => fail.condition.type));
unknownValues('quest requirement states', tasks.flatMap(task => (task.taskRequirements ?? []).flatMap(r => r.status ?? [])));
unknownValues('trader requirements', tasks.flatMap(task => (task.traderRequirements ?? []).map(r => r.requirementType)));
unknownValues('other requirements', tasks.flatMap(task => (task.otherRequirements ?? []).map(r => r.type)));
unknownValues('raid endings', [...steps.flatMap(s => s.objective.exitStatus ?? []), ...fails.flatMap(f => f.condition.exitStatus ?? [])]);
unknownValues('weapon build specs', steps.flatMap(s => Object.keys(s.objective.buildAttributes ?? {})));
const rewardKinds = new Set(tasks.flatMap(task => [task.startRewards, task.finishRewards].flatMap(r => Object.keys(r ?? {}))));
for (const kind of rewardKinds) {
  if (!REWARDS.includes(kind)) fresh.push(`reward kind "${kind}"`);
}
out.push(...(fresh.length ? fresh.map(line => `  - ${line}`) : ['  nothing']));

// ---- in the data, not used ----------------------------------------------------------------------

section('Set in the data and not used by the app');
const unused = (label, table, records) => {
  for (const [key, why] of Object.entries(table)) {
    if (why === true) continue;
    const count = records.filter(record => carries(key, record[key])).length;
    if (!count) continue;
    const news = why === 'never set so far' ? 'NOW SET: the app does not read it' : why;
    out.push(`  - ${label} "${key}": ${count} (${news})`);
  }
};
unused('quest', TASK, tasks);
unused('step', OBJECTIVE, steps.map(step => step.objective));
unused('fail condition', FAIL, fails.map(fail => fail.condition));

// the reasons above that the data could stop bearing out
const sameSet = (a, b) => a.length === b.length && a.every(x => b.includes(x));
list('"effects" that playerHealthEffect and healthEffect do not carry', steps
  .filter(({ objective: o }) => isSet(o.effects)
    && !sameSet(o.effects, [...(o.playerHealthEffect?.effects ?? []), ...(o.healthEffect?.effects ?? [])]))
  .map(({ task, objective }) => `${questName(task)}: ${stepText(objective)}`));
list('Standing fail conditions that are not "or lower"', fails
  .filter(({ condition: c }) => c.type === 'traderStanding' && c.compareMethod !== '<=')
  .map(({ task, condition }) => `${questName(task)}: ${condition.compareMethod} ${condition.value}`));

// ---- missing ------------------------------------------------------------------------------------

section('Missing from the guides');

const PLACED = ['visit', 'plantItem', 'plantQuestItem', 'mark', 'findQuestItem', 'useItem'];
const unmarked = steps.filter(({ objective: o }) => PLACED.includes(o.type) && !o.zones?.length && !o.possibleLocations?.length);
const bare = unmarked.filter(({ task, objective }) => !tipped.has(`${task.id}/${objective.id}`));
out.push(`Steps at one place that the data does not mark: ${unmarked.length}, of them with a tip: ${unmarked.length - bare.length}`);
list('  without any tip', bare.map(({ task, objective }) => `${questName(task)}: ${stepText(objective)}`));

// the extracts and transits that the map data marks, by the key a quest names them with
const exitsOf = map => [
  ...(map.extracts ?? []).map(e => (e.name ?? '').trim()),
  ...(map.transits ?? []).map(t => (t.description ?? '').trim().replace(/_DESC$/, '')),
];
const named = steps.filter(({ objective }) => objective.exitName?.trim());
const noPin = [];
const noName = [];
for (const { task, objective } of named) {
  const key = objective.exitName.trim();
  const holders = maps.filter(map => exitsOf(map).includes(key));
  const listed = objective.maps ?? [];
  // a map variant shares its base map's exits: it is enough that a map of the same name has it
  const names = new Set(listed.map(mapName));
  if (!holders.some(map => listed.includes(map.id) || names.has(mapName(map.id)))) {
    noPin.push(`${questName(task)}: ${stepText(objective)} [${key}]${holders.length ? ` (marked on ${holders.map(m => mapName(m.id)).join(', ')} only)` : ''}`);
  }
  if (![key, `${key}_DESC`, objective.exitName].some(k => mapsEn[k] ?? en[k])) noName.push(`${key} (${questName(task)})`);
}
out.push(`Extract steps that name an exit: ${named.length}`);
list('  with no pin on the map', noPin);
list('  with no English name', noName);

const untranslated = [
  ...tasks.filter(task => !text(task.name)).map(task => `quest name of ${task.normalizedName ?? task.id}`),
  ...steps.filter(({ objective }) => !text(objective.description)).map(({ task, objective }) => `${objective.type} step of ${questName(task)}`),
  ...Object.values(questItems).filter(item => !text(item.name)).map(item => `quest item ${item.id}`),
];
list('Texts with no English words', untranslated);

const itemFields = ['items', 'useAny', 'usingWeapon', 'containsAll', 'markerItem', 'item', 'usingWeaponMods', 'questItem'];
const unknownItems = new Map();
for (const { task, objective } of steps) {
  for (const field of itemFields) {
    for (const id of [objective[field] ?? []].flat(2)) {
      if (typeof id === 'string' && !itemKnown(id)) unknownItems.set(id, `${id} (${field} in ${questName(task)})`);
    }
  }
}
list('Items that the item list does not name', [...unknownItems.values()]);

// conditions the text states too, but differently
const disagreements = [];
for (const { task, objective: o } of steps) {
  const words = stepText(o);
  const distance = o.distance?.value;
  const said = [...words.matchAll(/(\d+)\s*(?:m\b|meters?\b)/gi)].map(m => Number(m[1]));
  if (distance > 0 && said.length && !said.includes(distance)) {
    disagreements.push(`${questName(task)}: the data says ${o.distance.compareMethod} ${distance} m, the text "${words}"`);
  }
  const hours = [o.timeFromHour, o.timeUntilHour].filter(h => h > 0);
  const saidHours = [...words.matchAll(/\b(\d{1,2}):00\b/g)].map(m => Number(m[1]));
  if (hours.length && saidHours.length && !hours.every(h => saidHours.includes(h))) {
    disagreements.push(`${questName(task)}: the data says ${o.timeFromHour} to ${o.timeUntilHour}, the text "${words}"`);
  }
}
list('The data and the step text disagree', disagreements);

const counted = tasks.filter(task => (task.otherRequirements ?? []).some(r => r.type === 'globalVariable'));
out.push(`Quests opened by a number of finished quests, without the quests or the loyalty level those count in: ${counted.length}`);
list('Fail conditions that the app can only word vaguely', fails
  .filter(({ task, condition }) => condition.type === 'visit'
    && !task.objectives.some(o => /^Failure Condition:/i.test(stepText(o))))
  .map(({ task }) => `${questName(task)}: a visit fails it, and no step says which`));
list('Quests without a wiki page', tasks.filter(task => !task.wikiLink).map(questName));
list('Quests without a picture', tasks.filter(task => !task.taskImageLink).map(questName));

const mine = new Set(tasks.map(task => task.id));
for (const [mode, label] of [['pvp-season', 'seasonal PvP'], ['regular', 'regular PvP']]) {
  const other = load(`tasks_${mode}.json`);
  const words = load(`tasks_en_${mode}.json`);
  if (!other || !words) {
    out.push(`Quests only in ${label}: not checked (get-data.mjs --all-modes downloads that list)`);
    continue;
  }
  list(`Quests the ${label} data has and PvE lacks`, Object.values(other.tasks)
    .filter(task => !mine.has(task.id))
    .map(task => words[task.name] ?? task.normalizedName)
    .sort(), { note: "borrowed when a player's logs show one" });
}

const known = new Map(tasks.map(task => [task.id, new Set(task.objectives.map(o => o.id))]));
list('Tips for quests or steps that the data no longer has', tips
  .filter(tip => !known.has(tip.quest) || (tip.objective && !known.get(tip.quest).has(tip.objective)))
  .map(tip => `${tip.file}: ${tip.quest}${tip.objective ? ` / ${tip.objective}` : ''}: ${tip.text.slice(0, 60)}`));

const head = [
  `Quest data in ${folder}`,
  `${tasks.length} quests, ${steps.length} steps, ${fails.length} fail conditions, ${tips.length} tips`,
];
console.log([...head, ...out].join('\n'));
