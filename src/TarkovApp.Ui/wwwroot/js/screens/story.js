// The STORY tab of the quests screen: the chapters of the main story in order and, for the one that is
// open, how and where it starts, its keys and its steps. The game logs nothing about the story, so all
// progress here is ticked by hand (docs/CONTRACT.md, "Main story").
import { fill, h } from '../dom.js';
import { icon } from '../icons.js';
import { go, leaving } from '../router.js';
import { itemTile } from '../ui/items.js';
import { nextStep } from '../map/story.js';
import { errorState, loadingState } from '../ui/states.js';

const STATUSES = [
  { id: 'open', label: 'Not started', mark: 'plus' },
  { id: 'active', label: 'Active', mark: 'hourglass' },
  { id: 'done', label: 'Done', mark: 'check' },
];

const waitingFor = chapter => (chapter.status === 'open' ? chapter.requires.filter(need => !need.met) : []);
// a spot known only as a named area has no coordinates, and so no pin
const hasPin = start => (start.x ?? null) !== null;

/** The chapter to begin next: the first one not begun that no earlier chapter holds back. */
export const nextChapter = chapters => chapters.find(c => c.status === 'open' && !waitingFor(c).length) ?? null;

const unconfirmed = () => h('span', { class: 'unconfirmed', title: 'Only one source says this, or the sources disagree' }, 'Not confirmed');

const section = (title, content, extra) => h('section', { class: 'detail-section' },
  h('div', { class: 'detail-section-head' }, h('h3', null, title), extra),
  content);

