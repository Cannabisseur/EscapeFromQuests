// What to take along to the map that is open: things to plant, to mark places with and to use there.
// The app lists the steps (maps.bring); here they are added up by item, without the quests you hide.

const VERBS = { plantItem: 'Plant', plantQuestItem: 'Plant', mark: 'Mark a spot', useItem: 'Use' };
const SHOWN = 3;
const sum = (items, of) => items.reduce((total, item) => total + of(item), 0);

/** The name of a row: the item, or the first few of those that will do. */
function nameOf(items) {
  if (items.length === 1) return items[0].name;
  const some = items.slice(0, SHOWN).map(item => item.name).join(', ');
  return `Any of: ${some}${items.length > SHOWN ? ` and ${items.length - SHOWN} more` : ''}`;
}

/**
 * The rows of the list, by name, with quest items last:
 * { key, items, name, count, countFir, questItem, findOn, owned, enough, uses: the steps }.
 * `owned` is what you entered under Items, 0 when nothing; the app cannot see the stash.
 */
export function bringRows({ lines, owned }, shown) {
  const groups = new Map();
  for (const line of lines.filter(shown)) {
    // the same item for several quests is one row, and so is the same choice of items
    const key = line.items.length
      ? `${line.questItem ? 'quest:' : ''}${line.items.map(item => item.id).sort().join(' ')}`
      : `step:${line.objectiveId}`;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(line);
  }
  return [...groups].map(([key, uses]) => {
    const [first] = uses;
    const count = sum(uses, use => use.count);
    const countFir = sum(uses.filter(use => use.foundInRaid), use => use.count);
    const mine = first.items.map(item => owned[item.id]).filter(Boolean);
    const haveFir = sum(mine, of => of.haveFir);
    const have = sum(mine, of => of.have) + haveFir;
    return {
      key,
      items: first.items,
      name: first.items.length ? nameOf(first.items) : first.text,
      count,
      countFir,
      questItem: first.questItem,
      findOn: uses.find(use => use.findOn)?.findOn ?? null,
      owned: have,
      enough: have >= count && haveFir >= countFir,
      uses,
    };
  }).sort((a, b) => a.questItem - b.questItem || a.name.localeCompare(b.name));
}

/** What is said under the name: what it is for, then what to know about it. */
export function bringNotes(row, { questName, mapName, map }) {
  // one line for a quest, however many of its steps want the item
  const wanted = new Map();
  for (const use of row.uses) {
    const what = [VERBS[use.type] ?? 'Use', questName(use.questId) ?? use.questName];
    const [, before] = wanted.get(what.join()) ?? [what, 0];
    wanted.set(what.join(), [what, before + use.count]);
  }
  const notes = [...wanted.values()].map(([[verb, quest], count]) => `${verb}${wanted.size > 1 && count > 1 ? ` (${count})` : ''}: ${quest}`);
  if (row.uses.every(use => use.anyMap)) notes.push('Counts on any map');
  if (row.countFir) notes.push(row.countFir < row.count ? `${row.countFir} must be found in raid` : 'Must be found in raid');
  if (row.questItem) {
    const where = row.findOn?.filter(Boolean) ?? [];
    notes.push(!row.findOn ? 'Quest item'
      : !where.length ? 'Quest item: find it first'
        : where.includes(map) ? 'Quest item: find it first, on this map'
          : `Quest item: find it first, on ${where.map(mapName).join(' or ')}`);
  } else if (row.owned) {
    notes.push(row.enough ? `You have ${row.owned}` : `You have ${row.owned}, which is not enough`);
  }
  return notes;
}
