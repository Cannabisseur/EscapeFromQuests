// The mock's answers for the items screen, from mock/items.json (tools/make-mock-items.mjs). A simple
// sum: what the app counts when quests exclude each other is not imitated, only shown.

export function createItemMethods({ load, scenario, statusOf, objectiveOf, taint, changed }) {
  let pending = null;
  const data = () => (pending ??= load('items.json').catch(error => { pending = null; throw error; }));
  const named = item => ({ ...item, name: taint(item.name) });

  const stationRow = station => ({
    id: station.id,
    name: taint(station.name),
    imageUrl: station.imageUrl,
    level: station.level,
    minLevel: station.minLevel,
    maxLevel: station.maxLevel,
  });

  async function needed(scope) {
    const file = await data();
    const empty = scenario === 'empty';
    const lists = { items: new Map(), intoRaid: new Map(), keys: new Map(), currency: new Map() };
    const choices = [];
    const add = (list, item, source) => {
      if (!lists[list].has(item.id)) lists[list].set(item.id, { item, sources: [] });
      const { sources } = lists[list].get(item.id);
      const same = sources.find(s => s.kind === source.kind && s.id === source.id && s.name === source.name && s.foundInRaid === source.foundInRaid);
      if (!same) sources.push(source);
      else if (list !== 'keys') same.count += source.count;
    };

    for (const quest of empty ? [] : file.quests) {
      const status = statusOf(quest.id) ?? quest.status;
      if (scope === 'active' ? status !== 'active' : status === 'complete' || status === 'failed') continue;
      const source = (count, foundInRaid) => ({ kind: 'quest', id: quest.id, name: taint(quest.name), count, foundInRaid, notNeededIf: quest.notNeededIf });
      const left = (objectiveId, count) => {
        const objective = objectiveOf(quest.id, objectiveId);
        return objective?.done ? 0 : Math.max(0, count - (objective?.count ?? 0));
      };
      for (const entry of quest.entries) {
        const count = left(entry.objectiveId, entry.count);
        if (count > 0) add(entry.list, entry.item, source(count, entry.foundInRaid));
      }
      for (const choice of quest.choices) {
        const count = left(choice.objectiveId, choice.count);
        if (count <= 0) continue;
        choices.push({
          list: choice.list, text: taint(choice.text), count, foundInRaid: choice.foundInRaid,
          items: choice.items.map(named), source: source(count, choice.foundInRaid),
        });
      }
    }

    for (const station of empty ? [] : file.stations) {
      const next = station.levels.filter(level => level.level > station.level);
      for (const level of scope === 'all' ? next : next.slice(0, 1)) {
        for (const required of level.items) {
          add(required.money ? 'currency' : 'items', required.item, {
            kind: 'hideout', id: station.id, name: `${taint(station.name)} level ${level.level}`,
            count: required.count, foundInRaid: !required.money && required.foundInRaid, notNeededIf: [],
          });
        }
      }
    }

    const rows = list => [...lists[list].values()]
      .map(({ item, sources }) => {
        const total = of => of.reduce((sum, s) => sum + s.count, 0);
        const need = list === 'keys' ? 1 : total(sources);
        const needFir = list === 'keys' ? 0 : total(sources.filter(s => s.foundInRaid));
        const owned = file.owned[item.id] ?? { have: 0, haveFir: 0 };
        return { item: { ...named(item), count: need, foundInRaid: needFir > 0 }, need, needFir, have: owned.have, haveFir: owned.haveFir, sources };
      })
      .sort((a, b) => a.item.name.localeCompare(b.item.name));

    return {
      items: rows('items'),
      choices,
      intoRaid: rows('intoRaid'),
      keys: rows('keys'),
      currency: rows('currency'),
      faction: file.faction,
    };
  }

  return {
    'items.needed': ({ scope }) => needed(scope),
    'items.setHave': async ({ id, have, haveFir }) => {
      const file = await data();
      file.owned[id] = { have, haveFir };
      changed();
      const all = await needed('all');
      const row = [...all.items, ...all.intoRaid, ...all.keys, ...all.currency].find(r => r.item.id === id);
      if (!row) throw new Error('There is no such item.');
      return row;
    },
    'hideout.list': async () => (scenario === 'empty' ? [] : (await data()).stations.map(stationRow)),
    'hideout.set': async ({ id, level }) => {
      const file = await data();
      const station = file.stations.find(s => s.id === id);
      if (!station || level < station.minLevel || level > station.maxLevel) throw new Error('That station has no such level.');
      station.level = level;
      changed();
      return file.stations.map(stationRow);
    },
  };
}