export function createStoryTab(app) {
  const ui = { chapters: null, error: null, selected: null, asked: null, loaded: false, busy: false };
  const stateSlot = h('div', { class: 'story-state' });
  const list = h('nav', { class: 'story-list', 'aria-label': 'Story chapters' });
  const page = h('article', { class: 'story-page' });
  const el = h('div', { class: 'story' }, stateSlot, list, page);
  let token = 0;

  async function load() {
    const mine = ++token;
    try {
      const chapters = await app.call('story.list');
      if (mine !== token) return;
      ui.chapters = chapters;
      ui.error = null;
    } catch (error) {
      if (mine !== token) return;
      if (ui.chapters) app.toast(`Could not refresh the story: ${error.message}`, { kind: 'error' });
      else ui.error = error.message;
    }
    render();
  }

  async function change(method, params) {
    if (ui.busy) return;
    ui.busy = true;
    const mine = ++token;
    try {
      const chapters = await app.call(method, params);
      if (mine === token) ui.chapters = chapters; // else a later load has the newer answer
    } catch (error) {
      app.toast(`Not saved: ${error.message}`, { kind: 'error' });
    }
    ui.busy = false;
    render();
  }

  function select(id) {
    if (id !== ui.selected) leaving(); // another chapter is another place
    ui.selected = id;
    render();
    page.scrollTop = 0;
  }

  function entry(chapter, index, next) {
    const status = STATUSES.find(s => s.id === chapter.status) ?? STATUSES[0];
    const waiting = waitingFor(chapter);
    const ticked = chapter.steps.filter(step => step.done).length;
    const isNext = chapter.id === next?.id;
    return h('li', null, h('button', {
      type: 'button',
      class: `story-entry status-${status.id}${waiting.length ? ' waiting' : ''}${isNext ? ' next' : ''} focus-inset`,
      'aria-current': chapter.id === ui.selected ? 'true' : null,
      dataset: { focus: `chapter:${chapter.id}` },
      onclick: () => select(chapter.id),
    },
    h('span', { class: 'story-number' }, String(index + 1)),
    h('span', { class: 'story-entry-text' },
      h('span', { class: 'story-name' }, chapter.name),
      h('span', { class: 'story-status' },
        icon(waiting.length ? 'lock' : status.mark),
        h('span', null,
          waiting.length ? `After ${waiting.map(need => need.name).join(', ')}` : status.label,
          chapter.status === 'active' && ticked ? `, ${ticked} of ${chapter.steps.length} ticked` : null))),
    isNext ? h('span', { class: 'story-next' }, 'Next to start') : null));
  }

  function requirements(chapter) {
    return h('ul', { class: 'requirements' }, chapter.requires.map(need => h('li', { class: need.met ? 'met' : 'unmet' },
      icon(need.met ? 'check' : 'cross'),
      h('span', null, `Comes after ${need.name}`, h('span', { class: 'req-word' }, need.met ? 'met' : 'not yet')),
      h('button', { type: 'button', class: 'link', dataset: { focus: `need:${need.id}` }, onclick: () => select(need.id) }, 'Open'))));
  }

  function spot(chapter, start) {
    const pinned = hasPin(start) && chapter.status === 'open';
    return h('li', { class: 'story-spot', dataset: { start: start.id } },
      h('h4', null, `${start.mapName}: ${start.title}`),
      start.confirmed ? null : unconfirmed(),
      h('p', null, start.text),
      h('p', { class: 'story-precision' }, hasPin(start)
        ? `Pin placed by hand, within about ${Math.round(start.radius)} m.`
        : `No pin, only the area: ${start.area}.`),
      h('button', {
        type: 'button', class: `btn${pinned ? ' primary' : ''}`, dataset: { focus: `map:${start.id}` },
        onclick: () => go('maps', start.map, pinned ? { pin: start.id } : null),
      }, icon('maps'), pinned ? `Show pin on ${start.mapName}` : `Open ${start.mapName} map`));
  }

  function where(chapter) {
    if (!chapter.starts.length) {
      return h('p', { class: 'hint' }, chapter.automatic
        ? 'Nothing to go to: it starts by itself.'
        : 'No one place to go to. See How to start.');
    }
    return [
      chapter.status !== 'open' && chapter.starts.some(hasPin)
        ? h('p', { class: 'hint' }, 'The start pins are off the map, as you have started this chapter.')
        : null,
      h('ul', { class: 'story-spots' }, chapter.starts.map(start => spot(chapter, start))),
    ];
  }

  // Under the step that comes next: where it is on the map.
  function nextRow(step) {
    const mapName = map => app.state.mapNames.get(map) ?? map;
    return h('div', { class: 'story-next-row' },
      h('span', { class: 'story-next' }, 'Next'),
      step.places.map(place => h('button', {
        type: 'button', class: 'btn small', dataset: { focus: `place:${place.id}` }, onclick: () => go('maps', place.map, { pin: place.id }),
      }, icon('maps'), `${mapName(place.map)}: ${place.title}`)),
      !step.places.length && step.map ? h('span', { class: 'hint' }, 'No exact spot to show.') : null);
  }

  function steps(chapter) {
    if (!chapter.steps.length) return h('p', { class: 'hint' }, 'No steps listed.');
    const next = chapter.status === 'active' ? nextStep(chapter) : null;
    return h('ul', { class: 'objectives' }, chapter.steps.map(step => h('li', { class: `objective${step.done ? ' done' : ''}`, dataset: step.places.length ? { start: step.places[0].id } : {} },
      h('div', { class: 'objective-bar' },
        h('button', {
          type: 'button', class: 'objective-main focus-inset', 'aria-pressed': step.done,
          'aria-disabled': ui.busy ? 'true' : null, dataset: { focus: `step:${step.id}` },
          title: step.done ? 'Ticked. Press to undo.' : 'Press to tick as done.',
          onclick: () => change('story.setStep', { id: chapter.id, stepId: step.id, done: !step.done }),
        },
        h('span', { class: 'objective-text' },
          step.text,
          step.map ? h('span', { class: 'optional' }, app.state.mapNames.get(step.map) ?? step.map) : null,
          step.confirmed ? null : unconfirmed()),
        h('span', { class: 'tick' }, step.done ? icon('check') : null,
          h('span', { class: 'visually-hidden' }, step.done ? 'done' : 'not done')))),
      step === next ? nextRow(step) : null)));
  }

  function chapterPage(chapter, index, next) {
    const ticked = chapter.steps.filter(step => step.done).length;
    return [
      h('div', { class: 'story-head' },
        h('h2', null, `${index + 1}. ${chapter.name}`),
        chapter.id === next?.id ? h('span', { class: 'story-next' }, 'Next to start') : null),
      h('div', { class: 'story-progress' },
        h('div', { class: 'segmented', role: 'group', 'aria-label': 'Where you are with this chapter' },
          STATUSES.map(({ id, label }) => h('button', {
            type: 'button', 'aria-pressed': chapter.status === id, 'aria-disabled': ui.busy ? 'true' : null,
            dataset: { focus: `status:${id}` },
            onclick: () => { if (chapter.status !== id) change('story.set', { id: chapter.id, status: id }); },
          }, label))),
        h('p', { class: 'story-manual' }, icon('info'),
          'The game does not log story progress, so the app cannot know it. You tick it here.')),
      section('How to start', [
        h('p', { class: 'story-how' }, chapter.howToStart, chapter.startConfirmed ? null : unconfirmed()),
        chapter.requires.length ? requirements(chapter) : null,
      ]),
      section('Where', where(chapter)),
      chapter.keys.length ? section('Keys', h('ul', { class: 'item-row' }, chapter.keys.map(key => itemTile(key)))) : null,
      section('Steps', steps(chapter),
        chapter.steps.length ? h('span', { class: 'hint' }, `${ticked} of ${chapter.steps.length} ticked`) : null),
      h('p', { class: 'hint' }, 'From public guides and patch notes. What only one source says, or where they disagree, is marked Not confirmed.'),
    ];
  }

  function render() {
    const focused = el.contains(document.activeElement) ? document.activeElement.dataset.focus : null;
    const chapters = ui.chapters;
    stateSlot.hidden = Boolean(chapters);
    list.hidden = !chapters;
    page.hidden = !chapters;
    if (!chapters) {
      fill(stateSlot, ui.error
        ? errorState('The story could not be loaded', ui.error, () => { ui.error = null; render(); load(); })
        : loadingState('Loading the story…'));
      return;
    }
    const next = nextChapter(chapters);
    const asked = ui.asked;
    ui.asked = null;
    // a start asked for by the address (a pin on the map) opens its chapter
    ui.selected = chapters.find(c => c.starts.some(s => s.id === asked) || c.steps.some(s => s.places.some(p => p.id === asked)))?.id ?? ui.selected;
    const chapter = chapters.find(c => c.id === ui.selected) ?? next ?? chapters[0];
    ui.selected = chapter?.id ?? null;
    fill(list, h('ol', null, chapters.map((c, i) => entry(c, i, next))));
    fill(page, chapter ? chapterPage(chapter, chapters.indexOf(chapter), next) : null);
    if (asked) {
      requestAnimationFrame(() => {
        const card = page.querySelector(`[data-start="${CSS.escape(asked)}"]`);
        card?.scrollIntoView({ block: 'nearest' });
        card?.querySelector('button')?.focus({ preventScroll: true });
      });
    } else if (focused) el.querySelector(`[data-focus="${CSS.escape(focused)}"]`)?.focus({ preventScroll: true });
  }

  app.on('story', () => { if (ui.loaded) load(); });
  // a new wipe read from the logs drops the ticks of the old one
  app.on('quests', () => { if (ui.loaded) load(); });
  app.on('state', ({ state, previous }) => { if (ui.loaded && previous && previous.mode !== state.mode) load(); });
  app.on('map-names', () => { if (ui.loaded) render(); });

  return {
    el,
    snapshot: () => ({ selected: ui.selected }),
    restore(state) {
      ui.selected = state.selected;
      this.show();
    },
    scrollers: () => ({ chapters: list, chapter: page }),
    show(route) {
      ui.asked = route?.params.get('start') ?? null;
      if (ui.loaded) {
        render();
        return;
      }
      ui.loaded = true;
      render();
      load();
    },
  };
}
