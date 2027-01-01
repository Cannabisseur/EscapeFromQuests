// The mock's answers for the STATS screen: an invented character, its imports and raids. Nothing here comes
// from a real profile. In the address bar: stats=none, stats=one or stats=two for a shorter history, and
// stats=old for numbers from some weeks ago.

const DAY = 86_400_000;

// days ago, level, experience, hours, PMC [raids, survived, killed, transits, kills, deaths], Scav [raids, survived]
const IMPORTS = [
  [62, 11, 78_400, 96, [94, 31, 52, 6, 71, 52], [22, 12]],
  [48, 15, 152_300, 141, [143, 55, 72, 11, 138, 72], [35, 21]],
  [37, 18, 219_800, 176, [181, 72, 88, 15, 196, 88], [41, 26]],
  [30, 20, 281_000, 199, [209, 88, 96, 18, 244, 96], [52, 33]],
  [21, 23, 392_500, 238, [251, 112, 108, 24, 327, 108], [58, 38]],
  [13, 24, 441_200, 262, [276, 121, 121, 27, 362, 121], [61, 40]],
  [6, 27, 598_700, 301, [318, 147, 131, 33, 455, 131], [70, 47]],
  [2, 29, 702_100, 327, [344, 163, 139, 37, 512, 139], [74, 50]],
];

const SKILLS = ['Strength', 'Endurance', 'Vitality', 'Health', 'Attention', 'Perception', 'Mag Drills', 'Recoil Control',
  'Charisma', 'Metabolism', 'Stress Resistance', 'Covert Movement', 'Search', 'Surgery', 'Intellect', 'Immunity', 'Crafting',
  'Hideout Management', 'Assault Rifles', 'Sniper Rifles', 'Light Vests', 'Heavy Vests', 'Throwables', 'Troubleshooting'];

const ACHIEVEMENTS = [
  ['First Steps', 'common', 60], ['Out Alive', 'common', 55], ['Pack Rat', 'common', 50], ['Marathon', 'rare', 44],
  ['Night Owl', 'common', 40], ['Quartermaster', 'rare', 33], ['Sharpshooter', 'rare', 28], ['The Long Way', 'legendary', 24],
  ['Handyman', 'common', 19], ['Well Stocked', 'common', 15], ['Nerves of Steel', 'rare', 12], ['Old Hand', 'common', 9],
  ['Cleaner', 'seasonal', 5], ['Untouchable', 'legendary', 3], ['Collector', null, 2],
];

const RAIDS = [
  ['customs', 96, 21, 2980], ['interchange', 61, 14, 2120], ['woods', 52, 9, 1790], ['factory', 44, 17, 760],
  ['shoreline', 38, 6, 1540], ['reserve', 25, 4, 890], ['lighthouse', 18, 2, 610], ['streets-of-tarkov', 9, 1, 340],
  ['ground-zero', 7, 0, 120],
];

export function createMockStats({ scenario, params, taint, mode, maps, emit, now }) {
  const ago = days => new Date(now() - days * DAY).toISOString();
  const achievements = before => ACHIEVEMENTS.filter(([, , days]) => days >= before).map(([name, rarity, days], i) => ({
    id: `mock-achievement-${i}`, name: taint(name), rarity, at: ago(days),
  })).reverse();

  function snapshot([days, level, experience, hours, pmc, scav], index) {
    const [raids, survived, killed, transits, kills, deaths] = pmc;
    return {
      id: `mock-${index}`,
      takenAt: ago(days),
      level,
      experience,
      levelProgress: ((experience % 37_000) / 37_000),
      side: 'bear',
      prestige: 0,
      hoursInGame: hours + 0.4,
      pmc: {
        raids, survived, killed, transits, runs: Math.round(raids * 0.03), missing: Math.max(0, raids - survived - killed - transits - Math.round(raids * 0.03)),
        kills, deaths, pmcKills: Math.round(kills * 0.12), longestStreak: Math.round(survived / 14),
      },
      scav: {
        raids: scav[0], survived: scav[1], killed: Math.round((scav[0] - scav[1]) * 0.8), transits: 0, runs: Math.round(scav[0] * 0.05),
        missing: 1, kills: Math.round(scav[0] * 1.7), deaths: Math.round((scav[0] - scav[1]) * 0.8), pmcKills: 0, longestStreak: 5,
      },
      skills: SKILLS.map((name, i) => ({
        id: name.replaceAll(' ', ''), name: taint(name),
        level: Math.max(0.2, Math.round((level * 1.1 - i * 1.4 + (i % 3)) * 100) / 100),
      })).sort((a, b) => b.level - a.level),
      achievements: achievements(days),
    };
  }

  const count = { none: 0, one: 1, two: 2 }[params.get('stats')] ?? IMPORTS.length;
  const shift = params.get('stats') === 'old' ? 9 : 0;
  const history = { pve: [], regular: [] };
  if (scenario !== 'empty' && count) {
    history.pve = IMPORTS.slice(-count).map(([days, ...rest], i) => snapshot([days + shift, ...rest], i));
  }
  const since = ago(70); // worked out once: the app too answers the same until something changes
  let waiting = null;
  let next = history.pve.length;

  function get() {
    const list = history[mode()] ?? [];
    const names = new Map((maps() ?? []).map(entry => [entry.map, entry.name]));
    const raids = scenario === 'empty' || mode() !== 'pve' ? [] : RAIDS.map(([map, pmc, scav, minutes]) => ({
      map, name: taint(names.get(map) ?? map), pmc, scav, unknown: map === 'factory' ? 2 : 0, minutes,
    }));
    return structuredClone({ current: list.at(-1) ?? null, history: list, raids, raidsSince: raids.length ? since : null });
  }

  const answer = (added, ask = null, already = null) => ({ stats: get(), added, ask, already });

  // the file "picked" or dropped is always a newer invented one
  const question = reason => ({
    reason, mode: reason === 'lower' ? mode() : null, takenAt: waiting.takenAt, level: waiting.level,
    hoursInGame: waiting.hoursInGame, raids: waiting.pmc.raids + waiting.scav.raids,
  });

  return {
    'stats.get': get,
    'stats.import': () => {
      waiting = snapshot([0.01, 30, 741_900, 333, [351, 168, 141, 38, 529, 141], [76, 51]], next);
      return answer(false, question('mode'));
    },
    'stats.confirm': ({ mode: chosen, newCharacter }) => {
      if (!waiting) throw new Error('No file is waiting to be added. Import it again.');
      const last = history[chosen].at(-1);
      if (last && !newCharacter && waiting.experience < last.experience) return answer(false, { ...question('lower'), mode: chosen });
      history[chosen].push({ ...waiting, id: `mock-${next++}`, takenAt: new Date(now()).toISOString() });
      waiting = null;
      emit('stats.changed', null);
      return answer(true);
    },
    'stats.forget': ({ id }) => {
      for (const list of Object.values(history)) {
        const index = list.findIndex(entry => entry.id === id);
        if (index >= 0) {
          list.splice(index, 1);
          emit('stats.changed', null);
          return get();
        }
      }
      throw new Error('There is no such import.');
    },
    'stats.openProfile': () => ({ direct: true }),
  };
}
