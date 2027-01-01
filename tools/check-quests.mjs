// Mechanical checks over every quest of the tarkov.dev data: what a step's text says against its structured
// fields, places against the maps, requirements, game modes, hand-ins.
//   node tools/check-quests.mjs [--data <folder>] [--modes <folder>] [--new] [--kind <kind>]
// --data: the files tools/get-data.mjs makes (default local/tarkov-data of this checkout).
// --modes: the task lists of the regular and pvp-season modes (https://json.tarkov.dev/<mode>/tasks and tasks_en,
//   saved as tasks_<mode>.json and tasks_en_<mode>.json; default: the data folder). Without them modes are not compared.
// --new: only findings that nobody has judged yet.  --kind: only one kind.
// Judgements are kept in tools/check-quests.judged.json; a finding that changes gets a new key and is new again.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const args = process.argv.slice(2);
const option = (name, fallback) => {
  const at = args.indexOf(name);
  return at >= 0 ? args[at + 1] : fallback;
};
const dataDir = option('--data', path.join(here, '..', 'local', 'tarkov-data'));
const modesDir = option('--modes', dataDir);
const onlyNew = args.includes('--new');
const onlyKind = option('--kind', null);

const readJson = (file, dir = dataDir) => JSON.parse(readFileSync(path.join(dir, file), 'utf8'));
const optional = (file, dir = dataDir) => (existsSync(path.join(dir, file)) ? readJson(file, dir) : null);

const tasksData = readJson('tasks_pve.json').data;
const tasks = Object.values(tasksData.tasks);
const byId = new Map(tasks.map((task) => [task.id, task]));
const en = readJson('tasks_en_pve.json').data;
const itemNames = readJson('items_en.json').data;
const mapsData = readJson('maps.json').data;
const mapConfig = readJson('mapcfg.json');
const traders = readJson('traders.json').data;

const name = (task) => en[task.name] ?? task.normalizedName;
const textOf = (objective) => en[objective.description] ?? '';
const itemName = (id) => itemNames[`${id} Name`] ?? en[`${id} Name`] ?? en[`${id} name`] ?? id;
const shortName = (id) => itemNames[`${id} ShortName`] ?? en[`${id} ShortName`] ?? null;
const traderName = (id) => {
  const slug = traders[id]?.normalizedName;
  return slug === 'btr-driver' ? 'BTR driver' : slug ? slug[0].toUpperCase() + slug.slice(1) : id;
};

// ---- maps, as MapCatalog folds them ---------------------------------------------------------------------------

const config = new Map();
const baseOfName = new Map();
for (const group of mapConfig) {
  const drawing = group.maps.find((map) => map.projection === 'interactive');
  if (!drawing) continue;
  config.set(group.normalizedName, drawing);
  for (const variant of drawing.altMaps ?? []) baseOfName.set(variant, group.normalizedName);
}
const maps = new Map(); // base name -> features of the map and its variants
const baseOfId = new Map();
for (const map of Object.values(mapsData.maps)) {
  const base = baseOfName.get(map.normalizedName) ?? map.normalizedName;
  baseOfId.set(map.id, base);
  if (!maps.has(base)) maps.set(base, { base, config: config.get(base), extracts: [], transits: [], locks: [] });
  const entry = maps.get(base);
  entry.extracts.push(...(map.extracts ?? []));
  entry.transits.push(...(map.transits ?? []));
  entry.locks.push(...(map.locks ?? []));
}

const outsideBounds = (base, x, z) => {
  const bounds = maps.get(base)?.config?.bounds;
  if (!bounds) return 0;
  const [[x1, z1], [x2, z2]] = bounds;
  const dx = Math.max(0, Math.min(x1, x2) - x, x - Math.max(x1, x2));
  const dz = Math.max(0, Math.min(z1, z2) - z, z - Math.max(z1, z2));
  return Math.hypot(dx, dz);
};

// MapFloors.Match of the app: the upper floors a point is on; [] means the ground level.
const floorsAt = (base, x, y, z, top, bottom) => {
  const high = top ?? y;
  const low = bottom ?? y;
  return (maps.get(base)?.config?.layers ?? [])
    .filter((layer) =>
      (layer.extents ?? []).some(({ height, bounds }) => {
        if (!height || !(high >= height[0] && low < height[1])) return false;
        return (
          !bounds?.length ||
          bounds.some(
            ([[x1, z1], [x2, z2]]) =>
              x >= Math.min(x1, x2) && x <= Math.max(x1, x2) && z >= Math.min(z1, z2) && z <= Math.max(z1, z2),
          )
        );
      }),
    )
    .map((layer) => layer.name);
};

/** Every position of an objective: zones and the possible spawns of an item, with the base map. */
const positionsOf = (objective) => {
  const positions = [];
  for (const zone of objective.zones ?? []) {
    if (zone.position) positions.push({ map: baseOfId.get(zone.map), ...zone.position, top: zone.top, bottom: zone.bottom, zone: zone.id });
  }
  for (const location of objective.possibleLocations ?? []) {
    for (const point of location.positions ?? []) positions.push({ map: baseOfId.get(location.map), ...point, spawn: true });
  }
  return positions.filter((position) => position.map);
};

const mapsOf = (objective) =>
  new Set([...(objective.maps ?? []).map((id) => baseOfId.get(id)), ...positionsOf(objective).map((p) => p.map)].filter(Boolean));

// The maps a text names. Capitals matter: "factory" or "woods" in lower case are usually just words.
const mapWords = [
  ['customs', /\bCustoms\b/],
  ['woods', /\bWoods\b/],
  ['shoreline', /\bShoreline\b/],
  ['lighthouse', /\bLighthouse\b/],
  ['interchange', /\bInterchange\b/],
  ['reserve', /\bReserve\b/],
  ['factory', /\bFactory\b/],
  ['streets-of-tarkov', /\bStreets of Tarkov\b|\bon Streets\b|\bStreets\b/],
  ['the-lab', /\bThe Lab\b|\bthe Lab\b|\bLaboratory\b|\bLabs\b|\bin Lab\b/],
  ['ground-zero', /\bGround Zero\b/],
  ['the-labyrinth', /\bLabyrinth\b/],
  ['terminal', /\bTerminal\b/],
  ['icebreaker', /\bIcebreaker\b|\bicebreaker\b/],
];
const itemNamesWithMaps = [...new Set(Object.entries(itemNames)
  .filter(([key, words]) => / (?:Short)?Name$/.test(key) && itemNames[key.replace(/ .*/, ' ShortName')]
    && /Customs|Woods|Shoreline|Lighthouse|Interchange|Reserve|Factory|Streets|Lab|Ground Zero|Terminal|Icebreaker/.test(words) && words.includes(' ')
    && !/^(?:Streets of Tarkov|Ground Zero|The Lab)$/.test(words))
  .map(([, words]) => words))].sort((a, b) => b.length - a.length);
