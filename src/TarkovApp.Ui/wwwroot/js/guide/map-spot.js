// "Show this spot on the map" from a guide: the pin that stands there, or one made for the spot where
// the map has none (a quest that is not active has no pins).

/** The spot asked for by the address (spot=x,y,z[,mine]), or null. */
export function wantedSpot(params) {
  const [x, y, z, mine] = (params.get('spot') ?? '').split(',');
  const spot = { x: Number(x), y: Number(y), z: Number(z) };
  return [x, y, z].every(part => part !== undefined && part !== '') && Object.values(spot).every(Number.isFinite)
    ? { ...spot, mine: mine === 'mine' }
    : null;
}

const there = (a, b) => Math.abs(a.x - b.x) < 1.5 && Math.abs(a.z - b.z) < 1.5;

// A step's own pin, or the exit it names.
const STANDS_FOR_IT = new Set(['objective', 'extract', 'transit']);
const isExit = pin => pin.kind === 'extract' || pin.kind === 'transit';

/**
 * `extra` is the pin to draw besides the map's own, null when one of them is at the spot. `all` is every
 * pin of the map: a quest that is not active has none of its own, but its exit is there all the same.
 */
export async function spotPins(app, pins, { questId, objectiveId, spot }, all = []) {
  const found = pins.filter(pin => STANDS_FOR_IT.has(pin.kind) && there(pin, spot));
  if (found.length) return { pins: found, extra: null };
  let quest = null;
  try {
    quest = await app.call('quests.get', { id: questId });
  } catch {
    /* the pin then has no words of its own */
  }
  const objective = quest?.objectives.find(o => o.id === objectiveId);
  if (objective?.type === 'extract') {
    // the players' own exit before a Scav's of the same place
    const exit = all.filter(pin => isExit(pin) && there(pin, spot))
      .toSorted((a, b) => (a.faction === 'scav') - (b.faction === 'scav'))[0];
    if (exit) return { pins: [exit], extra: null };
  }
  const extra = {
    id: 'guide:spot', kind: 'objective', x: spot.x, y: spot.y, z: spot.z, top: null, bottom: null, outline: null,
    title: quest?.name ?? 'Quest', subtitle: objective?.text ?? null, questId, objectiveId: objectiveId ?? null,
    objectiveType: objective?.type ?? null, faction: null, mine: spot.mine,
  };
  return { pins: [extra], extra };
}
