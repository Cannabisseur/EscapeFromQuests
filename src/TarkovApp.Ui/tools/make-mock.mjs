// Builds the mock data used when the interface runs in a plain browser.
//
//   node src/TarkovApp.Ui/tools/make-mock.mjs [--data <folder with the tarkov.dev downloads>]
//
// Reads tarkov.dev PvE downloads and tarkov-dev's map config only (no logs, nothing personal) and
// writes wwwroot/mock/*.json. The quest states are invented, with a fixed seed. The files are large
// and made from game data, so they are not in git.
import { existsSync, mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
import { buildItemsMock } from './make-mock-items.mjs';
import { createMockConditions, createMockOutcomes } from './make-mock-details.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const dataArg = process.argv.indexOf('--data');
const dataDir = dataArg > 0 ? process.argv[dataArg + 1] : process.env.TARKOV_FULL_DATA ?? path.join(here, '..', '..', '..', 'local', 'tarkov-data');
const outDir = path.join(here, '..', 'wwwroot', 'mock');

const read = name => JSON.parse(readFileSync(path.join(dataDir, name), 'utf8'));
const tasksFile = read('tasks_pve.json').data;
const tasksEn = read('tasks_en_pve.json').data;
const mapsData = read('maps.json').data;
const mapsEn = read('maps_en.json').data;
const itemsEn = read('items_en.json').data;
const tradersData = read('traders.json').data;
const mapConfig = read('mapcfg.json');
// only for the names of item groups, and left out by an older copy of the data
const itemsData = existsSync(path.join(dataDir, 'items.json')) ? read('items.json').data : null;
// quests the app takes to be gone from the game
const removedIds = new Set(Object.keys(JSON.parse(readFileSync(path.join(here, '..', '..', 'TarkovApp.Data', 'removed-quests.json'), 'utf8')).quests));
// whose quests each counter of finished quests counts, and from which loyalty level
const counters = new Map(JSON.parse(readFileSync(path.join(here, '..', '..', 'TarkovApp.Data', 'quest-counters.json'), 'utf8')).counters.map(c => [c.id, c]));
// requirements added to a whole quest by hand
const addedRequirements = new Map(JSON.parse(readFileSync(path.join(here, '..', '..', 'TarkovApp.Data', 'corrections.json'), 'utf8')).corrections
  .filter(c => c.field === 'unlock').map(c => [c.quest, c.value]));

const PLAYER_LEVEL = 37;
const FACTION = 'BEAR';
const NOW = Date.parse('2026-12-31T11:30:00+01:00');

// ---- small helpers ----------------------------------------------------------------------------
let seed = 20261231;
const random = () => {
  seed = (seed * 1664525 + 1013904223) % 4294967296;
  return seed / 4294967296;
};
const pick = list => list[Math.floor(random() * list.length)];
const iso = ms => {
  const local = new Date(ms + 3600_000).toISOString().slice(0, 19);
  return `${local}+01:00`;
};
const daysAgo = (min, max) => iso(NOW - Math.round((min + random() * (max - min)) * 86400_000));
const slug = text => text.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
const tr = key => tasksEn[key] ?? key;
const mapsTr = key => mapsEn[key] ?? key;
const exactKeys = (object, keys, what) => {
  assert.deepEqual(Object.keys(object).sort(), [...keys].sort(), `${what} does not match the contract`);
  return object;
};

// ---- maps: names and variants -----------------------------------------------------------------
const rawMaps = Object.values(mapsData.maps);
const variantOf = {
  'night-factory': 'factory',
  'ground-zero-21': 'ground-zero',
  'the-lab-dark': 'the-lab',
  'ground-zero-tutorial': 'ground-zero',
};
const baseName = normalized => variantOf[normalized] ?? normalized;
const mapById = new Map(rawMaps.map(m => [m.id, m]));
const mapNameById = new Map(rawMaps.map(m => [m.id, baseName(m.normalizedName)]));
const displayName = new Map();
for (const map of rawMaps) {
  if (!variantOf[map.normalizedName]) displayName.set(map.normalizedName, mapsTr(map.name));
}
const mapOrder = ['ground-zero', 'streets-of-tarkov', 'customs', 'factory', 'woods', 'interchange',
  'shoreline', 'reserve', 'lighthouse', 'the-lab', 'the-labyrinth', 'icebreaker', 'terminal',
  'end-of-the-line'];

// ---- traders and items ------------------------------------------------------------------------
const traderNames = {
  prapor: 'Prapor', therapist: 'Therapist', fence: 'Fence', skier: 'Skier', peacekeeper: 'Peacekeeper',
  mechanic: 'Mechanic', ragman: 'Ragman', jaeger: 'Jaeger', lightkeeper: 'Lightkeeper', ref: 'Ref',
  'btr-driver': 'BTR Driver', taran: 'Taran', 'radio-station': 'Radio Station', 'mr-kerman': 'Mr. Kerman',
  voevoda: 'Voevoda', survivor: 'Survivor',
};
const trader = id => {
  const data = tradersData[id];
  const normalized = data?.normalizedName ?? 'unknown';
  return { id, name: traderNames[normalized] ?? normalized, imageUrl: data?.imageLink ?? null };
};

// the app's words for a "finish N quests" condition (QuestCounters.Text)
const questCountText = (gate, traderId) => {
  const start = `Finish ${gate.value} of ${trader(traderId).name}'s`;
  const counter = counters.get(gate.variableId);
  if (counter?.trader !== traderId || !counter.level) return `${start} quests from a certain loyalty level (tarkov.dev does not say which)`;
  return counter.confirmed ? `${start} loyalty level ${counter.level} quests` : `${start} quests, probably from loyalty level ${counter.level}`;
};

const iconUrl = id => `https://assets.tarkov.dev/${id}-icon.webp`;
const item = (id, count = 1, foundInRaid = false) => {
  const quest = tasksFile.questItems[id];
  return exactKeys({
    id,
    name: quest ? tr(quest.name) : itemsEn[`${id} Name`] ?? 'Unknown item',
    shortName: quest ? tr(quest.shortName) : itemsEn[`${id} ShortName`] ?? '?',
    iconUrl: quest ? quest.iconLink : iconUrl(id),
    count,
    foundInRaid,
  }, ['id', 'name', 'shortName', 'iconUrl', 'count', 'foundInRaid'], 'Item');
};

// ---- quests: states ---------------------------------------------------------------------------
const tasks = Object.values(tasksFile.tasks).filter(t => t.factionName === 'Any' || t.factionName === FACTION);
const taskById = new Map(tasks.map(t => [t.id, t]));
const followers = new Map();
for (const task of tasks) {
  for (const requirement of task.taskRequirements) {
    if (!followers.has(requirement.task)) followers.set(requirement.task, []);
    followers.get(requirement.task).push(task.id);
  }
}

const state = new Map(); // id -> {status, source, since}
const satisfies = (status, wanted) => wanted.includes(status) || (wanted.includes('active') && status === 'complete');
const visiting = new Set();
function statusOf(id) {
  if (state.has(id)) return state.get(id).status;
  const task = taskById.get(id);
  if (!task || visiting.has(id)) return 'complete';
  visiting.add(id);
  const met = task.taskRequirements.every(r => satisfies(statusOf(r.task), r.status));
  visiting.delete(id);
  let status = 'locked';
  if (met) {
    const roll = random();
    const gated = task.minPlayerLevel > PLAYER_LEVEL;
    if (!gated) status = roll < 0.69 ? 'complete' : roll < 0.925 ? 'active' : 'available';
  }
  const source = status === 'complete' || status === 'active' ? 'log' : 'none';
  const since = status === 'complete' ? daysAgo(8, 70) : status === 'active' ? daysAgo(0, 45) : null;
  state.set(id, { status, source, since });
  return status;
}
for (const task of tasks) statusOf(task.id);

// A few failed quests (the game fails them when another branch is taken).
const failable = tasks.filter(t => t.failConditions.length > 0 && state.get(t.id).status !== 'locked');
for (const task of failable.slice(0, 5)) state.set(task.id, { status: 'failed', source: 'log', since: daysAgo(8, 40) });

// Completions the logs missed: a later quest has started, but no "finished" message was seen.
const suggestions = [];
for (const task of tasks) {
  if (suggestions.length >= 3) break;
  if (removedIds.has(task.id) || state.get(task.id).status !== 'complete') continue;
  const later = (followers.get(task.id) ?? []).find(id => ['active', 'complete'].includes(state.get(id)?.status));
  if (!later || task.objectives.length === 0 || random() > 0.3) continue;
  state.set(task.id, { status: 'active', source: 'log', since: daysAgo(30, 60) });
  suggestions.push({ id: task.id, name: tr(task.name), reason: `A later quest, "${tr(taskById.get(later).name)}", has already started.` });
}

// Two states set by hand.
for (const task of tasks.filter(t => state.get(t.id).status === 'active').slice(20, 21)) {
  state.set(task.id, { status: 'complete', source: 'manual', since: daysAgo(0, 3) });
}
for (const task of tasks.filter(t => state.get(t.id).status === 'available').slice(0, 1)) {
  state.set(task.id, { status: 'active', source: 'manual', since: daysAgo(0, 3) });
}

// Those probably gone stay locked, but for one finished long ago and one still open, to show how each looks.
const SHOWN_REMOVED = { '5c0d0d5086f774363760aef2': 'complete', '5ede567cfa6dc072ce15d6e3': 'active' };
for (const id of removedIds) {
  if (!taskById.has(id)) continue;
  const status = SHOWN_REMOVED[id] ?? 'locked';
  const source = status === 'locked' ? 'none' : 'log';
  state.set(id, { status, source, since: status === 'locked' ? null : daysAgo(20, 40) });
}

// Quests the data lacks, as the app adds them (added-quests.json). Their states are set here and not drawn at
// random, so the invented ones above stay as they are; those of a past event stay closed.
const addedBook = JSON.parse(readFileSync(path.join(here, '..', '..', 'TarkovApp.Data', 'added-quests.json'), 'utf8'));
const wikiPage = name => `https://escapefromtarkov.fandom.com/wiki/${encodeURIComponent(name.replaceAll(' ', '_'))}`;
const fromGuides = new Set();
const eventOver = new Set();
const eventEndUnknown = new Set();
for (const [key, text] of Object.entries(addedBook.words)) tasksEn[key] ??= text;
for (const [id, name] of Object.entries(addedBook.questItems)) {
  tasksFile.questItems[id] ??= { id, name: `${id} Name`, shortName: `${id} ShortName`, iconLink: null };
  tasksEn[`${id} Name`] ??= name;
  tasksEn[`${id} ShortName`] ??= name;
}
for (const quest of addedBook.quests.filter(q => !tasksFile.tasks[q.id])) {
  tasksEn[`${quest.id} name`] = quest.name;
  const task = {
    ...quest,
    name: `${quest.id} name`,
    factionName: 'Any',
    map: quest.map ?? null,
    wikiLink: wikiPage(quest.name),
    minPlayerLevel: quest.minPlayerLevel ?? 0,
    taskRequirements: quest.taskRequirements ?? [],
    traderRequirements: quest.traderRequirements ?? [],
    otherRequirements: quest.otherRequirements ?? [],
    failConditions: quest.failConditions ?? [],
    startRewards: { items: [], ...quest.startRewards },
    finishRewards: { items: [], traderStanding: [], skillLevelReward: [], offerUnlock: [], ...quest.finishRewards },
    objectives: quest.objectives.map(objective => {
      tasksEn[objective.id] = objective.description;
      return { ...objective, description: objective.id };
    }),
  };
  tasks.push(task);
  taskById.set(task.id, task);
  fromGuides.add(task.id);
  if (quest.event) (quest.event.endUnknown ? eventEndUnknown : eventOver).add(task.id);
}
const SHOWN_ADDED = { '6afff81825e7cd0e1237ebb5': 'complete', '6afff81825e7cd0e1237ebbb': 'active', '6a764077161e4b45b101566e': 'active', '6a763c7bd31fb1191903fc15': 'active' };
for (const id of fromGuides) {
  const { taskRequirements } = taskById.get(id);
  for (const requirement of taskRequirements) followers.set(requirement.task, [...(followers.get(requirement.task) ?? []), id]);
  const met = taskRequirements.every(r => satisfies(state.get(r.task)?.status ?? 'locked', r.status));
  const status = SHOWN_ADDED[id] ?? (met && !eventOver.has(id) && !eventEndUnknown.has(id) ? 'available' : 'locked');
  const open = status === 'locked' || status === 'available';
  state.set(id, { status, source: open ? 'none' : 'log', since: open ? null : iso(NOW - 3 * 86400_000) });
}

// ---- objectives -------------------------------------------------------------------------------
const bossNames = new Set(Object.keys(mapsData.mobs ?? {}).filter(k => /^boss/i.test(k)));
// The app's own rule (QuestBuilder.TypeOf), so that the mock shows the icons the app will.
const typeOfTask = task => {
  const main = task.objectives.filter(o => !o.optional);
  const types = new Set((main.length ? main : task.objectives).map(o => o.type));
  const any = (...wanted) => wanted.some(type => types.has(type));
  if (any('shoot')) return 'elimination';
  if (any('buildWeapon')) return 'weaponAssembly';
  if (any('plantItem', 'plantQuestItem', 'mark', 'useItem')) return 'placement';
  if (any('findQuestItem', 'giveQuestItem')) return 'pickup';
  if (any('visit')) return 'exploration';
  if (any('extract')) return 'extraction';
  if (any('findItem', 'giveItem', 'sellItem')) return 'completion';
  if (any('skill', 'experience')) return 'skill';
  if (any('traderLevel', 'traderStanding')) return 'loyalty';
  return 'other';
};

const OUT_OF_RAID = new Set(['giveItem', 'giveQuestItem', 'buildWeapon', 'traderLevel', 'taskStatus', 'sellItem', 'skill', 'globalVariable', 'traderStanding', 'dialogue']);
const inRaid = objective => !OUT_OF_RAID.has(objective.type);
const positionsOf = objective => [
  ...(objective.zones ?? []).filter(z => z.position).map(z => ({ map: mapNameById.get(z.map), ...z.position, top: z.top, bottom: z.bottom, outline: z.outline })),
  ...(objective.possibleLocations ?? []).flatMap(p => (p.positions ?? []).map(position => ({ map: mapNameById.get(p.map), ...position }))),
].filter(p => p.map);
const objectiveMaps = (task, objective) => {
  const maps = [...new Set([...(objective.maps ?? []).map(id => mapNameById.get(id)), ...positionsOf(objective).map(p => p.map)].filter(Boolean))];
  if (!maps.length && inRaid(objective) && mapNameById.get(task.map)) maps.push(mapNameById.get(task.map));
  return maps;
};
// Which items an objective shows, as TarkovApp.Data's QuestBuilder picks them.
const LONGEST_SELL_LIST = 20;
const itemIds = objective => {
  switch (objective.type) {
    case 'findItem': case 'giveItem': case 'plantItem': return objective.items ?? [];
    case 'sellItem': return (objective.items?.length ?? 0) <= LONGEST_SELL_LIST ? objective.items ?? [] : [];
    case 'findQuestItem': case 'giveQuestItem': case 'plantQuestItem': return [objective.questItem];
    case 'mark': return [objective.markerItem];
    case 'useItem': return objective.useAny ?? [];
    case 'buildWeapon': return [objective.item, ...(objective.containsAll ?? [])];
    default: return [];
  }
};
const objectiveItems = objective => itemIds(objective).filter(Boolean)
  .map(id => item(id, objective.count ?? 1, Boolean(objective.foundInRaid)));
// "Any one of these counts"; a weapon build needs all of its parts.
const anyItem = objective => objective.type !== 'buildWeapon' && itemIds(objective).filter(Boolean).length > 1;

const manualTicks = new Map(); // objectiveId -> {done, count}
{
  const active = tasks.filter(t => state.get(t.id).status === 'active' && t.objectives.length > 1);
  for (const task of active.slice(0, 9)) manualTicks.set(task.objectives[0].id, { done: true });
  const counted = active.flatMap(t => t.objectives).filter(o => o.count > 2 && o.type === 'shoot').slice(0, 3);
  for (const objective of counted) manualTicks.set(objective.id, { done: false, count: Math.floor(objective.count / 2) });
}

// A few active quests whose progress was read from screenshots of the game's Tasks screen.
const gameProgress = new Map(); // questId -> { percent, seenAt }
const screenshotTicks = new Map(); // objectiveId -> { done, count }
{
  const candidates = tasks.filter(t => state.get(t.id).status === 'active' && t.objectives.length >= 2);
  candidates.slice(1, 8).forEach((task, i) => {
    const total = task.objectives.length;
    const done = i === 3 ? 0 : Math.min(total - 1, 1 + (i % 2));
    task.objectives.slice(0, done).forEach(o => screenshotTicks.set(o.id, { done: true }));
    const counted = task.objectives.slice(done).find(o => o.count > 2);
    let partial = 0;
    if (counted && i % 2 === 0) {
      const count = Math.ceil(counted.count * 0.4);
      screenshotTicks.set(counted.id, { done: false, count });
      partial = count / counted.count;
    }
    gameProgress.set(task.id, { percent: Math.round((100 * (done + partial)) / total), seenAt: iso(NOW - (i + 1) * 5_400_000) });
  });
}

const objectiveState = (task, objective) => {
  const status = state.get(task.id).status;
  const target = objective.count > 1 ? objective.count : null;
  if (status === 'complete') return { done: true, doneSource: null, count: target, target };
  const manual = manualTicks.get(objective.id);
  const tick = manual ?? screenshotTicks.get(objective.id);
  if (status === 'active' && tick) {
    return { done: tick.done, doneSource: manual ? 'manual' : 'screenshot', count: target ? (tick.done ? target : tick.count ?? 0) : null, target };
  }
  return { done: false, doneSource: null, count: target ? 0 : null, target };
};

// ---- pins -------------------------------------------------------------------------------------
const PIN_KEYS = ['id', 'kind', 'x', 'y', 'z', 'top', 'bottom', 'outline', 'title', 'subtitle', 'questId', 'objectiveId', 'objectiveType', 'faction', 'mine'];
const round = n => Math.round(n * 100) / 100;
const pin = fields => exactKeys({
  id: fields.id,
  kind: fields.kind,
  x: round(fields.x),
  y: round(fields.y),
  z: round(fields.z),
  top: fields.top === undefined || fields.top === null ? null : round(fields.top),
  bottom: fields.bottom === undefined || fields.bottom === null ? null : round(fields.bottom),
  outline: fields.outline?.length ? fields.outline.map(p => ({ x: round(p.x), z: round(p.z) })) : null,
  title: fields.title,
  subtitle: fields.subtitle ?? null,
  questId: fields.questId ?? null,
  objectiveId: fields.objectiveId ?? null,
  objectiveType: fields.objectiveType ?? null,
  faction: fields.faction ?? null,
  mine: false, // only a saved spot is the player's own, and the mock makes those as they are saved
}, PIN_KEYS, 'Pin');

const variantsOfBase = base => rawMaps.filter(m => baseName(m.normalizedName) === base);
const mapBase = [...displayName.keys()];

const boundsFor = new Map(); // base -> [[x, z], [x, z]] or null for a map without a drawing
const FAR_OUTSIDE = 50;
const visible = (base, p) => {
  const bounds = boundsFor.get(base);
  if (!bounds) return false;
  const [[x1, z1], [x2, z2]] = bounds;
  const dx = Math.max(0, Math.min(x1, x2) - p.x, p.x - Math.max(x1, x2));
  const dz = Math.max(0, Math.min(z1, z2) - p.z, p.z - Math.max(z1, z2));
  return Math.hypot(dx, dz) <= FAR_OUTSIDE;
};

function objectivePinsFor(base) {
  const pins = [];
  for (const task of tasks) {
    for (const objective of task.objectives) {
      if (!inRaid(objective)) continue;
      const seen = new Set();
      const spots = positionsOf(objective).filter(p => {
        const key = `${Math.round(p.x)}/${Math.round(p.z)}`;
        if (p.map !== base || seen.has(key) || !visible(base, p)) return false;
        seen.add(key);
        return true;
      });
      spots.forEach((spot, index) => {
        pins.push(pin({
          ...spot,
          id: `objective:${base}:${objective.id}:${index}`,
          kind: 'objective',
          title: tr(task.name),
          subtitle: objective.optional ? `${tr(objective.description)} (optional)` : tr(objective.description),
          questId: task.id,
          objectiveId: objective.id,
          objectiveType: objective.type,
        }));
      });
    }
  }
  return pins;
}

const FACTION_NAME = { pmc: 'PMC extract', scav: 'Scav extract', shared: 'Shared extract' };

/** Extracts and transits, which are always drawn. `keys` notes which exit an objective can name. */
function staticPinsFor(base) {
  const pins = [];
  const keys = new Map(); // exit key -> pin ids
  const seen = new Set();
  const once = key => (seen.has(key) ? false : Boolean(seen.add(key)));
  const note = (key, id) => keys.set(key, [...(keys.get(key) ?? []), id]);
  // Exits are merged as the app's MapCatalog merges them: the base map first, then its variants, which
  // repeat its exits without a side.
  const exits = [];
  const variant = m => Number(m.normalizedName !== base);
  for (const map of variantsOfBase(base).sort((a, b) => variant(a) - variant(b) || a.normalizedName.localeCompare(b.normalizedName))) {
    for (const exit of map.extracts ?? []) {
      if (!visible(base, exit.position)) continue;
      const namesakes = exits.filter(e => e.name === mapsTr(exit.name).toLowerCase());
      if (namesakes.some(e => Math.abs(e.x - exit.position.x) <= 10 && Math.abs(e.z - exit.position.z) <= 10
        && (!exit.faction || !e.faction || e.faction === exit.faction))) continue;
      const known = [...new Set(namesakes.map(e => e.faction))];
      const faction = exit.faction ?? (known.length === 1 ? known[0] : null);
      exits.push({ name: mapsTr(exit.name).toLowerCase(), x: exit.position.x, z: exit.position.z, faction });
      const id = `extract:${base}:${slug(mapsTr(exit.name))}:${faction}:${pins.length}`;
      note(exit.name, id);
      pins.push(pin({
        ...exit.position,
        id,
        kind: 'extract',
        top: exit.top,
        bottom: exit.bottom,
        outline: exit.outline,
        title: mapsTr(exit.name),
        subtitle: [FACTION_NAME[faction] ?? 'Extract', exit.switches?.length ? 'needs a switch' : null].filter(Boolean).join(' · '),
        faction,
      }));
    }
    for (const stop of map.btrStops ?? []) {
      if (!visible(base, stop)) continue;
      pins.push(pin({ x: stop.x, y: stop.y, z: stop.z, id: `btr:${base}:${pins.length}`, kind: 'btr', title: mapsTr(stop.name), subtitle: 'BTR stop' }));
    }
    for (const transit of map.transits ?? []) {
      if (!visible(base, transit.position) || !once(`t/${transit.description}/${Math.round(transit.position.x / 10)}`)) continue;
      const id = `transit:${base}:${transit.id}:${pins.length}`;
      note(transit.description?.replace(/_DESC$/, ''), id);
      pins.push(pin({
        ...transit.position,
        id,
        kind: 'transit',
        top: transit.top,
        bottom: transit.bottom,
        outline: transit.outline,
        title: mapsTr(transit.description),
        subtitle: 'Transit',
      }));
    }
  }
  return { pins, keys };
}

/** Boss areas and locked doors: drawn only while an objective of an active quest needs them. */
function helpPinsFor(base, exitKeys) {
  const boss = []; // { pin, uses: [{ questId, objectiveId }] }
  const doors = [];
  const links = []; // exits an objective names: { pinId, questId, objectiveId }
  const bossSeen = new Set();
  const areas = variantsOfBase(base).flatMap(map => (map.bosses ?? []).flatMap(b => (b.spawnLocations ?? []).map(location => ({ mob: b.mob, chance: b.spawnChance, location }))));
  for (const { mob, chance, location } of areas) {
    const positions = location.positions ?? [];
    if (!positions.length || !chance || !bossNames.has(mob) || bossSeen.has(`${mob}/${location.name}`)) continue;
    bossSeen.add(`${mob}/${location.name}`);
    const centre = positions.reduce((sum, p) => ({ x: sum.x + p.x / positions.length, y: sum.y + p.y / positions.length, z: sum.z + p.z / positions.length }), { x: 0, y: 0, z: 0 });
    if (!visible(base, centre)) continue;
    const uses = tasks.flatMap(task => task.objectives
      .filter(o => {
        if (o.type !== 'shoot' || !(o.targetNames ?? []).includes(mob)) return false;
        const maps = objectiveMaps(task, o);
        return maps.length === 0 || maps.includes(base);
      })
      .map(o => ({ questId: task.id, objectiveId: o.id, objectiveType: o.type })));
    if (!uses.length) continue;
    boss.push({
      uses,
      pin: pin({
        ...centre,
        id: `boss:${base}:${mob}:${boss.length}`,
        kind: 'boss',
        title: mapsTr(mob),
        subtitle: `Spawn area: ${mapsTr(location.name)} · ${Math.round(chance * 100)}% boss chance`,
      }),
    });
  }
  const doorSeen = new Set();
  for (const map of variantsOfBase(base)) {
    for (const lock of map.locks ?? []) {
      const spot = `${lock.key}/${Math.round(lock.position.x)}/${Math.round(lock.position.z)}`;
      if (doorSeen.has(spot) || !visible(base, lock.position)) continue;
      const uses = tasks.flatMap(task => [
        ...task.objectives
          .filter(o => inRaid(o) && objectiveMaps(task, o).includes(base) && (o.requiredKeys ?? []).flat().includes(lock.key))
          .map(o => ({ questId: task.id, objectiveId: o.id, objectiveType: o.type })),
        ...((task.neededKeys ?? []).some(n => mapNameById.get(n.map) === base && (n.keys ?? []).includes(lock.key)) ? [{ questId: task.id, objectiveId: null }] : []),
      ]);
      if (!uses.length) continue;
      doorSeen.add(spot);
      doors.push({
        uses,
        pin: pin({
          ...lock.position,
          id: `key:${base}:${lock.id}`,
          kind: 'key',
          title: itemsEn[`${lock.key} Name`] ?? 'Unknown key',
          subtitle: (lock.lockType === 'trunk' ? 'Locked trunk' : 'Locked door') + (lock.needsPower ? ' · needs power' : ''),
        }),
      });
    }
  }
  for (const task of tasks) {
    for (const objective of task.objectives) {
      if (!objective.exitName || !inRaid(objective) || !objectiveMaps(task, objective).includes(base)) continue;
      for (const pinId of exitKeys.get(objective.exitName) ?? []) links.push({ pinId, questId: task.id, objectiveId: objective.id, objectiveType: objective.type });
    }
  }
  return { boss, doors, links };
}

// ---- unplaced objectives ----------------------------------------------------------------------
function hintFor(base, objective, anyMap, maps, help, drawable) {
  const parts = [];
  if (anyMap) parts.push('Any map');
  if (!drawable) parts.push('This map has no drawing');
  else {
    const elsewhere = [...new Set(positionsOf(objective).map(p => p.map).filter(m => m !== base))];
    if (elsewhere.length) parts.push(`Marked on ${elsewhere.map(m => displayName.get(m) ?? m).join(', ')}`);
  }
  if (objective.type === 'findItem') parts.push(objective.foundInRaid ? 'Loot, found in raid' : 'Loot');
  const bosses = (objective.targetNames ?? []).filter(n => bossNames.has(n));
  if (objective.type === 'shoot' && bosses.length) parts.push(`Target: ${bosses.map(n => mapsTr(n).replaceAll('\n', ' ')).join(', ')}`);
  if (help.boss.some(b => b.uses.some(u => u.objectiveId === objective.id))) parts.push('Boss spawn areas are marked');
  if (help.doors.some(d => d.uses.some(u => u.objectiveId === objective.id))) parts.push('The locked door is marked');
  return parts.length ? parts.join(' · ') : 'No position in the data';
}

function unplacedFor(base, placed, help, drawable) {
  const here = [];
  const anywhere = [];
  for (const task of tasks) {
    for (const objective of task.objectives) {
      if (!inRaid(objective)) continue;
      const maps = objectiveMaps(task, objective);
      const anyMap = maps.length === 0;
      if ((!anyMap && !maps.includes(base)) || placed.has(objective.id)) continue;
      (anyMap ? anywhere : here).push(exactKeys({
        questId: task.id,
        questName: tr(task.name),
        objectiveId: objective.id,
        text: tr(objective.description),
        type: objective.type,
        hint: hintFor(base, objective, anyMap, maps, help, drawable),
        anyMap,
      }, ['questId', 'questName', 'objectiveId', 'text', 'type', 'hint', 'anyMap'], 'unplaced objective'));
    }
  }
  return [...here, ...anywhere];
}

// ---- map details ------------------------------------------------------------------------------
const BELOW = /under|bunker|basement|tunnel|garage|technical/i;
function floorsFor(config, kind) {
  if (!config || kind === 'none') return [];
  const ground = {
    id: 'base', name: config.layerLabel ?? 'Ground', svgLayer: kind === 'svg' ? config.svgLayer ?? null : null,
    tileUrl: config.tilePath ?? null, extents: [{ height: config.heightRange ?? [-1e9, 1e9], bounds: null }],
  };
  const layers = (config.layers ?? []).map(layer => ({
    id: slug(layer.name), name: layer.name, svgLayer: kind === 'svg' ? layer.svgLayer ?? null : null,
    tileUrl: layer.tilePath ?? null, extents: layer.extents ?? [],
  }));
  return [ground, ...layers];
}

function projectionFor(base) {
  const config = mapConfig.find(g => g.normalizedName === base)?.maps.find(m => m.projection === 'interactive');
  const kind = config?.svgPath ? 'svg' : config?.tilePath ? 'tiles' : 'none';
  const projection = exactKeys({
    kind,
    url: kind === 'svg' ? config.svgPath : kind === 'tiles' ? config.tilePath : null,
    rotation: config?.coordinateRotation ?? 0,
    transform: config?.transform ?? null,
    bounds: config?.bounds ?? null,
    svgBounds: config?.svgBounds ?? null,
    tileSize: config?.tileSize ?? (kind === 'none' ? null : 256),
    minZoom: config?.minZoom ?? null,
    maxZoom: config?.maxZoom ?? null,
    author: config?.author ?? null,
    licence: kind === 'svg' ? 'CC BY-NC-SA 4.0' : null,
  }, ['kind', 'url', 'rotation', 'transform', 'bounds', 'svgBounds', 'tileSize', 'minZoom', 'maxZoom', 'author', 'licence'], 'projection');
  return { projection, config };
}

/** Place names, as the app gives them. */
const labelsFor = config => (config?.labels ?? [])
  .filter(l => l.text?.trim() && l.position?.length === 2)
  .map(l => exactKeys({
    text: l.text.trim(), x: l.position[0], z: l.position[1], rotation: Number(l.rotation ?? 0),
    size: l.size ?? null, top: l.top ?? null, bottom: l.bottom ?? null,
  }, ['text', 'x', 'z', 'rotation', 'size', 'top', 'bottom'], 'label'));

// ---- the main story, from the app's own data -----------------------------------------------------
function storyMock() {
  const book = JSON.parse(readFileSync(path.join(here, '..', '..', 'TarkovApp.App', 'Story', 'story.json'), 'utf8'));
  return {
    chapters: book.chapters.map(chapter => ({
      id: chapter.id,
      name: chapter.name,
      automatic: chapter.automatic,
      requires: chapter.requires,
      howToStart: chapter.howToStart.text,
      startConfirmed: chapter.howToStart.confirmed,
      keys: chapter.keys.map(key => item(key.item)),
      starts: chapter.starts.map(start => ({
        id: `story:${start.id}`,
        map: start.map,
        mapName: displayName.get(start.map) ?? start.map,
        x: start.at?.[0] ?? null,
        y: start.at?.[1] ?? null,
        z: start.at?.[2] ?? null,
        title: start.title,
        text: start.text,
        approximate: true,
        radius: start.radius ?? null,
        area: start.area ?? null,
        confirmed: start.confirmed,
        floor: start.floor ?? null,
      })),
      steps: chapter.steps.map(step => ({ id: step.id, text: step.text, map: step.map ?? null, confirmed: step.confirmed, places: step.places ?? [] })),
    })),
  };
}

// ---- write ------------------------------------------------------------------------------------
rmSync(outDir, { recursive: true, force: true });
mkdirSync(outDir, { recursive: true });
const write = (name, value) => writeFileSync(path.join(outDir, name), JSON.stringify(value));

const mapFiles = new Map();
for (const base of mapBase) {
  const { projection, config } = projectionFor(base);
  boundsFor.set(base, projection.kind === 'none' ? null : projection.bounds);
  const drawable = projection.kind !== 'none';
  const objectivePins = objectivePinsFor(base);
  const { pins: staticPins, keys } = drawable ? staticPinsFor(base) : { pins: [], keys: new Map() };
  const help = helpPinsFor(base, keys);
  const placed = new Set([...objectivePins.map(p => p.objectiveId), ...help.links.map(l => l.objectiveId)]);
  const file = {
    map: base,
    name: displayName.get(base),
    projection,
    floors: floorsFor(config, projection.kind),
    labels: labelsFor(config),
    staticPins,
    objectivePins,
    bossPins: help.boss,
    keyPins: help.doors,
    exitLinks: help.links,
    unplacedCandidates: unplacedFor(base, placed, help, drawable),
  };
  mapFiles.set(base, file);
  write(`map-${base}.json`, file);
}

const ordered = [...mapOrder.filter(m => mapFiles.has(m)), ...[...mapFiles.keys()].filter(m => !mapOrder.includes(m))];
write('maps.json', {
  maps: ordered.map(name => ({ map: name, name: displayName.get(name), drawable: mapFiles.get(name).projection.kind !== 'none' })),
});

// an exit or transit an objective names, as the maps show it
const exitName = name => {
  const key = name.trim();
  for (const map of rawMaps) {
    const exit = (map.extracts ?? []).find(e => e.name === key);
    if (exit) return mapsTr(exit.name);
    const transit = (map.transits ?? []).find(t => t.description === `${key}_DESC`);
    if (transit) return mapsTr(transit.description);
  }
  return tasksEn[name] ?? tasksEn[key] ?? key;
};
const { conditionsOf, buildOf } = createMockConditions({ tr, itemsEn, itemsData, item, exitName });
const { failsOf, closesOf } = createMockOutcomes({
  tasks, tr, itemsEn, mobName: key => mapsTr(key).replaceAll('\n', ' '), traderName: id => trader(id).name, exitName,
});

const rows = [];
const details = {};
for (const task of tasks) {
  const current = state.get(task.id);
  const taskMaps = new Set([
    ...task.objectives.flatMap(o => objectiveMaps(task, o)),
    ...(task.map ? [mapNameById.get(task.map)] : []),
  ].filter(Boolean));
  const objectives = task.objectives.map(objective => {
    const progress = objectiveState(task, objective);
    return {
      id: objective.id,
      type: objective.type,
      text: tr(objective.description),
      optional: Boolean(objective.optional),
      done: progress.done,
      doneSource: progress.doneSource,
      count: progress.count,
      target: progress.target,
      foundInRaid: Boolean(objective.foundInRaid),
      maps: objectiveMaps(task, objective),
      items: objectiveItems(objective),
      anyItem: anyItem(objective),
      conditions: conditionsOf(objective),
      build: buildOf(objective),
    };
  });
  const levelRequirement = task.traderRequirements.find(r => r.requirementType === 'level');
  const gate = task.otherRequirements?.find(r => r.type === 'questPool' || r.type === 'globalVariable');
  const loyaltyLevel = levelRequirement?.value ?? (gate ? counters.get(gate.variableId)?.level ?? null : null);
  rows.push(exactKeys({
    id: task.id,
    name: tr(task.name),
    known: true,
    group: 'side',
    trader: trader(task.trader),
    type: typeOfTask(task),
    loyaltyLevel,
    minLevel: task.minPlayerLevel > 1 ? task.minPlayerLevel : null,
    maps: [...taskMaps].map(m => ({ map: m, name: displayName.get(m) ?? m })),
    status: current.status,
    source: current.source,
    since: current.since,
    removed: removedIds.has(task.id),
    eventOver: eventOver.has(task.id),
    eventEndUnknown: eventEndUnknown.has(task.id),
    oldName: false,
    gameProgress: current.status === 'active' ? gameProgress.get(task.id) ?? null : null,
    fromGuides: fromGuides.has(task.id),
  }, ['id', 'name', 'known', 'group', 'trader', 'type', 'loyaltyLevel', 'minLevel', 'maps', 'status', 'source', 'since', 'removed', 'eventOver', 'eventEndUnknown', 'oldName', 'gameProgress', 'fromGuides'], 'QuestRow'));

  const requirements = [];
  for (const requirement of task.taskRequirements) {
    const other = taskById.get(requirement.task);
    if (!other) continue;
    const wanted = requirement.status.includes('complete') ? 'Finish' : requirement.status.includes('failed') ? 'Fail' : 'Start';
    requirements.push({ kind: 'quest', text: `${wanted} "${tr(other.name)}"`, met: satisfies(state.get(other.id).status, requirement.status), questId: other.id });
  }
  if (task.minPlayerLevel > 1) requirements.push({ kind: 'level', text: `Reach level ${task.minPlayerLevel}`, met: null, questId: null });
  for (const r of task.traderRequirements) {
    const name = trader(r.trader).name;
    requirements.push({
      kind: r.requirementType === 'level' ? 'loyalty' : 'standing',
      text: r.requirementType === 'level' ? `${name} loyalty level ${r.value}` : `${name} standing ${r.compareMethod} ${r.value}`,
      met: null,
      questId: null,
    });
  }
  if (gate) {
    const counted = (gate.quests ?? []).map(id => taskById.get(id)).filter(t => t && state.has(t.id))
      .map(t => ({ id: t.id, name: tr(t.name), done: state.get(t.id).status === 'complete' }));
    const met = counted.length && counted.filter(q => q.done).length >= gate.value ? true : null;
    requirements.push({ kind: 'questCount', text: questCountText(gate, task.trader), met, questId: null, counted });
  }
  for (const r of task.otherRequirements?.filter(o => o.type === 'dialogue') ?? []) {
    requirements.push({ kind: 'dialogue', text: `Talk to ${(r.traders ?? []).map(id => trader(id).name).join(' or ') || 'a trader'}`, met: null, questId: null });
  }
  const wait = task.availableDelaySecondsMin >= 60 ? Math.round(task.availableDelaySecondsMin / 360) / 10 : 0;
  if (wait) requirements.push({ kind: 'delay', text: `Appears ${wait} hours after its other requirements are met`, met: null, questId: null });
  if (addedRequirements.has(task.id)) requirements.push({ kind: 'other', text: addedRequirements.get(task.id), met: null, questId: null });

  const keyIds = [...new Set([...(task.neededKeys ?? []).flatMap(n => n.keys ?? []), ...task.objectives.flatMap(o => (o.requiredKeys ?? []).flat())])];
  const rewards = [];
  if (task.experience) rewards.push({ kind: 'experience', text: `+${task.experience.toLocaleString('en-US').replaceAll(',', ' ')}`, item: null });
  for (const standing of task.finishRewards.traderStanding ?? []) {
    rewards.push({ kind: 'standing', text: `${trader(standing.trader).name} ${standing.standing >= 0 ? '+' : ''}${standing.standing}`, item: null });
  }
  for (const reward of task.finishRewards.items ?? []) rewards.push({ kind: 'item', text: itemsEn[`${reward.item} Name`] ?? 'Unknown item', item: item(reward.item, reward.count) });
  for (const skill of task.finishRewards.skillLevelReward ?? []) rewards.push({ kind: 'skill', text: `${skill.skill} +${skill.level}`, item: null });
  for (const offer of task.finishRewards.offerUnlock ?? []) {
    rewards.push({ kind: 'unlock', text: `Buy from ${trader(offer.trader).name} (loyalty ${offer.level}): ${itemsEn[`${offer.item} Name`] ?? 'item'}`, item: item(offer.item, offer.count ?? 1) });
  }

  details[task.id] = {
    description: null,
    imageUrl: task.taskImageLink ?? null,
    wikiUrl: task.wikiLink ?? null,
    objectives,
    requirements: requirements.map(r => ({ counted: [], ...r })),
    requiredKeys: keyIds.map(id => item(id)),
    startItems: (task.startRewards.items ?? []).map(r => item(r.item, r.count)),
    rewards,
    unlocks: [...new Set(followers.get(task.id) ?? [])]
      .filter(id => !removedIds.has(id) || state.get(id).status === 'active')
      .map(id => ({ id, name: tr(taskById.get(id).name) }))
      .sort((a, b) => a.name.localeCompare(b.name)),
    fails: failsOf(task),
    closes: closesOf(task),
    // what the guide says besides earlier quests and levels; quests.get has them among the requirements
    unlock: requirements.filter(r => ['standing', 'questCount', 'dialogue', 'delay', 'other'].includes(r.kind)).map(r => r.text),
    restartable: Boolean(task.restartable),
    otherMode: null,
  };
}

// One quest as if the mode's own data lacked it, to show how the app says where a borrowed one comes from.
const borrowed = tasks.find(task => state.get(task.id).status === 'active');
if (borrowed) details[borrowed.id].otherMode = 'pvp-season';

// Quests tarkov.dev does not know: only the trader and the date are in the logs.
const unknownTraders = ['54cb50c76803fa8b248b4571', '54cb57776803fa99248b456e', '58330581ace78e27b8b10cee', '5c0647fdd443bc2504c2d371', '5a7c2eca46aef81a7ca2145d'];
const unknownRow = (id, traderId, more = {}) => {
  rows.push({
    id, name: '', known: false, group: 'side', trader: trader(traderId), type: 'other',
    loyaltyLevel: null, minLevel: null, maps: [], status: 'active', source: 'log', since: daysAgo(0, 25), removed: false,
    eventOver: false, eventEndUnknown: false, oldName: false, gameProgress: null, fromGuides: false, ...more,
  });
  details[id] = { description: null, imageUrl: null, wikiUrl: null, objectives: [], requirements: [], requiredKeys: [], startItems: [], rewards: [], unlocks: [], fails: [], closes: [], unlock: [], restartable: false, otherMode: null };
};
for (let i = 0; i < 8; i += 1) {
  unknownRow(`6b00000000000000000000${String(i + 1).padStart(2, '0')}`, pick(unknownTraders),
    i === 0 ? { gameProgress: { percent: 50, seenAt: iso(NOW - 3_600_000) } } : {});
}
// names only (old-quests.json): a past event's quest the logs started, and one gone from the game and still open
const oldBook = JSON.parse(readFileSync(path.join(here, '..', '..', 'TarkovApp.Data', 'old-quests.json'), 'utf8')).quests;
const oldRow = (id, more) => unknownRow(id, oldBook[id].trader, { name: oldBook[id].name, oldName: true, ...more });
oldRow('6aba40a15ef26da1360746b8', { status: 'locked', eventOver: true });
oldRow('5dc53acb86f77469c740c893', { removed: true });

write('quests.json', { rows });
write('story.json', storyMock());
const wanted = tasks.filter(t => (!removedIds.has(t.id) && !eventOver.has(t.id) && !eventEndUnknown.has(t.id)) || state.get(t.id).status === 'active');
write('items.json', buildItemsMock({ dataDir, tasks: wanted, state, item, tr, faction: FACTION }));
write('quest-details.json', details);
// the app's own tips, from every file of the folder, so the browser shows what the app shows;
// without those on the other faction's quests, which the mock player does not have
const tipFolder = path.join(here, '..', '..', 'TarkovApp.App', 'Guides', 'tips');
write('tips.json', {
  tips: readdirSync(tipFolder).filter(name => name.endsWith('.json')).sort()
    .flatMap(name => JSON.parse(readFileSync(path.join(tipFolder, name), 'utf8')).tips ?? [])
    .filter(tip => details[tip.quest]),
});
write('app.json', {
  appState: exactKeys({
    mode: 'pve',
    readLogs: true,
    readScreenshots: true,
    readTaskScreens: true,
    autoUpdate: true,
    blockWikiAds: true,
    gameFolder: 'D:\\Games\\Escape from Tarkov',
    screenshotFolder: 'C:\\Users\\Player\\Documents\\Escape from Tarkov\\Screenshots',
    dataUpdated: '2026-12-31T09:12:00+01:00',
    logsReadUntil: '2026-12-31T11:02:00+01:00',
    raid: null,
    warnings: [],
  }, ['mode', 'readLogs', 'readScreenshots', 'readTaskScreens', 'autoUpdate', 'blockWikiAds', 'gameFolder', 'screenshotFolder', 'dataUpdated', 'logsReadUntil', 'raid', 'warnings'], 'AppState'),
  suggestions,
});

const counts = {};
for (const row of rows) counts[row.status] = (counts[row.status] ?? 0) + 1;
console.log('quests', rows.length, counts, 'suggestions', suggestions.length);
console.log('maps', ordered.map(m => `${m}:${mapFiles.get(m).objectivePins.length}+${mapFiles.get(m).staticPins.length}+${mapFiles.get(m).bossPins.length}+${mapFiles.get(m).keyPins.length}`).join(' '));