// Places whose names hold a map's name.
const notMaps = [/\bLighthouse (?:building|Island)\b/gi, /\bLighthouse Keeper\b/g, /\bReserve (?:military )?base\b/g, /\bFactory (?:emergency exit )?key\b/g];
const clean = (text) => {
  let result = text;
  for (const pattern of notMaps) result = result.replace(pattern, ' ');
  for (const words of itemNamesWithMaps) result = result.split(words).join(' ');
  return result;
};
const mapsIn = (text) => new Set(mapWords.filter(([, pattern]) => pattern.test(text)).map(([map]) => map));
const anyMapWord = mapWords.map(([, pattern]) => pattern.source).join('|');
// "excluding Factory", "the Woods transit", "transit to Lighthouse", "the passage leading to Streets"
const excludedPart = new RegExp(`\\b(?:excluding|except(?: for)?) (?:(?:the )?(?:${anyMapWord}))`, 'gi');
const towards = new RegExp(`(?:\\b(?:transit|passage)(?: leading)?(?: from (?:the )?[A-Z][\\w ]+?)? to (?:(?:the )?(?:${anyMapWord}))|(?:the )?(?:${anyMapWord}) transit)`, 'g');
const mapsExcluded = (text) => mapsIn((clean(text).match(excludedPart) ?? []).join(' '));
const mapsNamed = (text) => mapsIn(clean(text).replace(excludedPart, ' ').replace(towards, ' '));

// ---- item names in texts -------------------------------------------------------------------------------------

const allItemIds = [...new Set(Object.keys(itemNames).map((key) => key.split(' ')[0]))];
const escape = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
const wordPattern = (words) => new RegExp(`(?<![A-Za-z0-9-])${escape(words)}(?![A-Za-z0-9])`, 'i');
const keyIds = allItemIds.filter((id) => / (?:key|keycard)\b|\bkey\b|\bkeycard\b/i.test(itemName(id)) && !/key ?(?:tool|holder)|monkey|keycard holder/i.test(itemName(id)));

// ---- findings --------------------------------------------------------------------------------------------------

const findings = [];
const report = (kind, task, objective, observed, detail) => {
  const finding = {
    kind,
    key: [kind, task.id, objective?.id ?? '', observed].join('|'),
    quest: name(task),
    text: objective ? textOf(objective) : '',
    detail,
  };
  findings.push(finding);
  return finding;
};

const OUT_OF_RAID = new Set(['giveItem', 'giveQuestItem', 'buildWeapon', 'traderLevel', 'taskStatus', 'sellItem', 'skill', 'globalVariable', 'traderStanding', 'dialogue']);
const NEEDS_PLACE = new Set(['visit', 'plantItem', 'plantQuestItem', 'mark', 'useItem', 'findQuestItem']);

// Text with the numbers that are not amounts taken out: models, calibres, distances, hours, room and house numbers.
const itemNamesWithDigits = allItemIds
  .flatMap((id) => [itemNames[`${id} Name`], itemNames[`${id} ShortName`]])
  .filter((words) => words && /\d/.test(words) && words.length > 2)
  .sort((a, b) => b.length - a.length);
