// What decides whether a step of the mock data counts, and how its quests fail: conditions, weapon builds and
// fail lines in the shape the app sends. The app composes them in C# (ConditionBuilder and FailBuilder in
// TarkovApp.Data); the wording here is close to it, without all its rules.

const NOUNS = {
  'Body armor': 'armor vests', Headgear: 'helmets', Headwear: 'hats', Facecovers: 'face covers', Eyewear: 'glasses',
  Throwables: 'grenades', 'Tactical rigs': 'rigs', 'Armored rigs': 'armored rigs', Headsets: 'headsets',
  'Special purpose sights': 'night vision or thermal sights', 'Flashhiders & brakes': 'muzzle devices',
};
const ENDINGS = {
  ExpBonusSurvived: 'Survived', ExpBonusRunner: 'Run Through', 'marathon Name': 'a transit',
  ExpBonusKilled: 'Killed', ExpBonusMissingInAction: 'Missing in action', ExpBonusLeft: 'left the raid',
};
const RENAMED = { Silencer: 'Suppressor', 'Comb. tact. device': 'Combined tactical device' };
const SPECS = {
  durability: 'Durability', ergonomics: 'Ergonomics', recoil: 'Total recoil', weight: 'Weight (kg)',
  distance: 'Sighting range (m)', magazineCapacity: 'Magazine size', velocity: 'Muzzle velocity (m/s)',
  accuracy: 'Accuracy (MOA)', width: 'Width (cells)', height: 'Height (cells)',
};

export const join = (words, last) => (words.length < 2 ? words.join('') : `${words.slice(0, -1).join(', ')} ${last} ${words.at(-1)}`);
const says = (text, words) => new RegExp(
  `(?<![\\p{L}\\p{N}])${words.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?![\\p{L}\\p{N}])`, 'iu').test(text);

/**
 * `itemsData` is the items download, which the names of the groups come from, or null. `item(id)` is the
 * mock's Item and `exitName(key)` the name of an extract or transit as the map shows it.
 */
