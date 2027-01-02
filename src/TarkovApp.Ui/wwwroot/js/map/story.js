// What to do next in the main story: of each chapter you have, the first step that is not ticked.

/** The step that comes next; null when all are ticked. */
export const nextStep = chapter => chapter.steps.find(step => !step.done) ?? null;

/**
 * The next step of every active chapter, as { chapter, step, here, elsewhere }: those of this map first, then
 * those of no map (a trader, the hideout), then the others. `elsewhere` holds the other maps, each with the
 * pin to show there, if there is one.
 */
export function storyRows(chapters, map) {
  return chapters.filter(chapter => chapter.status === 'active' && nextStep(chapter)).map(chapter => {
    const step = nextStep(chapter);
    const maps = [...new Set([...step.places.map(place => place.map), step.map].filter(Boolean))];
    return {
      chapter,
      step,
      here: maps.includes(map),
      elsewhere: maps.filter(other => other !== map)
        .map(other => ({ map: other, pin: step.places.find(place => place.map === other)?.id ?? null })),
    };
  }).sort((a, b) => b.here - a.here || a.elsewhere.length - b.elsewhere.length);
}
