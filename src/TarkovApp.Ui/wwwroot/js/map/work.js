// What a quest pin asks for: its shape on the map and the word the legend and the popups use.
import { typeKey } from '../format.js';

const DIAMOND = 'M14 0L28 14 14 28 0 14Z';

// Quest places share a colour; the outline (in a 28 x 28 box) and the icon say what is to be done.
export const SHAPES = {
  visit: DIAMOND,
  find: 'M14 0L28 11 23 27H5L0 11Z', // pick up: a pentagon
  plant: 'M2 2H26V17L14 28 2 17Z', // plant or stash: a shield
  mark: 'M14 0L29 27H-1Z', // a triangle
  elimination: 'M14-1L18.4 3.4H24.6V9.6L29 14 24.6 18.4V24.6H18.4L14 29 9.6 24.6H3.4V18.4L-1 14 3.4 9.6V3.4H9.6Z', // a burst
  use: 'M-1 1H29L14 28Z', // a triangle on its point
  other: DIAMOND, // dashed
};

export const WORK_WORDS = { visit: 'Go to', find: 'Pick up', plant: 'Plant', mark: 'Mark', elimination: 'Kill', use: 'Use', other: 'Other' };

/** The type of work of a quest pin, one of the keys of the shapes. Null for other pins (a key or an
 * exit a quest needs carries its type too, but keeps its own face) and where the data gives none. */
export function workOf({ kind, objectiveType }) {
  if (kind !== 'objective' || !objectiveType) return null;
  const work = typeKey(objectiveType);
  return SHAPES[work] ? work : 'other';
}