export function createMockConditions({ tr, itemsEn, itemsData, item, exitName }) {
  const groupOf = id => {
    const first = itemsData?.items?.[id]?.handbookCategories?.[0];
    return first ? itemsEn[first] ?? null : null;
  };
  const listed = ids => [...new Map(ids.filter(Boolean).map(id => [item(id).name, item(id)])).values()];
  const named = (list, fallback) => {
    const nouns = [...new Set(list.map(entry => groupOf(entry.id)).filter(Boolean).map(group => NOUNS[group] ?? group.toLowerCase()))];
    return nouns.length && nouns.length <= 3 ? join(nouns, 'or') : fallback;
  };
  const oneOf = (kind, lead, ids, fallback) => {
    const list = listed(ids);
    return {
      kind,
      text: list.length === 1 ? `${lead}: ${list[0].name}` : `${lead}: one of ${list.length} ${named(list, fallback)}`,
      items: list,
    };
  };
  const plain = (kind, text) => ({ kind, text, items: [] });

  function conditionsOf(objective) {
    const text = tr(objective.description);
    const out = [];
    const saidAll = list => list.every(entry => says(text, entry.shortName) || says(text, entry.name));

    const weapons = listed(objective.usingWeapon ?? []);
    if (weapons.length && !saidAll(weapons)) out.push(oneOf('weapon', 'Weapon', objective.usingWeapon, 'weapons'));

    const mods = (objective.usingWeaponMods ?? []).filter(group => group.length);
    if (mods.length) {
      if (mods.every(group => group.length === 1)) out.push(oneOf('mods', 'Weapon part', mods.flat(), 'parts'));
      else {
        for (const group of mods.slice(0, 3)) {
          const list = listed(group);
          out.push({ kind: 'mods', text: `Weapon parts, all of them: ${join(list.map(entry => entry.shortName), 'and')}`, items: list });
        }
      }
    }

    const wearing = (objective.wearing ?? []).map(outfit => outfit.map(entry => entry.id)).filter(outfit => outfit.length);
    if (wearing.length) {
      if (wearing.every(outfit => outfit.length === 1)) out.push(oneOf('wear', 'Wear', wearing.flat(), 'things'));
      else {
        wearing.slice(0, 3).forEach((outfit, index) => out.push({
          kind: 'wear',
          text: wearing.length === 1 ? 'Wear: all of these' : `Wear, outfit ${index + 1} of ${wearing.length}: all of these`,
          items: listed(outfit),
        }));
      }
    }

    const banned = listed((objective.notWearing ?? []).map(entry => entry.id));
    if (banned.length) {
      out.push({
        kind: 'notWear',
        text: banned.length === 1 ? `Do not wear: ${banned[0].name}` : `Do not wear: any of ${banned.length} ${named(banned, 'pieces of gear')}`,
        items: banned,
      });
    }

    const { distance } = objective;
    if (distance?.value > 0 && !new RegExp(`\\b${distance.value}\\s*(?:m\\b|meter|metre)`, 'i').test(text)) {
      out.push(plain('distance', `Distance: ${distance.value} m ${distance.compareMethod === '<=' ? 'or closer' : 'or more'}`));
    }

    const hours = [objective.timeFromHour, objective.timeUntilHour];
    if (hours.every(hour => Number.isInteger(hour)) && (hours[0] || hours[1]) && !hours.every(hour => says(text, `${String(hour).padStart(2, '0')}:00`) || says(text, `${hour}:00`))) {
      out.push(plain('time', `Time: ${hours.map(hour => `${String(hour).padStart(2, '0')}:00`).join(' to ')} by the raid's clock`));
    }

    if (objective.type === 'shoot') {
      const parts = (objective.bodyParts ?? []).map(key => tr(key).toLowerCase().replace(/^(?:left|right) /, ''));
      const distinct = [...new Set(parts)].map(part => (part === 'arm' ? 'arms' : part === 'leg' ? 'legs' : part));
      if (parts.length && parts.length < 7 && !distinct.every(part => says(text, part))) {
        out.push(plain('bodyPart', `Hit: ${join(distinct, 'or')}`));
      }
      if (objective.shotType === 'hit') out.push(plain('bodyPart', 'A hit is enough, it need not kill'));
    }

    for (const [effect, who] of [[objective.playerHealthEffect ?? objective.healthEffect, 'You need'], [objective.enemyHealthEffect, 'The enemy needs']]) {
      for (const key of effect?.effects ?? []) {
        const name = tr(key);
        if (!says(text, name)) out.push(plain('effect', `${who} the ${name} effect`));
      }
    }

    if (objective.type === 'extract') {
      const statuses = objective.exitStatus ?? [];
      const words = Object.keys(ENDINGS).filter(key => statuses.includes(key)).map(key => ENDINGS[key]);
      const counted = !words.length || (words.join() === 'a transit' && /transit/i.test(text)) ? null
        : words.join() === 'Survived' ? 'Survived only, not Run Through' : join(words, 'or');
      const exit = objective.exitName ? exitName(objective.exitName) : null;
      if (exit) out.push(plain('exit', counted ? `Exit: ${exit} (${counted})` : `Exit: ${exit}`));
      else if (counted) out.push(plain('exit', `Exit status: ${counted}`));
    }

    if (objective.dogTagLevel > 0 && !says(text, `level ${objective.dogTagLevel}`)) {
      out.push(plain('dogTag', `Dog tags of level ${objective.dogTagLevel} or higher`));
    }

    const [min, max] = [Number(objective.minDurability ?? 0), Number(objective.maxDurability ?? 100)];
    if (min > 0 || max < 100) out.push(plain('durability', max < 100 ? `Durability: ${min} to ${max}` : `Durability: ${min} or more`));
    return out;
  }

  function buildOf(objective) {
    if (objective.type !== 'buildWeapon' || !objective.item) return null;
    const attributes = objective.buildAttributes ?? {};
    return {
      weapon: item(objective.item),
      needs: listed(objective.containsAll ?? []),
      needsAnyOf: (objective.containsCategory ?? []).map(id => {
        const name = itemsEn[`${id} Name`] ?? 'part';
        return RENAMED[name] ?? name;
      }),
      specs: Object.entries(SPECS).flatMap(([key, name]) => {
        const spec = attributes[key];
        const idle = !spec || (spec.compareMethod === '>=' && spec.value === 0) || (key === 'durability' && spec.compareMethod === '<=' && spec.value >= 100);
        return idle ? [] : [{ name, compare: spec.compareMethod, value: spec.value }];
      }),
    };
  }

  return { conditionsOf, buildOf };
}

