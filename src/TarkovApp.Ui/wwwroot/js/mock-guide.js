// The guide.* and spot.* methods for a plain browser, made from the same invented data as the rest.
// The app builds its guides in C# (GuideBuilder); this only has to give the interface the same shapes.
import { floorsOf } from './projection.js';

const BROUGHT = new Set(['plantItem', 'mark', 'useItem']); // carried into a raid
const PLACES = new Set(['visit', 'plantItem', 'plantQuestItem', 'mark', 'findQuestItem', 'useItem']);

// what stands for a picture: a flat card with a word on it
const drawing = label => `data:image/svg+xml,${encodeURIComponent(
  `<svg xmlns="http://www.w3.org/2000/svg" width="320" height="180"><rect width="320" height="180" fill="#23333a"/>`
  + `<text x="160" y="97" fill="#b6c1c7" font-family="sans-serif" font-size="24" text-anchor="middle">${label}</text></svg>`)}`;

/**
 * `quest(id)` is the row and `quests()` all of them, `detail(id)` what quests.get is made from, `maps` the
 * map files by name, `later(event, data)` raises an event after the answer.
 */
export function createMockGuide({ quest, quests, detail, maps, taint, later, tips = () => [], now = () => Date.now() }) {
  const saved = []; // { id, questId, objectiveId, map, x, y, z }
  let spotId = 0;
  const notes = new Map(); // "quest:step" -> text
  const kept = []; // { id, place: "quest:step", url, takenAt }
  let pictureId = 0;
  const placeOf = (questId, objectiveId) => `${questId}:${objectiveId ?? ''}`;
  const noteOf = (questId, objectiveId) => notes.get(placeOf(questId, objectiveId)) ?? null;
  const picturesOf = (questId, objectiveId) => kept.filter(p => p.place === placeOf(questId, objectiveId))
    .map(({ id, url, takenAt }) => ({ id, url, takenAt }));
  const tipsOf = (questId, objectiveId = null) => tips()
    .filter(tip => tip.quest === questId && (tip.objective ?? null) === objectiveId)
    .map(tip => ({ text: taint(tip.text), checked: tip.checked }));

  const floorName = (file, point) => (file.floors.length > 1
    ? file.floors.find(floor => floor.id === floorsOf(point, file.floors)[0])?.name ?? null
    : null);

  const dataSpots = objectiveId => [...maps.values()].flatMap(file => [
    ...file.objectivePins.filter(pin => pin.objectiveId === objectiveId),
    ...file.exitLinks.filter(link => link.objectiveId === objectiveId)
      .map(link => file.staticPins.find(pin => pin.id === link.pinId)).filter(Boolean),
  ].map(pin => ({ id: null, map: file.map, x: pin.x, y: pin.y, z: pin.z, floor: floorName(file, pin), mine: false })));

  const readDone = new Set(); // steps read from a screenshot that were ticked since

  // As if a Tasks screenshot had shown the opened quest: two lines for one the data does not know.
  function screenSteps(row) {
    if (row.status !== 'active') return [];
    return ['Find the invented ledger in the office', 'Stash an invented marker at the gate'].map((text, index) => {
      const objectiveId = `screen:${row.id}:${index}`;
      return {
        objectiveId, type: 'other', text: taint(text), optional: false, done: readDone.has(objectiveId), count: null,
        target: null, foundInRaid: false, maps: [], spots: savedSpots(objectiveId), bring: [], keys: [], tips: [],
        note: noteOf(row.id, objectiveId), pictures: picturesOf(row.id, objectiveId), items: [], anyItem: false,
        keyGroups: [], conditions: [], build: null, source: 'screenshot', confirmed: null,
      };
    });
  }

  const savedSpots = objectiveId => saved.filter(spot => spot.objectiveId === objectiveId).map(spot => ({
    id: spot.id, map: spot.map, x: spot.x, y: spot.y, z: spot.z, floor: floorName(maps.get(spot.map), spot), mine: true,
  }));

  // the locked doors of the maps say which step a key is for
  const keysOf = (objectiveId, keys) => {
    const names = new Set([...maps.values()].flatMap(file => file.keyPins
      .filter(({ uses }) => uses.some(use => use.objectiveId === objectiveId))
      .map(({ pin }) => pin.title)));
    return keys.filter(key => names.has(key.name));
  };

  function stepOf(questId, objective, keys, fromGuides) {
    const own = keysOf(objective.id, keys);
    const carried = BROUGHT.has(objective.type);
    return {
      objectiveId: objective.id,
      type: objective.type,
      text: taint(objective.text),
      optional: objective.optional,
      done: objective.done,
      count: objective.count,
      target: objective.target,
      foundInRaid: objective.foundInRaid,
      maps: objective.maps.map(map => ({ map, name: maps.get(map)?.name ?? map })),
      spots: [...dataSpots(objective.id), ...savedSpots(objective.id)],
      bring: carried ? objective.items : [],
      keys: own,
      tips: tipsOf(questId, objective.id),
      note: noteOf(questId, objective.id),
      pictures: picturesOf(questId, objective.id),
      items: carried ? [] : objective.items,
      anyItem: objective.anyItem,
      keyGroups: own.map(key => [key]),
      conditions: objective.conditions ?? [],
      build: objective.build ?? null,
      source: fromGuides ? 'guides' : 'data',
      confirmed: fromGuides ? true : null,
    };
  }

  function missing(steps) {
    if (!steps.length) return 'The data lists no steps for this quest.';
    const places = steps.filter(step => PLACES.has(step.type));
    const unmarked = places.filter(step => !step.spots.length).length;
    if (!unmarked) return null;
    if (places.length === 1) return 'The data does not mark where the place is.';
    return unmarked === places.length ? `The data marks none of the ${places.length} places.`
      : `The data does not mark ${unmarked} of the ${places.length} places.`;
  }

  // The order GuideBuilder puts a quest's steps in: one map at a time, leaving a map last on it, and what
  // spends an item after what gets it.
  function ordered(objectives, startItems) {
    const mapOf = objective => {
      if (['giveItem', 'giveQuestItem'].includes(objective.type)) return null;
      if (objective.maps.length) return objective.maps.length === 1 ? objective.maps[0] : null;
      if (objective.type !== 'visit') return null;
      const named = [...maps].filter(([, file]) => new RegExp(
        `\\b(?:on|in) ${file.name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?!\\w)`, 'i').test(objective.text));
      return named.length === 1 ? named[0][0] : null;
    };
    const list = [...objectives];
    const slots = list.map((objective, i) => ({ objective, map: mapOf(objective), i })).filter(slot => slot.map);
    const first = [...new Set(slots.map(slot => slot.map))];
    slots.toSorted((a, b) => first.indexOf(a.map) - first.indexOf(b.map)
      || (a.objective.type === 'extract') - (b.objective.type === 'extract') || a.i - b.i)
      .forEach((slot, k) => { list[slots[k].i] = slot.objective; });

    const given = new Set((startItems ?? []).map(item => item.id));
    for (let i = 0; i < list.length; i++) {
      const step = list[i];
      if (!['giveItem', 'giveQuestItem', 'plantItem', 'plantQuestItem'].includes(step.type)) continue;
      const wanted = new Set(step.items.map(item => item.id));
      const gets = other => ['findItem', 'findQuestItem'].includes(other.type) && other.items.some(item => wanted.has(item.id));
      if ([...wanted].some(id => given.has(id)) || list.slice(0, i).some(gets)) continue;
      const later = list.findIndex((other, k) => k > i && gets(other));
      if (later < 0) continue;
      list.splice(i, 1);
      list.splice(later, 0, step);
      i--;
    }
    return list;
  }

  function guideOf(id) {
    const row = quest(id);
    if (!row) throw new Error('There is no such quest.');
    const data = detail(id);
    const steps = row.known
      ? ordered(data?.objectives ?? [], data?.startItems).map(objective => stepOf(id, objective, data.requiredKeys, row.fromGuides))
      : screenSteps(row);
    const over = row.eventOver ? 'Its event is over.'
      : row.eventEndUnknown && row.status !== 'complete' ? 'This is an event quest, and the event may be over. If the game no longer shows it, mark it as failed.' : null;
    const said = row.known
      ? [over, row.fromGuides ? 'tarkov.dev does not list this quest: its steps are in our own words, from player guides and public quest lists.' : null, missing(steps)]
      : [over, steps.length ? 'tarkov.dev does not list this quest: these steps were read from your Tasks screenshot, without places or items.'
        : row.oldName ? 'tarkov.dev does not list this quest, so there are no steps for it.'
          : 'tarkov.dev does not list this quest. Open it on the game\'s Tasks screen and take a screenshot, and its objectives show here.'];
    const open = steps.filter(step => !step.done && !step.optional);
    const one = lists => lists.filter(items => items.length === 1).map(items => items[0]);
    const any = (lists, list) => lists.filter(items => items.length > 1).map(items => ({ list, items }));
    const bring = open.filter(step => BROUGHT.has(step.type)).map(step => step.bring);
    const handIn = open.filter(step => step.type === 'giveItem').map(step => step.items);
    return {
      fails: (data?.fails ?? []).map(taint),
      closes: (data?.closes ?? []).map(taint),
      unlock: (data?.unlock ?? []).map(taint),
      restartable: data?.restartable ?? false,
      otherMode: data?.otherMode ?? null,
      removed: Boolean(row.removed),
      questId: id,
      steps,
      bring: one(bring),
      keys: data && open.length ? data.requiredKeys : [],
      handIn: one(handIn),
      note: noteOf(id, null),
      pictures: picturesOf(id, null),
      missing: said.filter(Boolean).join(' ') || null,
      given: data?.startItems ?? [],
      choices: [...any(bring, 'bring'), ...any(handIn, 'handIn')],
      tips: tipsOf(id),
    };
  }

  const wikiPage = name => `https://escapefromtarkov.fandom.com/wiki/${encodeURIComponent(name.replaceAll(' ', '_'))}`;

  // notes and pictures are kept on the player's quests alone
  const mustHave = questId => {
    if (!quest(questId)) throw new Error('There is no such quest.');
  };

  // Invented screenshots: a few steps away from the step's first place, or from the map's first exit.
  function screenshots({ questId = null, objectiveId = null } = {}) {
    const step = questId ? guideOf(questId).steps.find(s => s.objectiveId === objectiveId) : null;
    const map = step?.maps[0]?.map ?? step?.spots[0]?.map ?? 'customs';
    const file = maps.get(map);
    if (!file) return [];
    const base = step?.spots[0] ?? file.staticPins.find(pin => pin.kind === 'extract') ?? { x: 0, y: 0, z: 0 };
    return [2, 14, 47].map((minutes, index) => {
      const at = { x: base.x + 4 * (index + 1), y: base.y, z: base.z - 3 * index };
      return {
        id: `mockshot-${map}-${index}`, takenAt: new Date(now() - minutes * 60_000).toISOString(), map, ...at,
        floor: floorName(file, at), url: drawing(`screenshot ${index + 1}`),
      };
    });
  }

  function changed(questId) {
    later('guide.changed', { questId });
    later('quests.changed');
  }

  const stepIn = (questId, objectiveId) => {
    const step = guideOf(questId).steps.find(s => s.objectiveId === objectiveId);
    if (!step) throw new Error('The quest has no such step.');
    return step;
  };

  let offered = null; // the screenshot the last offer spoke of

  const methods = {
    'guide.get': ({ id }) => structuredClone(guideOf(id)),
    'guide.screenshots': args => screenshots(args),
    // one screenshot for each of the first spots of the map, looking at it from 9 m
    'maps.shots': ({ map }) => (maps.get(map)?.objectivePins ?? []).slice(0, 5).map((pin, index) => ({
      url: drawing(`screenshot ${index + 1}`), x: pin.x, y: pin.y, z: pin.z - 9, yaw: 0, takenAt: new Date(now() - index * 60_000).toISOString(),
    })),
    'spot.save': ({ questId, objectiveId, screenshot }) => {
      stepIn(questId, objectiveId);
      const shot = offered?.id === screenshot ? offered : screenshots({ questId, objectiveId }).find(s => s.id === screenshot);
      if (!shot) throw new Error('That screenshot is not there any more.');
      saved.push({ id: `mockspot${++spotId}`, questId, objectiveId, map: shot.map, x: shot.x, y: shot.y, z: shot.z });
      changed(questId);
      return structuredClone(guideOf(questId));
    },
    'guide.setNote': ({ questId, objectiveId = null, text }) => {
      mustHave(questId);
      if (objectiveId !== null) stepIn(questId, objectiveId);
      const clean = String(text).trim();
      if (clean.length > 2000) throw new Error('A note can be 2000 characters at most.');
      if (clean) notes.set(placeOf(questId, objectiveId), clean);
      else notes.delete(placeOf(questId, objectiveId));
      later('guide.changed', { questId });
      return structuredClone(guideOf(questId));
    },
    'guide.addPicture': ({ questId, objectiveId = null, screenshot = null }) => {
      mustHave(questId);
      if (objectiveId !== null) stepIn(questId, objectiveId);
      const shot = screenshot === null ? null : screenshots().find(s => s.id === screenshot);
      if (screenshot !== null && !shot) throw new Error('That screenshot is not there any more.');
      kept.push({
        id: `mockpicture${++pictureId}`, place: placeOf(questId, objectiveId), url: shot?.url ?? drawing('a file of yours'),
        takenAt: shot?.takenAt ?? null,
      });
      later('guide.changed', { questId });
      return structuredClone(guideOf(questId));
    },
    'guide.removePicture': ({ id }) => {
      const index = kept.findIndex(p => p.id === id);
      if (index < 0) throw new Error('There is no such picture.');
      const [picture] = kept.splice(index, 1);
      const questId = picture.place.split(':')[0];
      later('guide.changed', { questId });
      return structuredClone(guideOf(questId));
    },
    'spot.remove': ({ id }) => {
      const index = saved.findIndex(spot => spot.id === id);
      if (index < 0) throw new Error('There is no such spot.');
      const [spot] = saved.splice(index, 1);
      changed(spot.questId);
      return structuredClone(guideOf(spot.questId));
    },
  };

  /** objectives.set for a step read from a screenshot. */
  function tickRead({ questId, objectiveId, done }) {
    stepIn(questId, objectiveId);
    if (done) readDone.add(objectiveId);
    else readDone.delete(objectiveId);
    changed(questId);
  }

  /** quests.get with the saved spots among an objective's pins. */
  function withSpotIds(answer) {
    if (quest(answer.id)?.status !== 'active') return answer;
    const ids = objectiveId => saved.filter(spot => spot.objectiveId === objectiveId).map(spot => `spot:${spot.id}`);
    return { ...answer, objectives: answer.objectives.map(o => (o.done ? o : { ...o, pinIds: [...o.pinIds, ...ids(o.id)] })) };
  }

  /** maps.get with the saved spots of open steps as pins. */
  function withSpots(mapDetail) {
    const pins = saved.filter(spot => spot.map === mapDetail.map).flatMap(spot => {
      const objective = detail(spot.questId)?.objectives.find(o => o.id === spot.objectiveId);
      if (!objective || objective.done || quest(spot.questId)?.status !== 'active') return [];
      return [{
        id: `spot:${spot.id}`, kind: 'objective', x: spot.x, y: spot.y, z: spot.z, top: null, bottom: null,
        outline: null, title: quest(spot.questId).name, subtitle: objective.text, questId: spot.questId,
        objectiveId: spot.objectiveId, objectiveType: objective.type, faction: null, mine: true,
      }];
    });
    if (!pins.length) return mapDetail;
    const placed = new Set(pins.map(pin => pin.objectiveId));
    return { ...mapDetail, pins: [...mapDetail.pins, ...pins], unplaced: mapDetail.unplaced.filter(u => !placed.has(u.objectiveId)) };
  }

  /** The spot.offer a screenshot at this position would raise. */
  function offerFor(position) {
    const steps = [...quests()].filter(row => row.status === 'active').flatMap(row => guideOf(row.id).steps
      .filter(step => !step.done && PLACES.has(step.type) && step.maps.some(m => m.map === position.map))
      .map(step => ({
        questId: row.id, questName: row.name, objectiveId: step.objectiveId, text: step.text,
        hasSpot: step.spots.some(spot => spot.map === position.map),
      })))
      .sort((a, b) => a.hasSpot - b.hasSpot)
      .slice(0, 30);
    offered = { id: 'mockshot-offered', map: position.map, x: position.x, y: position.y, z: position.z };
    return {
      screenshot: offered.id, map: position.map, x: position.x, y: position.y, z: position.z,
      takenAt: position.takenAt, steps,
    };
  }

  // an old quest had a page of its name, as the app takes it
  const pageFor = row => (row?.oldName ? wikiPage(row.name) : null);

  return { methods, withSpots, withSpotIds, offerFor, tickRead, pageFor, ordered };
}
