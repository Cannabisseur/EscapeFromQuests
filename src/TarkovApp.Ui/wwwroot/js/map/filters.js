// The pin filters of the map, which are also its legend, and what a raid does to the extract ones.

export const KINDS = [
  { id: 'objective', label: 'Quests', one: 'Quest objective' },
  { id: 'story', label: 'Story', one: 'Story' },
  { id: 'key', label: 'Keys', one: 'Key your quest needs' },
  { id: 'extract', label: 'Extracts', one: 'Extract' },
  { id: 'transit', label: 'Transits', one: 'Transit' },
  { id: 'btr', label: 'BTR stops', one: 'BTR stop' },
  { id: 'boss', label: 'Bosses', one: 'Boss area' },
];

export const SIDE_WORDS = { pmc: 'PMC', scav: 'Scav', shared: 'PMC and Scav' };

// Extracts have a filter for each side: an exit that both sides can use, or whose side the data does
// not give, counts in both and shows while either is on.
export const FILTERS = KINDS.flatMap(({ id, label }) => (id === 'extract'
  ? [['pmc', 'scav'], ['scav', 'pmc']].map(([side, other]) => ({
    id: `extract-${side}`,
    label: `${SIDE_WORDS[side]} extracts`,
    sample: { kind: id, faction: side },
    has: pin => pin.kind === id && pin.faction !== other,
  }))
  : [{ id, label, sample: { kind: id }, has: pin => pin.kind === id }]));

/** Whether a pin shows with these filters on. */
export const shownBy = on => pin => FILTERS.some(f => on[f.id] && f.has(pin));

// Places you need whatever your quests are: hiding a quest leaves them on the map.
const ALWAYS = new Set(['extract', 'transit']);

/**
 * Whether a pin shows with these quests hidden. A place several quests need has a pin for each of them, so
 * it stays while one of them shows; what is pointed at now (`asked`, pin ids) shows all the same.
 */
export const questShown = (hidden, asked) => pin => !pin.questId || !hidden.has(pin.questId)
  || ALWAYS.has(pin.kind) || asked.has(pin.id);

/** Whether exactly these pins are pointed at now: then the same click lets them go. */
export const pointedAt = (selection, pins) => pins.length > 0 && selection.pinIds.size === new Set(pins.map(pin => pin.id)).size
  && pins.every(pin => selection.pinIds.has(pin.id));

// During a raid the extracts follow your side. The choice made outside a raid is kept apart, so it is
// back when the raid ends; a change by hand during a raid holds for that raid.
const OTHER = { pmc: 'scav', scav: 'pmc' };

/** The side whose extracts are followed now; null outside a raid, with an unknown side or switched off. */
export const followedSide = (raid, follow) => (follow && Object.hasOwn(OTHER, raid?.side) ? raid.side : null);

/** The filters in force: `own` is the remembered choice, `byHand` is { raid: startedAt, values } or null. */
export function filtersNow(own, raid, follow, byHand) {
  const side = followedSide(raid, follow);
  if (!side) return own;
  return {
    ...own,
    [`extract-${side}`]: true,
    [`extract-${OTHER[side]}`]: false,
    ...(byHand?.raid === raid.startedAt ? byHand.values : null),
  };
}

/** A filter switched by hand, as the new { own, byHand }. */
export function switched({ own, byHand }, id, on, raid, follow) {
  if (!id.startsWith('extract-') || !followedSide(raid, follow)) return { own: { ...own, [id]: on }, byHand };
  const values = byHand?.raid === raid.startedAt ? byHand.values : {};
  return { own, byHand: { raid: raid.startedAt, values: { ...values, [id]: on } } };
}

/** The side the map speaks of: the raid changed which extracts show, and nothing was changed by hand. */
export function raidChanged(own, raid, follow, byHand) {
  const side = followedSide(raid, follow);
  if (!side || byHand?.raid === raid.startedAt) return null;
  const now = filtersNow(own, raid, follow, byHand);
  return ['extract-pmc', 'extract-scav'].some(id => Boolean(now[id]) !== Boolean(own[id])) ? side : null;
}
