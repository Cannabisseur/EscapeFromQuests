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

/** `extra` is the pin to draw besides the map's own, null when one of them is at the spot. */
export async function spotPins(app, pins, { questId, objectiveId, spot }) {
  const found = pins.filter(pin => pin.kind === 'objective' && there(pin, spot));
  if (found.length) return { pins: found, extra: null };
  let quest = null;
  try {
    quest = await app.call('quests.get', { id: questId });
  } catch {
    /* the pin then has no words of its own */
  }
  const objective = quest?.objectives.find(o => o.id === objectiveId);
  const extra = {
    id: 'guide:spot', kind: 'objective', x: spot.x, y: spot.y, z: spot.z, top: null, bottom: null, outline: null,
    title: quest?.name ?? 'Quest', subtitle: objective?.text ?? null, questId, objectiveId: objectiveId ?? null,
    objectiveType: objective?.type ?? null, faction: null, mine: spot.mine,
  };
  return { pins: [extra], extra };
}
