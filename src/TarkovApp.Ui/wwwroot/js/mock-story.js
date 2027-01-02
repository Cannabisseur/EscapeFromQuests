// The mock's answers for the story tab and its map pins, from mock/story.json, which tools/make-mock.mjs
// makes from the app's own story data. What is ticked here is invented and forgotten on reload.

const CIRCLE = 24;
const placeId = (chapter, step, index) => `story-step:${chapter.id}:${step.id}:${index}`;

const circle = (x, z, radius) => Array.from({ length: CIRCLE }, (_, step) => {
  const angle = (2 * Math.PI * step) / CIRCLE;
  return { x: Math.round((x + radius * Math.cos(angle)) * 100) / 100, z: Math.round((z + radius * Math.sin(angle)) * 100) / 100 };
});

export function createMockStory({ load, scenario, taint, mode, changed }) {
  let book = null;
  const marks = new Map(); // mode -> { status: Map, done: Set }

  function marksOf(which) {
    if (!marks.has(which)) {
      // The invented PvE character has finished the opening of the Tour.
      const done = which === 'pve' && scenario !== 'empty' ? ['tour/ground-zero', 'tour/streets', 'tour/interchange'] : [];
      marks.set(which, { status: new Map(), done: new Set(done) });
    }
    return marks.get(which);
  }

  const statusOf = chapter => marksOf(mode()).status.get(chapter.id) ?? (chapter.automatic ? 'active' : 'open');
  const chapterOf = id => {
    const chapter = book.chapters.find(c => c.id === id);
    if (!chapter) throw new Error('There is no such chapter.');
    return chapter;
  };

  const shown = chapter => {
    const status = statusOf(chapter);
    return {
      id: chapter.id,
      name: taint(chapter.name),
      status,
      automatic: chapter.automatic,
      howToStart: taint(chapter.howToStart),
      startConfirmed: chapter.startConfirmed,
      requires: chapter.requires.map(need => {
        const earlier = chapterOf(need.id);
        const theirs = statusOf(earlier);
        return { id: need.id, name: taint(earlier.name), met: theirs === 'done' || (need.when === 'started' && theirs === 'active') };
      }),
      keys: chapter.keys.map(key => ({ ...key, name: taint(key.name) })),
      starts: chapter.starts.map(({ floor, ...start }) => ({ ...start, title: taint(start.title), text: taint(start.text) })),
      steps: chapter.steps.map(step => ({ ...step, text: taint(step.text), places: step.places.map(({ map, title, radius, confirmed }, i) => ({ id: placeId(chapter, step, i), map, title: taint(title), radius, confirmed })), done: marksOf(mode()).done.has(`${chapter.id}/${step.id}`) })),
      wikiUrl: null,
    };
  };

  const list = () => book.chapters.map(shown);

  // The places of the step that comes next in each chapter under way.
  const nextOn = map => book.chapters.filter(chapter => statusOf(chapter) === 'active').flatMap(chapter => {
    const step = chapter.steps.find(s => !marksOf(mode()).done.has(`${chapter.id}/${s.id}`));
    return (step?.places ?? []).flatMap(({ at: [x, y, z], ...place }, i) => (place.map !== map ? [] : [{
      id: placeId(chapter, step, i), kind: 'story', x, y, z, top: null, bottom: null, outline: circle(x, z, place.radius),
      title: `${chapter.name}: next`,
      subtitle: `${place.title}. ${step.text} Approximate: within about ${Math.round(place.radius)} m.${place.confirmed ? '' : ' Not confirmed.'}`,
      questId: null, objectiveId: null, objectiveType: null, faction: null, mine: false,
    }]));
  });

  return {
    async init() {
      book = await load('story.json');
    },
    /** The start pins on a map of the chapters not yet begun, and the next places of those begun. */
    pinsOn(map) {
      return book.chapters.filter(chapter => statusOf(chapter) === 'open').flatMap(chapter => chapter.starts
        .filter(start => start.map === map && start.x !== null)
        .map(start => ({
          id: start.id, kind: 'story', x: start.x, y: start.y, z: start.z, top: null, bottom: null,
          outline: circle(start.x, start.z, start.radius),
          title: `${chapter.name}: start`,
          subtitle: `${start.title}. Approximate: within about ${Math.round(start.radius)} m.${start.confirmed ? '' : ' Not confirmed.'}`,
          questId: null, objectiveId: null, objectiveType: null, faction: null, mine: false,
        }))).concat(nextOn(map));
    },
    methods: {
      'story.list': list,
      'story.set': ({ id, status }) => {
        const chapter = chapterOf(id);
        if (!['open', 'active', 'done'].includes(status)) throw new Error('There is no such status.');
        marksOf(mode()).status.set(chapter.id, status);
        changed();
        return list();
      },
      'story.setStep': ({ id, stepId, done }) => {
        const chapter = chapterOf(id);
        if (!chapter.steps.some(step => step.id === stepId)) throw new Error('The chapter has no such step.');
        const ticked = marksOf(mode()).done;
        if (done) ticked.add(`${chapter.id}/${stepId}`);
        else ticked.delete(`${chapter.id}/${stepId}`);
        // whoever has done a step of it has begun the chapter
        if (done && statusOf(chapter) === 'open') marksOf(mode()).status.set(chapter.id, 'active');
        changed();
        return list();
      },
    },
  };
}
