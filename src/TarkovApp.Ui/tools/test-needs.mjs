// The counting the interface does itself: what is still missing, and need under the source filters.
// Run: node src/TarkovApp.Ui/tools/test-needs.mjs
import assert from 'node:assert/strict';
import { missing, missingFromBoth, parseCount, shownNeed, stepFor } from '../wwwroot/js/needs.js';

const owns = (have, haveFir) => ({ have, haveFir });

// need 5, of which 2 found in raid
const row = { need: 5, needFir: 2 };
assert.deepEqual(missing(row, owns(0, 0)), { total: 5, fir: 2 });
assert.deepEqual(missing(row, owns(4, 0)), { total: 2, fir: 2 }, 'items not found in raid cannot cover the found-in-raid part');
assert.deepEqual(missing(row, owns(0, 4)), { total: 1, fir: 0 }, 'spare found-in-raid items cover the rest');
assert.deepEqual(missing(row, owns(3, 2)), { total: 0, fir: 0 });
assert.deepEqual(missing(row, owns(9, 9)), { total: 0, fir: 0 });
assert.deepEqual(missing({ need: 3, needFir: 3 }, owns(9, 1)), { total: 2, fir: 2 });

// Four to hand in, found in raid, and one to place: four found-in-raid ones are one short for both.
const handIn = { need: 4, needFir: 4 };
const place = { need: 1, needFir: 0 };
assert.deepEqual(missing(handIn, owns(0, 4)), { total: 0, fir: 0 });
assert.deepEqual(missing(place, owns(0, 4)), { total: 0, fir: 0 });
assert.deepEqual(missingFromBoth(handIn, place, owns(0, 4)), { total: 1, fir: 0 });
assert.deepEqual(missingFromBoth(handIn, place, owns(1, 4)), { total: 0, fir: 0 });
assert.deepEqual(missingFromBoth(place, handIn, owns(5, 0)), { total: 4, fir: 4 });

const sources = [
  { kind: 'quest', count: 3, foundInRaid: true },
  { kind: 'hideout', count: 4, foundInRaid: false },
  { kind: 'hideout', count: 2, foundInRaid: true },
];
// The app's need can be smaller than the sum of quest sources when quests exclude each other.
const mixed = { need: 8, needFir: 4, sources };
assert.deepEqual(shownNeed(mixed, { quests: true, hideout: true }), { need: 8, needFir: 4 });
assert.deepEqual(shownNeed(mixed, { quests: true, hideout: false }), { need: 2, needFir: 2 });
assert.deepEqual(shownNeed(mixed, { quests: false, hideout: true }), { need: 6, needFir: 2 });
assert.deepEqual(shownNeed(mixed, { quests: false, hideout: false }), { need: 0, needFir: 0 });

assert.equal(parseCount('12'), 12);
assert.equal(parseCount(' 1 000,000 '), 1_000_000);
assert.equal(parseCount('2000000000'), 1_000_000_000);
for (const text of ['', '-1', '1.5', 'x', '1e3', '12345678901']) assert.equal(parseCount(text), null, text);

assert.deepEqual([1, 499, 500, 5000, 400_000].map(stepFor), [1, 1, 50, 500, 10_000]);

console.log('ok  needed-item counting in the interface');
