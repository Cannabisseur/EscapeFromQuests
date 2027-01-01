// What is still missing of an item, and what a row asks for under the source filters. `need` includes
// `needFir`; `have` counts items not found in raid and `haveFir` those found in raid.

/**
 * Only items found in raid cover the found-in-raid part; spare ones of those cover the rest.
 * @returns {{total: number, fir: number}} how many are still to be found, and how many of them in raid.
 */
export function missing({ need, needFir }, { have, haveFir }) {
  const fir = Math.max(0, needFir - haveFir);
  const spare = Math.max(0, haveFir - needFir);
  return { total: fir + Math.max(0, need - needFir - have - spare), fir };
}

const sum = sources => sources.reduce((total, source) => total + source.count, 0);

/**
 * What is still missing once another list asks for the same stock: handing items in and taking them into a
 * raid are separate lists, but one pile of items has to serve both.
 */
export function missingFromBoth(need, other, owned) {
  return missing({ need: need.need + other.need, needFir: need.needFir + other.needFir }, owned);
}

/** The row's need when only quests, only hideout levels, or both are wanted. */
export function shownNeed(row, { quests, hideout }) {
  const stations = row.sources.filter(source => source.kind === 'hideout');
  const station = sum(stations);
  const stationFir = sum(stations.filter(source => source.foundInRaid));
  return {
    need: (quests ? row.need - station : 0) + (hideout ? station : 0),
    needFir: (quests ? row.needFir - stationFir : 0) + (hideout ? stationFir : 0),
  };
}

/** A whole number typed by the player, or null when the text is not one. Spaces and commas group digits. */
export function parseCount(text, most = 1_000_000_000) {
  const digits = String(text).replace(/[\s,]/g, '');
  if (!/^\d{1,10}$/.test(digits)) return null;
  return Math.min(Number(digits), most);
}

/** How much one press of plus or minus changes: money is counted in thousands, things one by one. */
export const stepFor = need => (need >= 100_000 ? 10_000 : need >= 5_000 ? 500 : need >= 500 ? 50 : 1);
