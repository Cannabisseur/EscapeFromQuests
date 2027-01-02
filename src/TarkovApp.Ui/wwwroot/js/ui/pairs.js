// "Find 5 knives in raid" and "hand over 5 knives" say one thing twice, so the two are shown as one block,
// each keeping its own tick and count. No DOM here, so Node can test it.

const HAND_OVER = { findItem: 'giveItem', findQuestItem: 'giveQuestItem' };

const idsOf = items => (items ?? []).map(item => item.id).sort().join(' ');

// Not across a step that uses the same item, which would put the hand over before it; nor across "survive
// and extract", which is what lies between getting a thing and handing it over.
function joins(steps, from, to) {
  const wanted = new Set(steps[from].items.map(item => item.id));
  return !steps.slice(Math.min(from, to) + 1, Math.max(from, to))
    .some(step => step.type === 'extract' || [...(step.items ?? []), ...(step.bring ?? [])].some(item => wanted.has(item.id)));
}

/**
 * `steps` ({ id, type, items, target, foundInRaid }) in the order they are shown, made into blocks
 * [{ key, steps }]: one step, or a find followed by its hand over where the first of the two stood.
 */
export function stepBlocks(steps) {
  const handOver = new Map(); // find -> hand over
  const taken = new Set();
  steps.forEach((find, from) => {
    const type = HAND_OVER[find.type];
    const wanted = idsOf(find.items);
    if (!type || !wanted) return;
    const give = steps.find((step, to) => step.type === type && !taken.has(step) && idsOf(step.items) === wanted
      && (step.target ?? null) === (find.target ?? null) && Boolean(step.foundInRaid) === Boolean(find.foundInRaid)
      && joins(steps, from, to));
    if (!give) return;
    handOver.set(find, give);
    taken.add(give);
  });

  const partnerOf = new Map([...handOver].map(([find, give]) => [give, find]));
  const placed = new Set();
  const blocks = [];
  for (const step of steps) {
    if (placed.has(step)) continue;
    const find = partnerOf.get(step) ?? step;
    const give = handOver.get(find);
    const parts = give ? [find, give] : [find];
    parts.forEach(part => placed.add(part));
    blocks.push({ key: parts.map(part => part.id).join('+'), steps: parts });
  }
  return blocks;
}