/** How the mock's quests fail and which ones finishing a quest fails. `mobName(key)` names a target. */
export function createMockOutcomes({ tasks, tr, itemsEn, mobName, traderName, exitName }) {
  const byId = new Map(tasks.map(task => [task.id, task]));
  const quoted = ids => ids.map(id => `"${tr(byId.get(id).name)}"`);
  const excludedBy = task => [...new Set((task.failConditions ?? [])
    .filter(f => f.type === 'taskStatus' && f.task !== task.id && f.status?.includes('complete') && byId.has(f.task))
    .map(f => f.task))];

  function lineOf(condition, task) {
    const names = ids => join((ids ?? []).map(id => itemsEn[`${id} Name`] ?? 'item'), 'or');
    switch (condition.type) {
      case 'taskStatus': case 'extract': return null;
      case 'shoot': return `${condition.shotType === 'hit' ? 'Hitting' : 'Killing'} ${join((condition.targetNames ?? []).map(mobName), 'or') || 'anyone'}`;
      case 'traderStanding': return `Your ${traderName(condition.trader)} standing falling to ${condition.value ?? 0} or lower`;
      case 'useItem': return (condition.useAny?.length ?? 0) > 5 ? `Using one of ${condition.useAny.length} items` : `Using ${names(condition.useAny)}`;
      case 'plantItem': return `Placing the ${names(condition.items)} in the wrong place`;
      case 'visit': {
        const said = task.objectives.map(o => tr(o.description)).find(text => text.startsWith('Failure Condition:'));
        return said ? said.slice('Failure Condition:'.length).trim() : 'Something the app cannot read yet';
      }
      default: return 'Something the app cannot read yet';
    }
  }

  function failsOf(task) {
    const lines = [];
    const excluded = excludedBy(task);
    const mutual = excluded.filter(other => excludedBy(byId.get(other)).includes(task.id));
    if (mutual.length) lines.push(`Only one of ${join(['this quest', ...quoted(mutual)], 'and')} can be finished`);
    const oneWay = excluded.filter(other => !mutual.includes(other));
    if (oneWay.length) lines.push(`Finishing ${join(quoted(oneWay), 'or')} fails it`);
    const exits = (task.failConditions ?? []).filter(f => f.type === 'extract');
    if (exits.some(f => f.exitName)) lines.push(`Extracting through ${join(exits.filter(f => f.exitName).map(f => exitName(f.exitName)), 'or')}`);
    if (exits.some(f => !f.exitName)) lines.push('Dying, going missing in action or leaving the raid');
    lines.push(...(task.failConditions ?? []).map(condition => lineOf(condition, task)).filter(Boolean));
    return [...new Set(lines)];
  }

  function closesOf(task) {
    const excluded = excludedBy(task);
    return tasks.filter(other => excludedBy(other).includes(task.id) && !excluded.includes(other.id))
      .map(other => tr(other.name)).sort((a, b) => a.localeCompare(b));
  }

  return { failsOf, closesOf };
}
