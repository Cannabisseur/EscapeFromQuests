// Stands in for the app when the interface runs in a plain browser: the same methods and events as
// docs/CONTRACT.md, answered from the invented data in wwwroot/mock. Never used inside the app.
//
// Address bar switches for looking at states (for example ?state=offline&raid=customs):
//   state=empty | loading | error | offline | appfail     slow=1     hostile=1     raid=<map>  side=scav
//   tasks=pending | applied | offer   (what Tasks screenshots bring)
import { createMockGuide } from './mock-guide.js';
import { createItemMethods } from './mock-items.js';
import { createMockOperational } from './mock-operational.js';
import { createMockStats } from './mock-stats.js';
import { createMockStory } from './mock-story.js';
import { createMockWiki } from './mock-wiki.js';
import { floorsOf } from './projection.js';

const HOSTILE = '<img src=x onerror="document.title=\'pwned\'"><script>document.title=\'pwned\'</script>';

const fetchJson = async name => {
  const response = await fetch(new URL(`../mock/${name}`, import.meta.url), { cache: 'no-store' });
  if (!response.ok) {
    throw new Error(`No mock data (mock/${name}). Build it with: node src/TarkovApp.Ui/tools/make-mock.mjs`);
  }
  return response.json();
};

export function createMockTransport({ load = fetchJson, params = new URLSearchParams(), now = () => Date.now() } = {}) {
  const scenario = params.get('state');
  const hostile = params.has('hostile');
  const listeners = new Map();
  const emit = (event, data) => {
    for (const listener of listeners.get(event) ?? []) listener(data === undefined ? undefined : structuredClone(data));
  };
  const later = (event, data) => setTimeout(() => {
    emit(event, data);
    if (event === 'quests.changed') emit('items.changed'); // as the app does
  }, 0);

  let ready = null;
  let appState;
  let suggestions;
  let mapIndex;
  const rows = new Map();
  const originals = new Map();
  const offered = new Map(); // the likely names of the rows that wait for one
  const maps = new Map();
  let details;
  let tips = [];
  let extras = [];
  const pinIdsByObjective = new Map();

  const taint = value => (hostile ? `${value} ${HOSTILE}` : value);
  const story = createMockStory({
    load, scenario, taint,
    mode: () => appState.mode,
    changed: () => later('story.changed', null),
  });

  async function init() {
    const [app, quests, allDetails, index, allTips, extraQuests] = await Promise.all(
      ['app.json', 'quests.json', 'quest-details.json', 'maps.json', 'tips.json', 'extra.json'].map(load));
    tips = allTips.tips;
    extras = extraQuests.quests;
    await story.init();
    appState = app.appState;
    suggestions = app.suggestions;
    details = allDetails;
    mapIndex = index.maps;
    for (const row of quests.rows) {
      rows.set(row.id, row);
      originals.set(row.id, { status: row.status, source: row.source, since: row.since });
      if (row.likelyNames.length) offered.set(row.id, row.likelyNames);
    }
    for (const entry of mapIndex) {
      const file = await load(`map-${entry.map}.json`);
      maps.set(entry.map, file);
      const note = (objectiveId, pinId) => {
        if (!objectiveId) return;
        if (!pinIdsByObjective.has(objectiveId)) pinIdsByObjective.set(objectiveId, []);
        pinIdsByObjective.get(objectiveId).push(pinId);
      };
      file.objectivePins.forEach(pin => note(pin.objectiveId, pin.id));
      file.exitLinks.forEach(link => note(link.objectiveId, link.pinId));
      [...file.bossPins, ...file.keyPins].forEach(({ pin, uses }) => uses.forEach(use => note(use.objectiveId, pin.id)));
    }
    if (scenario === 'offline') {
      appState.warnings = ['Could not reach json.tarkov.dev. Showing the data from 29 December.'];
      appState.dataUpdated = '2026-12-29T21:40:00+01:00';
    }
    if (hostile) appState.warnings.push(taint('Warning text'));
  }
  const whenReady = () => (ready ??= init().catch(error => { ready = null; throw error; }));

  const isOpen = (questId, objectiveId) => {
    const row = rows.get(questId);
    if (!row || row.status !== 'active') return false;
    const objective = details[questId]?.objectives.find(o => o.id === objectiveId);
    return objective ? !objective.done : false;
  };

  const rowOf = id => {
    const row = rows.get(id);
    if (!row) throw new Error('Unknown quest.');
    const objectives = details[id]?.objectives.filter(o => !o.optional) ?? [];
    const pinCount = row.status === 'active'
      ? (details[id]?.objectives ?? []).filter(o => !o.done).reduce((n, o) => n + (pinIdsByObjective.get(o.id)?.length ?? 0), 0)
      : 0;
    return {
      ...structuredClone(row),
      name: row.name && hostile ? taint(row.name) : row.name,
      trader: { ...row.trader, name: taint(row.trader.name) },
      objectivesDone: objectives.filter(o => o.done).length,
      objectivesTotal: objectives.length,
      pinCount,
    };
  };

  const detailOf = id => {
    const row = rowOf(id);
    const detail = structuredClone(details[id]);
    return {
      ...row,
      description: detail.description === null ? (hostile ? HOSTILE : null) : taint(detail.description),
      imageUrl: detail.imageUrl,
      wikiUrl: hostile ? 'javascript:alert(1)' : detail.wikiUrl ?? guides.pageFor(rows.get(id)),
      objectives: detail.objectives.map(o => ({
        ...o,
        text: taint(o.text),
        pinIds: row.status === 'active' && !o.done ? [...(pinIdsByObjective.get(o.id) ?? [])] : [],
      })),
      requirements: detail.requirements.map(r => ({
        ...r,
        text: taint(r.text),
        met: r.kind === 'quest' && rows.has(r.questId)
          ? rows.get(r.questId).status === 'complete'
          : r.met,
      })),
      requiredKeys: detail.requiredKeys,
      startItems: detail.startItems,
      rewards: detail.rewards,
      unlocks: detail.unlocks.map(quest => ({ ...quest, name: taint(quest.name) })),
      fails: detail.fails.map(taint),
      closes: detail.closes.map(taint),
      restartable: detail.restartable,
      otherMode: detail.otherMode,
    };
  };

  const mapDetailOf = name => {
    const file = maps.get(name);
    if (!file) throw new Error(`No data for the map "${name}".`);
    const empty = scenario === 'empty';
    const objectivePins = empty ? [] : file.objectivePins.filter(p => isOpen(p.questId, p.objectiveId));
    // Exits, boss areas and locked doors are shared: they name the quests that need them now.
    const needed = uses => (empty ? [] : uses.filter(use => (use.objectiveId
      ? isOpen(use.questId, use.objectiveId)
      : rows.get(use.questId)?.status === 'active')));
    const claim = (pin, uses) => {
      if (!uses.length) return null;
      const [first] = uses;
      const names = [...new Set(uses.map(use => rows.get(use.questId).name))];
      return {
        ...pin,
        questId: first.questId,
        objectiveId: uses.find(use => use.questId === first.questId && use.objectiveId)?.objectiveId ?? null,
        objectiveType: uses.find(use => use.questId === first.questId && use.objectiveId)?.objectiveType ?? null,
        subtitle: [pin.subtitle, `For ${names.join(', ')}`].filter(Boolean).join(' · '),
      };
    };
    const staticPins = file.staticPins.map(pin => claim(pin, needed(file.exitLinks.filter(link => link.pinId === pin.id))) ?? pin);
    const helpPins = [...file.bossPins, ...file.keyPins].map(({ pin, uses }) => claim(pin, needed(uses))).filter(Boolean);
    const pins = [...staticPins, ...helpPins, ...objectivePins, ...story.pinsOn(name)].map(p => ({ ...p, title: taint(p.title) }));
    const projection = { ...file.projection };
    if (scenario === 'offline' && projection.url) projection.url = 'https://assets.tarkov.dev/maps/offline-test/{z}/{x}/{y}';
    return structuredClone({
      map: file.map,
      name: file.name,
      projection,
      floors: file.floors,
      labels: file.labels ?? [],
      pins,
      unplaced: empty ? [] : file.unplacedCandidates
        .filter(u => isOpen(u.questId, u.objectiveId))
        .map(u => ({ ...u, text: taint(u.text) })),
    });
  };

  // A made up screenshot read of the first open quests.
  const screenRead = state => {
    const open = [...rows.values()].filter(r => r.status === 'active' && r.known).slice(0, 3);
    const unnamed = [...rows.values()].filter(r => r.status === 'active' && !r.known);
    const read = {
      id: 'mock-read',
      takenAt: new Date(now() - 5 * 60_000).toISOString(),
      state,
      rows: open.map((row, index) => ({
        questId: row.id,
        name: taint(row.name),
        percent: [40, 0, 80][index] ?? 0,
        objectives: (index ? [] : details[row.id]?.objectives.slice(0, 3) ?? [])
          .map((o, n) => ({ objectiveId: o.id, text: taint(o.text), done: n === 0 })),
        nameFor: [],
      })),
      skipped: [{ text: 'The Punisher - Part 4', reason: 'Only part of it was on screen.' }],
    };
    if (unnamed.length) {
      read.rows.push({
        questId: null,
        name: 'Honest Review',
        percent: 80,
        objectives: [],
        nameFor: unnamed.map(r => ({ id: r.id, trader: r.trader.name, since: r.since })),
      });
    }
    return read;
  };
  let reads = null;
  let offer = params.get('tasks') === 'offer' ? { count: 12, days: 14 } : null;
  const screenReads = () => (reads ??= ['pending', 'applied'].includes(params.get('tasks')) ? [screenRead(params.get('tasks'))] : []);
  const readOf = id => {
    const read = screenReads().find(r => r.id === id);
    if (!read) throw new Error('There is no such screenshot reading.');
    return read;
  };

  const dismissed = new Set();
  const methods = {
    'taskscreen.pending': () => structuredClone(screenReads().filter(r => r.state === 'pending')),
    'taskscreen.recent': () => structuredClone(screenReads().filter(r => r.state === 'applied')),
    'taskscreen.apply': ({ id }) => {
      readOf(id).state = 'applied';
      later('quests.changed');
      return structuredClone(readOf(id));
    },
    'taskscreen.discard': ({ id }) => {
      readOf(id).state = 'discarded';
      later('quests.changed');
      return null;
    },
    'taskscreen.existing': () => structuredClone(offer),
    'taskscreen.readExisting': ({ read }) => {
      const count = read ? offer?.count ?? 0 : 0;
      offer = null;
      return { count };
    },
    'app.about': () => ({
      name: 'Mock app',
      description: 'The interface outside the app, with invented data.',
      disclaimer: 'Unofficial fan project. Not affiliated with or endorsed by Battlestate Games.',
      version: '0.0.0-dev',
    }),
    // ?state=update: a new version waits to be installed
    'update.state': () => {
      const waiting = scenario === 'update' || hostile;
      return {
        version: '0.0.0-dev',
        state: waiting ? 'ready' : 'off',
        newVersion: waiting ? '1.0.1' : null,
        notes: waiting ? taint('## 1.0.1\n- Invented notes.') : null,
        progress: null,
        checkedAt: waiting ? new Date(now()).toISOString() : null,
        message: null,
      };
    },
    'update.check': () => methods['update.state'](),
    'update.install': () => {
      throw new Error('There is no app here to restart.');
    },
    'app.state': () => {
      if (scenario === 'appfail') throw new Error('The app could not read its settings.');
      return structuredClone(appState);
    },
    'settings.pickFolder': ({ key }) => {
      if (!['gameFolder', 'screenshotFolder'].includes(key)) throw new Error('Only a folder setting can be picked.');
      return key === 'gameFolder' ? 'D:\\Games\\Escape from Tarkov' : 'D:\\Pictures\\Tarkov screenshots';
    },
    'settings.set': ({ key, value }) => {
      if (!['mode', 'readLogs', 'readScreenshots', 'readTaskScreens', 'autoUpdate', 'blockWikiAds', 'gameFolder', 'screenshotFolder'].includes(key)) {
        throw new Error('Unknown setting.');
      }
      if (key === 'mode' && !['pve', 'regular'].includes(value)) throw new Error('Unknown mode.');
      appState[key] = value;
      later('state.changed', appState);
      if (key === 'mode' || key === 'readLogs') later('quests.changed');
      return structuredClone(appState);
    },
    'quests.list': () => {
      // The mock character is PvE only, so PvP shows the empty state.
      if (scenario === 'empty' || appState.mode === 'regular') return [];
      return [...rows.keys()].map(rowOf);
    },
    'quests.get': ({ id }) => detailOf(id),
    'quests.override': ({ id, status }) => {
      const row = rows.get(id);
      if (!row) throw new Error('Unknown quest.');
      if (status === null) Object.assign(row, originals.get(id));
      // a quest that is probably gone is never available, not even by hand
      else Object.assign(row, { status: row.removed && status === 'available' ? 'locked' : status, source: 'manual', since: new Date(now()).toISOString() });
      later('quests.changed');
      return rowOf(id);
    },
    'objectives.set': ({ questId, objectiveId, done, count }) => {
      const objective = details[questId]?.objectives.find(o => o.id === objectiveId);
      if (!objective) throw new Error('Unknown objective.');
      if (objective.target) {
        objective.count = Math.max(0, Math.min(objective.target, count ?? (done ? objective.target : 0)));
        objective.done = Boolean(done) || objective.count >= objective.target;
        if (objective.done) objective.count = objective.target;
      } else {
        objective.done = Boolean(done);
      }
      objective.doneSource = 'manual'; // a change by hand wins over a screenshot
      later('quests.changed');
      return detailOf(questId);
    },
    'quests.name': ({ id, name }) => {
      const row = rows.get(id);
      if (!row || row.known) throw new Error('Only unknown quests can be named.');
      row.name = String(name).trim();
      // a name of the app's list of missing quests brings that quest's guide
      const extra = guides.extraOf(row);
      // without a name of the player's, a quest known by its id keeps the list's
      if (!row.name && extra?.id === row.id) row.name = extra.name;
      row.fromGuides = Boolean(extra);
      row.maps = extra ? [...new Map(extra.steps.flatMap(step => step.maps).map(map => [map.map, map])).values()] : [];
      row.likelyNames = row.name ? [] : offered.get(id) ?? [];
      later('quests.changed');
      return rowOf(id);
    },
    'quests.suggestions': () => (scenario === 'empty' ? [] : suggestions
      .filter(s => !dismissed.has(s.id) && rows.get(s.id)?.status === 'active' && rows.get(s.id).source !== 'manual')
      .map(s => ({ ...s, reason: taint(s.reason) }))),
    'quests.dismissSuggestion': ({ id }) => {
      if (!rows.has(id)) throw new Error('There is no such quest.');
      dismissed.add(id);
      return methods['quests.suggestions']();
    },
    'maps.list': () => mapIndex.map(entry => {
      const detail = mapDetailOf(entry.map);
      const objectives = new Set([
        ...detail.pins.filter(p => p.objectiveId).map(p => p.objectiveId),
        ...detail.unplaced.filter(u => !u.anyMap).map(u => u.objectiveId),
      ]);
      return { map: entry.map, name: entry.name, drawable: entry.drawable, activeObjectives: objectives.size, pinCount: detail.pins.filter(p => p.questId).length };
    }),
    'maps.get': ({ map }) => mapDetailOf(map),
    ...story.methods,
    ...createMockStats({ scenario, params, taint, mode: () => appState.mode, maps: () => mapIndex, emit, now }),
    ...createMockOperational({ scenario, taint, mode: () => appState.mode, rows: () => rows.values(), now }),
    ...createItemMethods({
      load, scenario, taint,
      statusOf: id => rows.get(id)?.status,
      objectiveOf: (questId, objectiveId) => details[questId]?.objectives.find(o => o.id === objectiveId),
      changed: () => later('items.changed'),
    }),
  };

  const pageOf = id => details[id]?.wikiUrl ?? null;
  Object.assign(methods, createMockWiki({
    emit,
    params,
    questsAt: url => Object.keys(details).filter(id => pageOf(id) === url),
    linkedPage: url => Object.keys(details).filter(id => pageOf(id) === url)
      .flatMap(id => details[id].unlocks).map(quest => pageOf(quest.id)).find(Boolean) ?? null,
  }));

  const guides = createMockGuide({
    quest: id => rows.get(id), quests: () => rows.values(), detail: id => details[id], maps, taint, later,
    tips: () => tips, extras: () => extras, now,
  });
  Object.assign(methods, guides.methods);
  const mapsGet = methods['maps.get'];
  methods['maps.get'] = args => guides.withSpots(mapsGet(args));
  const questsGet = methods['quests.get'];
  methods['quests.get'] = ({ id }) => {
    const now = guides.resolve(id);
    return now.extra ? guides.unseenDetail(now.extra) : guides.withSpotIds(questsGet({ id: now.id }));
  };
  // the quests player guides name that are not in the logs: none in the states without any quest
  methods['quests.notSeen'] = () => (scenario === 'empty' || appState.mode === 'regular'
    ? { quests: [], replaced: [] } : guides.notSeen());
  const objectivesSet = methods['objectives.set'];
  methods['objectives.set'] = args => {
    if (!/^(screen|guide):/.test(String(args.objectiveId))) return objectivesSet(args);
    guides.tickRead(args);
    return questsGet({ id: args.questId });
  };

  const HANGS = new Set(['quests.list', 'maps.get', 'items.needed', 'story.list', 'operational.get', 'guide.get', 'stats.get']);
  const request = async (method, args = {}) => {
    await whenReady();
    if (scenario === 'loading' && HANGS.has(method)) return new Promise(() => {});
    if (params.has('slow')) await new Promise(resolve => setTimeout(resolve, 1500));
    if (scenario === 'error' && HANGS.has(method)) throw new Error('The app could not read the quest database.');
    const handler = methods[method];
    if (!handler) throw new Error(`Unknown method ${method}.`);
    return handler(structuredClone(args));
  };

  // A pretend raid: you walk past the dorms (or around the map's first floor), one "screenshot"
  // every few seconds.
  async function startRaid(map) {
    await whenReady();
    const file = maps.get(map);
    if (!file) return;
    appState.raid = { map, side: params.get('side') === 'scav' ? 'scav' : 'pmc', startedAt: new Date(now() - 12 * 60_000).toISOString(), online: true };
    emit('raid.changed', appState.raid);
    const path = map === 'customs'
      ? [[244, 118, 1], [215, 135, 1], [196, 152, 1], [182, 180, 1], [181, 205, 1], [202, 150, 3.5]]
      : routeThroughPins(file);
    let step = 0;
    const move = () => {
      const [x, z, y] = path[step % path.length];
      const [nx, nz] = path[(step + 1) % path.length];
      const yaw = (Math.atan2(nx - x, nz - z) * 180) / Math.PI;
      const position = { map, x, y, z, yaw: (yaw + 360) % 360, takenAt: new Date(now()).toISOString() };
      if (floorsOf(position, file.floors).length) emit('position.changed', position);
      if (step === 1) {
        const offer = guides.offerFor(position);
        if (offer.steps.length) emit('spot.offer', offer);
      }
      step += 1;
    };
    move();
    if (typeof window !== 'undefined') setInterval(move, 6000);
  }
  function routeThroughPins(file) {
    const spots = file.staticPins.filter(p => p.kind === 'extract').slice(0, 5).map(p => [p.x, p.z, p.y]);
    return spots.length > 1 ? spots : [[0, 0, 0], [10, 10, 0]];
  }
  if (params.get('raid')) setTimeout(() => startRaid(params.get('raid')), 600);

  return {
    kind: 'mock',
    request,
    on(event, listener) {
      if (!listeners.has(event)) listeners.set(event, new Set());
      listeners.get(event).add(listener);
      return () => listeners.get(event).delete(listener);
    },
  };
}
