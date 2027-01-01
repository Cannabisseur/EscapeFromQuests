// The items part of the mock data: what each quest of the mock hands in or uses, the hideout's item
// requirements, and invented owned counts. Run by make-mock.mjs; the answers are put together in
// wwwroot/js/mock-items.js. The counting itself is the app's (TarkovApp.Data), not repeated here in full.
import { readFileSync } from 'node:fs';
import path from 'node:path';

const MONEY = new Set(['5449016a4bdc2d6f028b456f', '5696686a4bdc2da3298b456a', '569668774bdc2da2298b4568']);
// Invented: what a character some way into the game might have built.
const BUILT = { stash: 2, lavatory: 1, medstation: 2, workbench: 2, generator: 2, vents: 1, heating: 1, 'water-collector': 1, 'nutrition-unit': 1, security: 1, 'intelligence-center': 1 };

const pretty = slug => slug.split('-').map((word, i) => (i ? word : word[0].toUpperCase() + word.slice(1))).join(' ');

export function buildItemsMock({ dataDir, tasks, state, item, tr, faction }) {
  const hideout = JSON.parse(readFileSync(path.join(dataDir, 'hideout.json'), 'utf8')).data;
  const plain = id => {
    const { count, foundInRaid, ...rest } = item(id);
    return rest;
  };

  const byName = new Map(tasks.map(task => [task.id, tr(task.name)]));
  const quests = [];
  for (const task of tasks) {
    const entries = [];
    const choices = [];
    for (const objective of task.objectives) {
      for (const group of objective.requiredKeys ?? []) {
        if (group.length === 1) entries.push({ objectiveId: objective.id, list: 'keys', item: plain(group[0]), count: 1, foundInRaid: false });
        else choices.push({ objectiveId: objective.id, list: 'keys', text: tr(objective.description), count: 1, foundInRaid: false, items: group.map(id => item(id)) });
      }
      const ids = objective.type === 'giveItem' || objective.type === 'plantItem' ? objective.items
        : objective.type === 'mark' ? [objective.markerItem] : objective.type === 'useItem' ? objective.useAny : null;
      if (!ids?.length || objective.optional) continue;
      const list = objective.type === 'giveItem' ? 'items' : 'intoRaid';
      const count = objective.count ?? 1;
      const foundInRaid = Boolean(objective.foundInRaid);
      if (ids.length === 1) {
        entries.push({ objectiveId: objective.id, list: list === 'items' && MONEY.has(ids[0]) ? 'currency' : list, item: plain(ids[0]), count, foundInRaid });
      } else {
        choices.push({ objectiveId: objective.id, list, text: tr(objective.description), count, foundInRaid, items: ids.map(id => item(id, count, foundInRaid)) });
      }
    }
    if (!entries.length && !choices.length) continue;
    const notNeededIf = (task.failConditions ?? [])
      .filter(f => f.type === 'taskStatus' && f.task !== task.id && byName.has(f.task))
      .map(f => ({ id: f.task, name: byName.get(f.task) }));
    quests.push({ id: task.id, name: tr(task.name), status: state.get(task.id).status, notNeededIf, entries, choices });
  }

  const stations = Object.values(hideout)
    .map(station => ({
      id: station.id,
      name: pretty(station.normalizedName),
      imageUrl: station.imageLink ?? null,
      minLevel: station.normalizedName === 'stash' ? 1 : 0,
      level: BUILT[station.normalizedName] ?? (station.normalizedName === 'stash' ? 1 : 0),
      maxLevel: Math.max(...station.levels.map(level => level.level)),
      levels: station.levels.map(level => ({
        level: level.level,
        items: level.itemRequirements.map(r => ({
          item: plain(r.item), count: r.count, money: MONEY.has(r.item), foundInRaid: r.attributes?.foundInRaid === true,
        })),
      })),
    }))
    .sort((a, b) => a.name.localeCompare(b.name));

  // Owned counts for every third item, so that the screen shows covered, partly covered and missing ones.
  const owned = {};
  let index = 0;
  const seen = new Set();
  for (const quest of quests.filter(q => q.status === 'active')) {
    for (const entry of quest.entries) {
      if (seen.has(entry.item.id)) continue;
      seen.add(entry.item.id);
      index += 1;
      if (index % 3 === 0) owned[entry.item.id] = { have: 0, haveFir: entry.count };
      else if (index % 5 === 0) owned[entry.item.id] = { have: 1, haveFir: 0 };
    }
  }

  return { faction, quests, stations, owned };
}