const amountsIn = (text) => {
  let clean = text;
  for (const words of itemNamesWithDigits) {
    if (clean.toLowerCase().includes(words.toLowerCase())) clean = clean.replace(wordPattern(words), ' ');
  }
  clean = clean
    .replace(/\b\d+-\d+x\d+\b/g, ' ') // scope magnifications: 1-8x24
    .replace(/\b\d+(?:\.\d+)?x\d+(?:mm)?R?\b/g, ' ')
    .replace(/\b\d+\/\d+\b/g, ' ')
    .replace(/(?<![A-Za-z])\.\d+(?:\s*(?:ACP|BMG|Lapua|Blackout|Magnum))?/g, ' ')
    .replace(/\b[A-Za-z]{1,6}-?\d+[A-Za-z0-9-]*/g, ' ') // models: M4A1, T-90, BTR-82A, MP7, KS-23
    .replace(/\b\d+[A-Za-z]+\d*\b(?!\s*(?:m|meters?|metres?)\b)/g, ' ')
    .replace(/\b\d+\s*(?:-\s*)?(?:m\b|meters?|metres?)/g, ' ')
    .replace(/\b\d{1,2}:\d{2}\b/g, ' ')
    .replace(/\b(?:level|Level|Class|class|Prestige|Model|Folder|folder|record|Register|room|Room|apartment|Apartment|building|office|house|Item|Part|gate|Gate|floor|Klimov[a]?|Chekannaya|Zmeisky|Primorsky|number|No\.|Cardinal|unit|sector|block)\s*#?\d+(?:\s*(?:-|or)\s*\d+)?/g, ' ')
    .replace(/#\s*\d+(?:-\d+)?/g, ' ')
    .replace(/\b\d+\s*(?:minutes?|seconds?|hours?|%)/gi, ' ')
    .replace(/\b\d+-\d+(?:x\d+)?\b/g, ' ')
    .replace(/\b\d+\+/g, ' ')
    .replace(/\b(?:two|three|four) (?=chair)/gi, ' ')
    .replace(/\b\d+(?:st|nd|rd|th)\b/g, ' ')
    .replace(/\b(?:one|two|three|four|five)[- ]stor(?:e)?y\b/gi, ' ');
  const amounts = [...clean.matchAll(/(?<![\w.])(\d{1,3}(?:,\d{3})+|\d+)(?![\w.]|\.\d)/g)].map((m) => Number(m[1].replace(/,/g, '')));
  const words = { two: 2, three: 3, four: 4, five: 5, six: 6, seven: 7, eight: 8, nine: 9, ten: 10 };
  for (const match of clean.matchAll(/\b(two|three|four|five|six|seven|eight|nine|ten)\b/gi)) amounts.push(words[match[1].toLowerCase()]);
  return amounts;
};

const floorWords = [
  [/\b(?:second|2nd) floor\b/i, ['2nd Floor']],
  [/\b(?:third|3rd) floor\b/i, ['3rd Floor']],
  [/\b(?:fourth|4th) floor\b/i, ['4th Floor']],
  [/\b(?:fifth|5th) floor\b/i, ['5th Floor']],
  [/\bbasement\b|\bunderground\b|\bbunkers?\b|\btunnels?\b|\bsewers?\b/i, ['Underground', 'Bunkers', 'Tunnels']],
  [/\b(?:first|1st|ground) floor\b/i, []],
];

const roomLike = /\b(?:room|office|apartment|storage|bunker|facility|warehouse|cabin|house|station|dorm|shed|safe|kitchen|laboratory|lab|cafe|store|shop|clinic|arsenal|server|utility|container|gate|door|section)\b/;
const traderWords = ['Prapor', 'Therapist', 'Fence', 'Skier', 'Peacekeeper', 'Mechanic', 'Ragman', 'Jaeger', 'Ref', 'Lightkeeper'];

// enemies a text can name, and the target keys that stand for them
const enemies = [
  ['Reshala', /\bReshala\b/, /^(?:bossBully|followerBully)/],
  ['Killa', /\bKilla\b/, /bossKilla/],
  ['Glukhar', /\bGlukhar\b/, /[Gg]luhar/],
  ['Shturman', /\bShturman\b/, /Kojaniy/],
  ['Sanitar', /\bSanitar\b/, /Sanitar/],
  ['Tagilla', /\bTagilla\b/, /[Tt]agilla/],
  ['Zryachiy', /\bZryachiy\b/, /Zryachiy/],
  ['Kaban', /\bKaban\b/, /Boar/],
  ['Kollontay', /\bKollontay\b/, /Kolontay/],
  ['the Goons', /\bGoons\b(?! Edition)|\bKnight\b|\bBig Pipe\b|\bBirdeye\b/, /Knight|BigPipe|BirdEye/],
  ['Partisan', /\bPartisan\b/, /Partisan/],
  ['Rogues', /\bRogues?\b/, /[Ee]xUsec/],
  ['Raiders', /\bRaiders?\b/, /^PmcBot$/],
  ['cultists', /\b[Cc]ultists?\b/, /sectant/],
  ['Black Division', /\bBlack Division\b/, /BlackDiv|blackDivision/],
  ['the Wedge', /\bWedge\b/, /Wedge/],
];

for (const task of tasks) {
  const quest = name(task);
  if (!task.objectives?.length) report('no-steps', task, null, '', 'the quest has no objectives');
  const seen = new Map();
  const taskKeys = new Set([
    ...(task.neededKeys ?? []).flatMap((needed) => needed.keys ?? []),
    ...(task.objectives ?? []).flatMap((o) => (o.requiredKeys ?? []).flat()),
    ...(task.startRewards?.items ?? []).map((reward) => reward.item),
  ]);

  for (const objective of task.objectives ?? []) {
    const text = textOf(objective);
    const type = objective.type;
    const positions = positionsOf(objective);
    const listed = mapsOf(objective);
    const named = mapsNamed(text);
    const tutorial = listed.delete('ground-zero-tutorial'); // the tutorial's copy of Ground Zero, never named
    if (tutorial) listed.add('ground-zero');

    if (!text || text === objective.description || /^[a-z0-9]+(_[a-zA-Z0-9]+)+$/.test(text)) {
      report('text-missing', task, objective, text, 'no readable text');
    }

    // the first word of a text against the type of the step
    const verbs = [
      [/^(?:Optional: )?(?:Eliminate|Neutralize|Locate and neutralize|Kill)\b/, ['shoot']],
      [/^(?:Optional: )?(?:Stash|Plant|Install|Place|Leave)\b/, ['plantItem', 'plantQuestItem', 'useItem', 'mark']],
      [/^(?:Optional: )?(?:Mark|Locate and mark)\b/, ['mark', 'plantItem', 'useItem']],
      [/^(?:Optional: )?Hand over\b/, ['giveItem', 'giveQuestItem', 'taskStatus']],
      [/^(?:Optional: )?(?:Survive|Use the transit|Use the .*extraction|Extract)\b/, ['extract']],
      [/^(?:Optional: )?(?:Find the items?\b|Find in raid\b|Obtain|Locate and obtain)/, ['findItem', 'findQuestItem', 'sellItem', 'giveItem', 'skill']],
      [/^(?:Optional: )?(?:Sell)\b/, ['sellItem']],
      [/^(?:Optional: )?(?:Modify)\b/, ['buildWeapon']],
    ];
    const verb = verbs.find(([pattern]) => pattern.test(text));
    if (verb && !verb[1].includes(type)) report('type', task, objective, type, `the text reads like ${verb[1][0]}, the step is ${type}`);

    const same = `${type}|${text}|${JSON.stringify(objective.zones?.map((z) => z.position) ?? null)}|${objective.questItem ?? ''}|${JSON.stringify(objective.items ?? null)}`;
    if (seen.has(same)) report('duplicate-step', task, objective, seen.get(same), 'same type, text and place as another step');
    seen.set(same, objective.id);

    // counts
    const amounts = amountsIn(text);
    const count = objective.count ?? objective.value ?? null;
    if (amounts.length && count !== null && !['skill', 'traderLevel'].includes(type) && !amounts.includes(count)) {
      report('count', task, objective, `${amounts.join('/')}!=${count}`, `text says ${amounts.join(', ')}, count is ${count}`);
    }

    // maps
    const excluded = mapsExcluded(text);
    const wronglyIn = [...excluded].filter((map) => listed.has(map));
    if (wronglyIn.length) report('map-excluded-listed', task, objective, [...wronglyIn].sort().join(','), `text excludes ${wronglyIn.join(', ')}; the step lists it`);
    if (named.size) {
      const missing = [...named].filter((map) => !listed.has(map));
      const extra = [...listed].filter((map) => !named.has(map));
      if (missing.length && listed.size) report('map-named-not-listed', task, objective, [...missing].sort().join(','), `text names ${missing.join(', ')}; the step lists ${[...listed].join(', ')}`);
      if (!listed.size && !OUT_OF_RAID.has(type)) report('map-none', task, objective, [...named].sort().join(','), `text names ${[...named].join(', ')}; the step lists no map`);
      if (extra.length && listed.size > named.size && !excluded.size) report('map-listed-not-named', task, objective, [...extra].sort().join(','), `step lists ${extra.join(', ')} which the text does not name (it names ${[...named].join(', ')})`);
    }

    // places against their map
    for (const position of positions) {
      const outside = outsideBounds(position.map, position.x, position.z);
      if (outside > 0) report('outside-map', task, objective, position.map, `${Math.round(outside)} m outside ${position.map} at ${position.x}, ${position.z}`);
    }

    // floor words
    if (positions.length) {
      for (const [pattern, wanted] of floorWords) {
        if (!pattern.test(text)) continue;
        const layered = positions.filter((p) => maps.get(p.map)?.config?.layers?.length);
        if (!layered.length) continue;
        const ok = layered.some((p) => {
          const on = floorsAt(p.map, p.x, p.y, p.z, p.top, p.bottom);
          return wanted.length ? on.some((floor) => wanted.includes(floor)) : on.length === 0;
        });
        if (!ok) {
          const on = [...new Set(layered.flatMap((p) => floorsAt(p.map, p.x, p.y, p.z, p.top, p.bottom)))];
          report('floor', task, objective, on.join(',') || 'ground', `text says ${wanted.join('/') || 'ground floor'}; the place is on ${on.join(', ') || 'the ground floor'} (y ${layered.map((p) => p.y).join(', ')})`);
        }
        break;
      }
    }

    // places of one step far apart (random item spawns are many by design)
    const fixed = positions.filter((p) => !p.spawn);
    if ((objective.count ?? 1) <= 1 && !['shoot', 'extract'].includes(type)) {
      for (const map of new Set(fixed.map((p) => p.map))) {
        const here = fixed.filter((p) => p.map === map);
        const far = Math.max(0, ...here.flatMap((a) => here.map((b) => Math.hypot(a.x - b.x, a.z - b.z))));
        if (far > 60) report('places-far-apart', task, objective, map, `places ${Math.round(far)} m apart on ${map}`);
      }
    }

    // steps that need a place and have none
    if (NEEDS_PLACE.has(type) && positions.length === 0) report('no-place', task, objective, type, `${type} with no place in the data`);

    // items named in the text against the items of the step
    const wantedItems = [...(objective.items ?? []), ...(objective.useAny ?? []), objective.markerItem, objective.item].filter(Boolean);
    if (['findItem', 'giveItem', 'plantItem', 'sellItem', 'useItem', 'mark'].includes(type) && wantedItems.length && wantedItems.length <= 30) {
      const mentioned = (id) => [itemNames[`${id} Name`], itemNames[`${id} ShortName`]].some((w) => w && w.length > 2 && wordPattern(w).test(text));
      const hasFull = wantedItems.some(mentioned);
      // a full name of another item in the text, not contained in a wanted item's name
      const others = allItemIds.filter((id) => {
        const full = itemNames[`${id} Name`];
        return full && itemNames[`${id} ShortName`] && full.length > 5 && !wantedItems.includes(id) && wordPattern(full).test(text)
          && !wantedItems.some((w) => itemName(w).toLowerCase().includes(full.toLowerCase()));
      });
      if (others.length && !others.every((id) => new RegExp(`\\bat \\w+'s ${escape(itemName(id))}`, 'i').test(text))) report('item-other-named', task, objective, [...others].sort().join(','), `text names ${others.map(itemName).join(' / ')}; the step's items are ${wantedItems.slice(0, 4).map(itemName).join(' / ')}`);
      else if (!hasFull && wantedItems.length === 1 && ['plantItem', 'mark', 'useItem'].includes(type)) {
        const words = itemName(wantedItems[0]).split(/[\s()-]+/).filter((w) => w.length > 3);
        if (!words.some((w) => text.toLowerCase().includes(w.toLowerCase()))) {
          report('item-not-named', task, objective, wantedItems[0], `the item is ${itemName(wantedItems[0])}, which the text does not mention`);
        }
      }
    }
    if (/\bfound[ -]in[ -]raid\b|\bFIR\b/i.test(text) && objective.foundInRaid === false && ['findItem', 'giveItem', 'sellItem'].includes(type)) {
      report('found-in-raid', task, objective, 'false', 'text says found in raid, the step does not');
    }

    // kill conditions
    if (type === 'shoot') {
      const distance = text.match(/(?<![A-Za-z\d-])(\d+)\s*(?:\+\s*)?(?:meters?|metres?|m\b(?!-))/i)?.[1];
      const dataDistance = objective.distance?.value ?? 0;
      if (distance && Number(distance) !== dataDistance) report('distance', task, objective, `${distance}!=${dataDistance}`, `text says ${distance} m, the data ${dataDistance ? `${objective.distance.compareMethod} ${dataDistance}` : 'nothing'}`);
      if (!distance && dataDistance && !/distance|range|close|afar|point[- ]blank/i.test(text)) report('distance-unsaid', task, objective, String(dataDistance), `data says ${objective.distance.compareMethod} ${dataDistance} m, the text does not`);
      const hours = text.match(/(\d{1,2}):00\D+?(\d{1,2}):00/);
      const from = objective.timeFromHour ?? 0;
      const until = objective.timeUntilHour ?? 0;
      if (hours && (Number(hours[1]) !== from || Number(hours[2]) !== until)) report('time', task, objective, `${hours[1]}-${hours[2]}!=${from}-${until}`, `text says ${hours[1]}:00 to ${hours[2]}:00, data ${from} to ${until}`);
      if (!hours && (from || until) && !/night|daytime|day time|morning|evening|dark/i.test(text)) report('time-unsaid', task, objective, `${from}-${until}`, `data says ${from}:00 to ${until}:00, the text does not`);
      const head = /\bhead ?shots?\b|\bin the head\b/i.test(text);
      const parts = objective.bodyParts ?? [];
      if (head && !parts.some((p) => /head/i.test(p))) report('body-part', task, objective, 'head', `text says headshots; data parts: ${parts.join(', ') || 'none'}`);
      if (!head && parts.length && new Set(parts).size < 7 && !/leg|arm|thorax|stomach|chest|limb/i.test(text)) report('body-part-unsaid', task, objective, parts.map((p) => p.split('/').pop()).sort().join(','), 'data limits the body part, the text does not say');

      const targets = (objective.targetNames ?? []).map((t) => en[t] ?? t);
      const anyTarget = targets.includes('Any location');
      const wantsPmc = /\bPMC (?:operatives?|targets?)\b|\bPMCs?\b|\bUSEC(?: operatives?)?\b|\bBEAR(?: operatives?)?\b/.test(text);
      const wantsScav = /\bScavs?\b/.test(text);
      const hasPmc = targets.some((t) => /PMC|USEC|BEAR/i.test(t));
      const hasScav = targets.some((t) => /scav|sniper/i.test(t));
      if (!anyTarget && wantsPmc && !hasPmc && !wantsScav) report('target', task, objective, [...targets].sort().join(','), `text says PMC; targets: ${targets.join(', ')}`);
      if (!anyTarget && wantsScav && !hasScav && !wantsPmc) report('target', task, objective, [...targets].sort().join(','), `text says Scav; targets: ${targets.join(', ')}`);
      if (anyTarget && (wantsPmc || wantsScav) && !/any target/i.test(text)) report('target', task, objective, 'any', `text says ${wantsPmc ? 'PMC' : 'Scav'}; the data counts any target`);
      if (/\bany target\b/i.test(text) && !anyTarget) report('target', task, objective, [...targets].sort().join(','), `text says any target; targets: ${targets.join(', ')}`);

      if (/\b(?:Eliminate|[Nn]eutralize|[Kk]ill)\b/.test(text) && !/\bnot? (?:eliminate|neutralize|kill)/i.test(text)) {
        const meant = enemies.filter(([, pattern]) => pattern.test(text.replace(/\(excluding[^)]*\)/gi, ' ')));
        const missing = meant.filter(([, , keys]) => !(objective.targetNames ?? []).some((t) => keys.test(t)));
        if (missing.length && !(/\bor\b/.test(text) && missing.length < meant.length)) {
          report('target-named', task, objective, missing.map(([who]) => who).join(','), `text names ${missing.map(([who]) => who).join(', ')}; targets: ${targets.join(', ') || 'none'}`);
        }
      }

      // weapons named in the text against usingWeapon
      const weapons = (objective.usingWeapon ?? []);
      const namedWeapons = allItemIds.filter((id) => {
        const short = itemNames[`${id} ShortName`];
        const full = itemNames[`${id} Name`];
        return short && short.length >= 3 && /\d|-/.test(short) && / (?:assault rifle|carbine|rifle|pistol|shotgun|submachine gun|machine gun|launcher|revolver|sniper rifle|marksman rifle)$/i.test(full ?? '') && wordPattern(short).test(text);
      });
      for (const id of namedWeapons) {
        const family = shortName(id).toLowerCase();
        const covered = weapons.some((w) => w === id || (shortName(w) ?? '').toLowerCase().startsWith(family) || itemName(w).toLowerCase().includes(family));
        if (!covered) report('weapon', task, objective, id, `text names ${shortName(id)}; usingWeapon: ${weapons.length ? weapons.slice(0, 6).map(shortName).join(', ') : 'nothing'}`);
      }
      if (/\bwhile wearing\b|\bwearing\b/i.test(text) && !(objective.wearing?.length || objective.notWearing?.length)) report('gear', task, objective, '', 'text says wearing; the data lists no gear');
    }

    // extracts
    if (type === 'extract') {
      const key = objective.exitName?.trim();
      if (key) {
        const exitText = en[objective.exitName] ?? key;
        const found = [...listed].some((map) => maps.get(map)?.extracts.some((e) => e.name.trim() === key) || maps.get(map)?.transits.some((t) => t.description === `${key}_DESC`));
        if (!found) report('exit-unknown', task, objective, key, `exit ${exitText} is not among the exits of ${[...listed].join(', ')}`);
        const leads = [...listed].flatMap((map) => maps.get(map)?.transits.filter((t) => t.description === `${key}_DESC`).map((t) => baseOfId.get(t.map)) ?? []);
        if (leads.length) {
          const wanted = mapsIn(clean(text).match(/\bto (?:the )?[A-Z][\w ]*/g)?.join(' ') ?? '');
          if (wanted.size && !leads.some((map) => wanted.has(map))) report('exit-transit-leads-elsewhere', task, objective, key, `text goes to ${[...wanted].join(', ')}; transit ${exitText} leads to ${[...new Set(leads)].join(', ')}`);
        } else if (!text.toLowerCase().includes(exitText.toLowerCase().replace(/ \(.*\)$/, '')) && !(/V-Ex/.test(exitText) && /vehicle extraction/i.test(text))) {
          report('exit-not-named', task, objective, key, `data names exit ${exitText}, the text does not`);
        }
      } else if (/\bthrough\b|\bvia\b|\bexfil\b|\btransit\b|secret exit/i.test(text)) {
        report('exit-missing', task, objective, '', 'text names an exit or transit, the data has none');
      }
    }

    if (type === 'extract' && /\bsurvive/i.test(text) && !(objective.exitStatus ?? []).includes('ExpBonusSurvived')) {
      report('survive-status', task, objective, (objective.exitStatus ?? []).join(','), `text says survive; exit statuses: ${(objective.exitStatus ?? []).join(', ') || 'none'}`);
    }

    // dog tag level, durability, trader and skill levels
    const tagLevel = text.match(/dogtag[^(]*\(Level (\d+) or higher\)/i)?.[1];
    if (tagLevel && Number(tagLevel) !== (objective.dogTagLevel ?? 0)) report('dogtag-level', task, objective, `${tagLevel}!=${objective.dogTagLevel}`, `text says level ${tagLevel}; dogTagLevel ${objective.dogTagLevel}`);
    const durability = text.match(/(\d+)\s*-\s*(\d+)\s*%\s*durability|durability[^\d]*(\d+)\s*-\s*(\d+)/i);
    if (durability) {
      const [low, high] = [Number(durability[1] ?? durability[3]), Number(durability[2] ?? durability[4])];
      if (low !== (objective.minDurability ?? 0) || high !== (objective.maxDurability ?? 100)) report('durability', task, objective, `${low}-${high}`, `text says ${low}-${high} %; data ${objective.minDurability}-${objective.maxDurability}`);
    }
    if (type === 'traderLevel' && amounts.length && !amounts.includes(objective.level)) report('level', task, objective, `${amounts}!=${objective.level}`, `text says ${amounts}; level ${objective.level}`);

    // traders
    if (['giveItem', 'giveQuestItem', 'traderLevel', 'traderStanding', 'dialogue'].includes(type)) {
      const giver = traderName(objective.trader ?? task.trader);
      const others = traderWords.filter((t) => new RegExp(`\\b${t}\\b(?!'s)`).test(text) && t !== giver);
      if (others.length) report('trader', task, objective, others.join(','), `text names ${others.join(', ')}; the step's trader is ${giver}`);
    }

    // keys named in the text, and locked doors
    const namedKeys = keyIds.filter((id) => {
      const full = itemName(id);
      return full.length > 8 && wordPattern(full).test(text);
    });
    for (const id of namedKeys) {
      if (!taskKeys.has(id) && !wantedItems.includes(id)) report('key-named', task, objective, id, `text names ${itemName(id)}, which the quest does not list as a key`);
    }
    if (/\blocked\b/i.test(text) && !(objective.requiredKeys?.length) && !(task.neededKeys ?? []).some((n) => n.keys?.length)) {
      report('key-locked', task, objective, '', 'text says locked; the quest lists no key');
    }
    if (!OUT_OF_RAID.has(type) && type !== 'findItem') {
      const plain = text.toLowerCase().replace(/[’']/g, "'");
      const here = new Set([...listed, ...named]);
      for (const id of keyIds) {
        const place = itemName(id).toLowerCase().replace(/[’']/g, "'").replace(/ (?:marked |access )?(?:key ?card|key)\b.*$/, '');
        const room = place.match(/\broom (\d+)/)?.[1];
        const onMap = [...here].some((map) => maps.get(map)?.locks.some((lock) => lock.key === id));
        const inText = (roomLike.test(place) && place.length > 9 && plain.includes(place)) || (room && new RegExp(`\\broom #?${room}\\b`).test(plain) && onMap);
        if (!inText || taskKeys.has(id) || wantedItems.includes(id)) continue;
        // another key of the quest already opens a room of that name
        if ([...taskKeys].some((key) => itemName(key).toLowerCase().replace(/[’']/g, "'").startsWith(place))) continue;
        report('key-room-named', task, objective, id, `text names ${place}, which ${itemName(id)} opens; the quest lists ${[...taskKeys].map(itemName).join(', ') || 'no key'}`);
      }
    }
    if (positions.length && type !== 'shoot') {
      for (const position of positions) {
        for (const lock of maps.get(position.map)?.locks ?? []) {
          const flat = Math.hypot(lock.position.x - position.x, lock.position.z - position.z);
          if (flat <= 2 && Math.abs(lock.position.y - position.y) <= 1.5 && !taskKeys.has(lock.key)) {
            report('key-door-near', task, objective, lock.key, `${flat.toFixed(1)} m from a door that ${itemName(lock.key)} opens; the quest lists ${[...taskKeys].map(itemName).join(', ') || 'no key'}`);
          }
        }
      }
    }
  }

  // keys of the quest that open nothing on the named map
  for (const needed of task.neededKeys ?? []) {
    const map = baseOfId.get(needed.map);
    for (const key of needed.keys ?? []) {
      if (map && !maps.get(map)?.locks.some((lock) => lock.key === key)) {
        report('key-no-door', task, null, `${map},${key}`, `${itemName(key)} is listed for ${map}, where no lock takes it`);
      }
    }
  }

  // a "find" step and the hand-over of the same items ask for the same amount and condition
  for (const give of (task.objectives ?? []).filter((o) => o.type === 'giveItem' && o.items?.length)) {
    const same = [...give.items].sort().join();
    const finds = (task.objectives ?? []).filter((o) => o.type === 'findItem' && [...(o.items ?? [])].sort().join() === same);
    if (!finds.length) continue;
    const wanted = finds.reduce((sum, o) => sum + (o.count ?? 1), 0);
    const handed = (task.objectives ?? []).filter((o) => o.type === 'giveItem' && [...(o.items ?? [])].sort().join() === same).reduce((sum, o) => sum + (o.count ?? 1), 0);
    if (wanted !== handed) report('find-give-count', task, give, `${wanted}!=${handed}`, `finds ${wanted}, hands over ${handed}`);
    if (finds.some((o) => Boolean(o.foundInRaid) !== Boolean(give.foundInRaid))) report('find-give-fir', task, give, String(give.foundInRaid), 'the find and the hand-over differ on found in raid');
  }

  // fewer marked places than the amount asks for, and keys of a step that open nothing on its maps
  for (const objective of task.objectives ?? []) {
    const fixed = positionsOf(objective).filter((p) => !p.spawn);
    const wanted = objective.count ?? 1;
    if (['visit', 'mark'].includes(objective.type) && wanted > 1 && fixed.length && fixed.length < wanted) {
      report('fewer-places-than-count', task, objective, `${fixed.length}<${wanted}`, `${fixed.length} places for a count of ${wanted}`);
    }
    for (const key of (objective.requiredKeys ?? []).flat()) {
      const places = [...mapsOf(objective)];
      if (places.length && !places.some((map) => maps.get(map)?.locks.some((lock) => lock.key === key))) {
        report('key-no-door', task, objective, key, `${itemName(key)} is listed for this step on ${places.join(', ')}, where no lock takes it`);
      }
    }
  }

  // the quest's own map against its steps
  const own = baseOfId.get(task.map);
  const stepMaps = new Set((task.objectives ?? []).flatMap((o) => (OUT_OF_RAID.has(o.type) ? [] : [...mapsOf(o)])));
  if (own && stepMaps.size && !stepMaps.has(own)) report('quest-map', task, null, own, `the quest is on ${own}; its steps are on ${[...stepMaps].join(', ')}`);

  // requirements
  for (const requirement of task.taskRequirements ?? []) {
    if (!byId.has(requirement.task)) report('requirement-unknown', task, null, requirement.task, 'needs a quest that is not in the data');
  }
  for (const requirement of task.traderRequirements ?? []) {
    if (requirement.trader && !traders[requirement.trader]) report('requirement-unknown', task, null, requirement.trader, 'needs a trader that is not in the data');
  }

  // hand-ins
  const found = new Set((task.objectives ?? []).filter((o) => o.type === 'findQuestItem').map((o) => o.questItem));
  const given = new Set((task.startRewards?.items ?? []).map((r) => r.item));
  for (const objective of task.objectives ?? []) {
    if ((objective.type === 'giveQuestItem' || objective.type === 'plantQuestItem') && !found.has(objective.questItem) && !given.has(objective.questItem)) {
      const elsewhere = tasks.filter((t) => t.objectives?.some((o) => o.type === 'findQuestItem' && o.questItem === objective.questItem));
      const finding = report('hand-in-never-found', task, objective, objective.questItem, `${itemName(objective.questItem)} is not found by any step of this quest${elsewhere.length ? `; found in ${elsewhere.map(name).join(', ')}, not a quest that comes before` : ' or any other'}`);
      finding.task = task.id;
      finding.elsewhere = elsewhere.map((t) => t.id);
    }
  }
  for (const objective of task.objectives ?? []) {
    if (objective.type === 'findQuestItem' && !(task.objectives ?? []).some((o) => ['giveQuestItem', 'plantQuestItem'].includes(o.type) && o.questItem === objective.questItem)) {
      const elsewhere = tasks.filter((t) => t.id !== task.id && t.objectives?.some((o) => ['giveQuestItem', 'plantQuestItem'].includes(o.type) && o.questItem === objective.questItem));
      if (!elsewhere.length) report('found-never-handed', task, objective, objective.questItem, `${itemName(objective.questItem)} is picked up but no step hands it in`);
    }
  }

  // faction
  const factionText = (task.objectives ?? []).map(textOf).join(' ');
  if (task.factionName !== 'Any') {
    const other = task.factionName === 'BEAR' ? 'USEC' : 'BEAR';
    if (new RegExp(`\\b${task.factionName}\\b`).test(factionText) && !new RegExp(`\\b${other}\\b`).test(factionText)) {
      report('faction', task, null, task.factionName, `a ${task.factionName} quest whose steps name ${task.factionName}`);
    }
  }
}

// items carried over from another quest: that quest has to come first
{
  const before = (id, seen = new Set()) => {
    for (const requirement of byId.get(id)?.taskRequirements ?? []) {
      if (byId.has(requirement.task) && !seen.has(requirement.task)) {
        seen.add(requirement.task);
        before(requirement.task, seen);
      }
    }
    return seen;
  };
  for (const finding of findings.filter((f) => f.kind === 'hand-in-never-found' && f.elsewhere?.length)) {
    const earlier = before(finding.task);
    if (finding.elsewhere.some((id) => earlier.has(id))) finding.drop = true;
  }
}

// requirement loops
{
  const state = new Map();
  const stack = [];
  const walk = (id) => {
    if (state.get(id) === 2) return;
    if (state.get(id) === 1) {
      const loop = stack.slice(stack.indexOf(id));
      report('requirement-loop', byId.get(id), null, loop.sort().join(','), `needs itself through ${loop.map((q) => name(byId.get(q))).join(' -> ')}`);
      return;
    }
    state.set(id, 1);
    stack.push(id);
    for (const requirement of byId.get(id)?.taskRequirements ?? []) {
      if (byId.has(requirement.task) && (requirement.status ?? ['complete']).some((s) => s !== 'failed')) walk(requirement.task);
    }
    stack.pop();
    state.set(id, 2);
  };
  for (const task of tasks) walk(task.id);
}

// quests that need both sides of a branch
{
  const excluded = (task) => (task.failConditions ?? []).filter((c) => c.type === 'taskStatus' && c.status?.includes('complete') && c.task !== task.id).map((c) => c.task);
  const needsComplete = new Map();
  const closure = (id, path = new Set()) => {
    if (needsComplete.has(id)) return needsComplete.get(id);
    if (path.has(id)) return new Set();
    path.add(id);
    const all = new Set();
    for (const requirement of byId.get(id)?.taskRequirements ?? []) {
      const statuses = requirement.status ?? ['complete'];
      if (statuses.length === 1 && statuses[0] === 'complete' && byId.has(requirement.task)) {
        all.add(requirement.task);
        for (const deeper of closure(requirement.task, path)) all.add(deeper);
      }
    }
    path.delete(id);
    needsComplete.set(id, all);
    return all;
  };
  for (const task of tasks) {
    const all = closure(task.id);
    for (const earlier of all) {
      for (const other of excluded(byId.get(earlier))) {
        if (all.has(other) && earlier < other) report('requirement-impossible', task, null, `${earlier},${other}`, `needs both ${name(byId.get(earlier))} and ${name(byId.get(other))}, which fail each other`);
      }
    }
    for (const requirement of task.taskRequirements ?? []) {
      const earlier = byId.get(requirement.task);
      if (earlier && earlier.factionName !== 'Any' && task.factionName !== 'Any' && earlier.factionName !== task.factionName) {
        report('requirement-faction', task, null, requirement.task, `${task.factionName} quest needs the ${earlier.factionName} quest ${name(earlier)}`);
      }
    }
  }
}

// the same quest in other game modes
const modeNames = ['regular', 'pvp-season'];
for (const mode of modeNames) {
  const other = optional(`tasks_${mode}.json`, modesDir);
  const otherEn = optional(`tasks_en_${mode}.json`, modesDir)?.data;
  if (!other || !otherEn) {
    console.log(`(no ${mode} task list in ${modesDir}: not compared)`);
    continue;
  }
  for (const task of tasks) {
    const twin = other.data.tasks[task.id];
    if (!twin) continue;
    const ids = (t) => new Set((t.objectives ?? []).map((o) => o.id));
    const mine = ids(task);
    const theirs = ids(twin);
    const gone = [...mine].filter((id) => !theirs.has(id));
    const added = [...theirs].filter((id) => !mine.has(id));
    if (gone.length || added.length) {
      const words = (t, list) => list.map((id) => (t === twin ? otherEn : en)[t.objectives.find((o) => o.id === id).description]).join(' / ');
      report('mode-steps', task, null, `${mode}:${gone.join(',')}+${added.join(',')}`, `only here: ${words(task, gone) || '-'}; only in ${mode}: ${words(twin, added) || '-'}`);
    }
    for (const objective of task.objectives ?? []) {
      const them = (twin.objectives ?? []).find((o) => o.id === objective.id);
      if (!them) continue;
      const diffs = [];
      const set = (list) => [...(list ?? [])].map((x) => JSON.stringify(x)).sort().join();
      if (objective.type !== them.type) diffs.push(`type ${them.type}`);
      if ((objective.count ?? null) !== (them.count ?? null)) diffs.push(`count ${them.count} (here ${objective.count})`);
      for (const field of ['items', 'maps', 'requiredKeys', 'useAny', 'targetNames', 'usingWeapon', 'bodyParts']) {
        if (set(objective[field]) !== set(them[field])) diffs.push(field);
      }
      for (const field of ['questItem', 'markerItem', 'item', 'exitName', 'foundInRaid', 'optional', 'timeFromHour', 'timeUntilHour']) {
        if ((objective[field] ?? null) !== (them[field] ?? null)) diffs.push(`${field} ${them[field]} (here ${objective[field]})`);
      }
      if ((objective.distance?.value ?? 0) !== (them.distance?.value ?? 0)) diffs.push(`distance ${them.distance?.value} (here ${objective.distance?.value})`);
      const spots = (o) => positionsOf(o).map((p) => `${p.map}:${Math.round(p.x / 3)}:${Math.round(p.y / 3)}:${Math.round(p.z / 3)}`);
      const a = new Set(spots(objective));
      const b = new Set(spots(them));
      if (a.size !== b.size || [...a].some((p) => !b.has(p))) diffs.push(`places (${b.size} there, ${a.size} here)`);
      const theirText = otherEn[them.description] ?? '';
      if (theirText !== textOf(objective)) diffs.push(`text "${theirText}"`);
      if (diffs.length) report('mode-differs', task, objective, `${mode}:${diffs.join(';').slice(0, 120)}`, `${mode}: ${diffs.join('; ')}`);
    }
  }
}

// quests that are probably no longer in the game: a part of a series whose earlier parts are gone from the data, and
// the quests the app takes to be gone (src/TarkovApp.Data/removed-quests.json)
{
  const removedFile = path.join(here, '..', 'src', 'TarkovApp.Data', 'removed-quests.json');
  const removed = existsSync(removedFile) ? JSON.parse(readFileSync(removedFile, 'utf8')).quests : {};
  const titles = tasks.map(name);
  for (const task of tasks) {
    const part = /^(.+?) - Part (\d+)/.exec(name(task));
    const gone = [];
    for (let n = 1; part && n < Number(part[2]); n++) {
      const earlier = new RegExp(`^${escape(part[1])} - Part ${n}(?!\\d)`);
      if (!titles.some((title) => earlier.test(title))) gone.push(n);
    }
    const listed = task.id in removed;
    if (!listed && !gone.length) continue;
    const why = [listed && 'removed-quests.json lists it as gone', gone.length && `part ${gone.join(', ')} of the series is not in the data`];
    report('maybe-removed', task, null, `${listed ? 'wiki' : ''}:${gone.join(',')}`, why.filter(Boolean).join('; '));
  }
}

// counters of finished quests that src/TarkovApp.Data/quest-counters.json does not have: after a patch, their loyalty
// level has to be looked up. The other modes' lists are looked through as well, when they are there.
{
  const countersFile = path.join(here, '..', 'src', 'TarkovApp.Data', 'quest-counters.json');
  const known = new Set(existsSync(countersFile) ? JSON.parse(readFileSync(countersFile, 'utf8')).counters.map((c) => c.id) : []);
  const lists = [tasks, ...modeNames.map((mode) => Object.values(optional(`tasks_${mode}.json`, modesDir)?.data.tasks ?? {}))];
  const unknown = new Map(); // counter id -> the quests that count with it
  for (const task of lists.flat()) {
    for (const requirement of task.otherRequirements ?? []) {
      if (!['globalVariable', 'questPool'].includes(requirement.type) || known.has(requirement.variableId)) continue;
      if (!unknown.has(requirement.variableId)) unknown.set(requirement.variableId, new Map());
      unknown.get(requirement.variableId).set(task.id, task);
    }
  }
  for (const [id, users] of unknown) {
    const quests = [...users.values()];
    report('counter-unknown', quests[0], null, id, `quest-counters.json has no counter ${id} (${traderName(quests[0].trader)}); counted by ${quests.map(name).join(', ')}`);
  }
}

// ---- output ----------------------------------------------------------------------------------------------------

const judgedFile = path.join(here, 'check-quests.judged.json');
const judged = existsSync(judgedFile) ? JSON.parse(readFileSync(judgedFile, 'utf8')) : {};
const unique = [...new Map(findings.filter((f) => !f.drop).map((f) => [f.key, f])).values()];
const kinds = new Map();
for (const finding of unique) {
  if (!kinds.has(finding.kind)) kinds.set(finding.kind, []);
  kinds.get(finding.kind).push(finding);
}
let total = 0;
let byHand = 0;
const verdicts = {};
for (const [kind, list] of [...kinds].sort()) {
  if (onlyKind && kind !== onlyKind) continue;
  const shown = onlyNew ? list.filter((f) => !judged[f.key]) : list;
  total += list.length;
  for (const finding of list) {
    const judgement = judged[finding.key];
    if (judgement) {
      byHand++;
      verdicts[judgement[0]] = (verdicts[judgement[0]] ?? 0) + 1;
    }
  }
  if (!shown.length) continue;
  console.log(`\n== ${kind} (${list.length})`);
  for (const f of shown) {
    const judgement = judged[f.key];
    console.log(`- ${f.quest}${f.text ? ` | ${f.text}` : ''}\n    ${f.detail}\n    key ${f.key}${judgement ? `\n    judged: ${judgement.join(' - ')}` : ''}`);
  }
}
console.log(`\n${tasks.length} quests, ${tasks.reduce((n, t) => n + (t.objectives?.length ?? 0), 0)} steps, ${total} findings; ${byHand} judged by hand: ${Object.entries(verdicts).map(([k, v]) => `${k} ${v}`).join(', ') || 'none'}`);
