// The GUIDE tab of the wiki screen: the app's own guide to one quest. One column of numbered steps; what to
// get together and where the quest stands among the others are beside it on a wide window, above and below
// on a narrow one. Blocks are updated in place, so the scroll, the keyboard and the small maps stay put.
import { fill, h } from '../dom.js';
import { icon } from '../icons.js';
import { go } from '../router.js';
import { beforeStart, borrowedNote, removedNote } from '../ui/before.js';
import { stepBlocks } from '../ui/pairs.js';
import { emptyState, errorState, loadingState } from '../ui/states.js';
import { blockContent, createBlock, itemLine, itemList, mapWords, questMaps, someItems, stepRow } from '../ui/steps.js';
import { createMiniMaps } from './mini-maps.js';
import { createStepTools } from './step-tools.js';

const NOT_STARTED = new Set(['locked', 'available']); // what opens the quest is still of use
const NAMED_AT_ONCE = 8; // a list of things longer than this is drawn as pictures
// Steps that happen at one place, which the data either marks or does not.
const PLACES = new Set(['visit', 'plantItem', 'plantQuestItem', 'mark', 'findQuestItem', 'useItem']);

function tipList(tips) {
  if (!tips?.length) return null;
  return h('ul', { class: 'guide-tips', 'aria-label': 'Tips' }, tips.map(tip => h('li', null,
    icon('info'),
    h('span', null, tip.text, tip.checked ? null : h('span', { class: 'guide-unchecked' }, 'not checked')))));
}

const unique = (list, keyOf) => [...new Map(list.map(entry => [keyOf(entry), entry])).values()];

function keyLines(steps) {
  const groups = steps.flatMap(step => (step.keyGroups?.length ? step.keyGroups : (step.keys ?? []).map(key => [key])));
  return unique(groups, group => group.map(key => key.id).join(' '))
    .map(group => itemLine(group.length > 1 ? 'One of these keys' : 'Key', itemList(group)));
}

// The words after a step's text. "Found in raid" is said once for the block, where no text says it.
const tagsOf = (step, foundInRaid) => [
  step.optional ? 'optional' : null,
  foundInRaid ? 'found in raid' : null,
  step.source === 'screenshot' ? 'read from a screenshot' : null,
  step.source === 'guides' && !step.confirmed ? 'not confirmed' : null,
].filter(Boolean).map(word => h('span', { class: 'optional' }, word));

const mark = (name, words) => h('span', { class: 'qrow-mark', title: words }, icon(name), h('span', { class: 'visually-hidden' }, `, ${words}`));

// What the player added to a step, shown on the quiet line of a finished one.
const marksOf = step => [
  step.note ? mark('edit', 'with your note') : null,
  step.pictures?.length ? mark('camera', 'with your picture') : null,
  step.spots.some(spot => spot.mine) ? mark('position', 'with your spot') : null,
].filter(Boolean);

export function createGuideView(app) {
  const ui = { questId: null, status: null, rowMaps: [], guide: null, error: null, stale: false, busy: new Set() };
  const cards = new Map(); // block key -> card
  const opened = new Set(); // what the player has opened: long lists and finished blocks
  const drafts = new Map(); // "quest:step" -> a note typed and not saved yet
  app.holdsUnsaved(() => drafts.size > 0);
  let order = '';
  let token = 0;

  const el = h('div', { class: 'wiki-guide', role: 'tabpanel', 'aria-label': 'Guide', hidden: true, tabindex: '-1' });
  const borrowed = h('div', { class: 'guide-from', hidden: true });
  const before = h('section', { class: 'guide-before', 'aria-label': 'Before you start', hidden: true });
  const kit = h('div', { class: 'guide-kit' }); // what to take into the raid
  const missing = h('p', { class: 'guide-missing', role: 'note', hidden: true });
  const about = h('div', { class: 'guide-about' });
  const list = h('ol', { class: 'steps', 'aria-label': 'Steps' });
  const handIn = h('div', { class: 'guide-kit' });
  const footer = h('div', { class: 'guide-footer' });
  const state = h('div', { class: 'guide-state' });
  const whole = createStepTools(app, { questId: () => ui.questId, drafts }); // the quest's own note and pictures
  const bottom = h('div', { class: 'guide-bottom' }, handIn);
  const layout = h('div', { class: 'guide-layout' },
    borrowed,
    h('div', { class: 'guide-top' }, before, kit),
    h('div', { class: 'guide-main' },
      missing, about,
      h('div', { class: 'guide-steps-head' }, h('h3', null, 'Steps'), whole.actions),
      whole.el, list),
    bottom);

  const showSpot = (spot, objectiveId) => go('maps', spot.map, {
    quest: ui.questId, objective: objectiveId, spot: [spot.x, spot.y, spot.z, spot.mine ? 'mine' : ''].filter(v => v !== '').join(','),
  });
  const miniMaps = createMiniMaps(app, el, showSpot);

  // The way to the named exit of an extract step, on each map that has it.
  function exits(step) {
    const spots = step.type === 'extract' ? step.spots.filter(spot => !spot.mine) : [];
    return spots.map(spot => ({
      label: spots.length === 1 ? 'Show on map' : `Show on ${step.maps.find(m => m.map === spot.map)?.name ?? spot.map}`,
      open: () => showSpot(spot, step.objectiveId),
    }));
  }

  function dropCards() {
    for (const card of cards.values()) card.destroy();
    cards.clear();
    order = '';
    fill(list);
  }

  async function load() {
    const id = ui.questId;
    const mine = ++token;
    ui.stale = false;
    try {
      const guide = await app.call('guide.get', { id });
      if (mine !== token) return;
      ui.guide = guide;
      ui.error = null;
    } catch (error) {
      if (mine !== token) return;
      if (ui.guide) {
        app.toast(`Could not refresh the guide: ${error.message}`, { kind: 'error' });
        return;
      }
      ui.error = error.message;
    }
    render();
  }

  // Keeps the keyboard where it was while parts of the panel are made anew. A counter that has gone with its
  // block folding hands the keyboard to the row's tick.
  function keepFocus(change) {
    const focused = el.contains(document.activeElement) ? document.activeElement : null;
    const key = focused?.dataset.focus;
    change();
    if (!focused || (focused.isConnected && document.activeElement === focused)) return;
    const find = name => (name ? el.querySelector(`[data-focus="${CSS.escape(name)}"]`) : null);
    const target = focused.isConnected ? focused : find(key) ?? find(key?.replace(/:(minus|plus)$/, ''));
    target?.focus({ preventScroll: true });
  }

  async function tick(step, done, count, blockKey) {
    if (ui.busy.has(step.id)) return;
    const questId = ui.questId;
    ui.busy.add(step.id);
    if (done) opened.delete(blockKey); // a finished block folds, also one opened before
    render();
    try {
      await app.call('objectives.set', { questId, objectiveId: step.id, done, count });
    } catch (error) {
      app.toast(`Not saved: ${error.message}`, { kind: 'error' });
    }
    ui.busy.delete(step.id);
    if (ui.questId === questId) await load();
  }

  function fold(key) {
    if (!opened.delete(key)) opened.add(key);
    render();
  }

  function createCard(block) {
    const view = createBlock();
    const mapBox = h('div', { class: 'qblock-maps' });
    const info = h('div', { class: 'qblock-info' });
    const tools = block.steps.map(() => createStepTools(app, { questId: () => ui.questId, drafts }));
    // in a block of two, what was added says which of the two it belongs to
    const parts = block.steps.map((step, i) => h('div', { class: 'qpart' },
      block.steps.length > 1 ? h('span', { class: 'qneed-label' }, i ? 'Hand over' : 'Find') : null,
      tools[i].el));
    view.body.append(mapBox, h('div', { class: 'qblock-detail' }, info, parts));
    const minis = block.steps.map(() => ({ spots: '', mini: null }));

    return {
      el: view.el,
      update(next, number, maps) {
        const steps = next.steps;
        const key = `block:${ui.questId}:${next.key}`;
        const done = steps.every(step => step.done);
        const closed = done && !opened.has(key) && !tools.some((tool, i) => tool.busy(steps[i].id));
        const content = blockContent(steps, { opened, exits: steps.flatMap(exits) });
        view.update({
          number,
          done,
          closed,
          key,
          onFold: () => fold(key),
          made: steps.map((step, i) => stepRow(step, {
            number,
            focus: `step:${step.id}`,
            tick: (nextDone, count) => tick(step, nextDone, count, key),
            busy: ui.busy.has(step.id),
            closed,
            chip: mapWords(step, maps),
            tags: tagsOf(step, i === 0 && content.fir),
            marks: closed ? marksOf(step) : [],
            actions: tools[i].actions,
            picture: closed ? null : content.pictures.get(step.id),
            slot: !closed && content.pictures.size > 0,
          })),
        });

        let redrawn = false;
        minis.forEach((entry, i) => {
          const spots = closed || !steps[i].spots.length ? '' : JSON.stringify([maps.size > 1, steps[i].spots]);
          if (spots === entry.spots) return;
          entry.spots = spots;
          entry.mini?.destroy();
          entry.mini = spots ? miniMaps.create(steps[i], { named: maps.size > 1 }) : null;
          redrawn = true;
        });
        if (redrawn) fill(mapBox, minis.map(entry => entry.mini?.el));

        const unmarked = steps.some(step => PLACES.has(step.type) && step.source === 'data' && !step.spots.length);
        fill(info,
          unmarked ? h('p', { class: 'hint' }, 'The data does not mark this place.') : null,
          content.lines,
          keyLines(steps),
          content.conditions,
          tipList(unique(steps.flatMap(step => step.tips), tip => tip.text)));
        tools.forEach((tool, i) => tool?.update(steps[i]));
      },
      destroy() {
        for (const entry of minis) entry.mini?.destroy();
      },
    };
  }

  function renderKit(guide) {
    const choices = name => (guide.choices ?? []).filter(choice => choice.list === name);
    // a long list is the pictures alone, each with its name on hover: the steps name every one of them
    const group = (title, items, name) => {
      const long = items.length > NAMED_AT_ONCE && items.every(item => !(item.count > 1));
      return items.length || choices(name).length
        ? h('section', { class: `guide-kit-block${long ? ' pictures' : ''}` },
          h('h3', null, long ? `${title} (${items.length})` : title),
          items.length ? itemList(items) : null,
          choices(name).map(choice => itemLine('Any one of', someItems(choice.items, true))))
        : null;
    };
    fill(kit,
      group('Bring into raid', guide.bring, 'bring'),
      group('Keys', guide.keys, ''),
      group('The trader gives you', guide.given ?? [], ''));
    fill(handIn, group('Hand in', guide.handIn, 'handIn'));
  }

  function render() {
    keepFocus(() => {
      const guide = ui.guide;
      if (!guide) {
        fill(state, ui.error ? errorState('Could not load the guide', ui.error, () => { ui.error = null; render(); load(); }) : loadingState('Loading the guide…'));
        fill(el, state, footer);
        return;
      }
      if (footer.parentNode !== bottom) bottom.append(footer);
      if (layout.parentNode !== el) fill(el, layout);
      const notes = [removedNote(guide.removed, ui.status), borrowedNote(guide.otherMode)].filter(Boolean);
      borrowed.hidden = !notes.length;
      fill(borrowed, notes);

      const warnings = beforeStart(guide, { opening: NOT_STARTED.has(ui.status) });
      before.hidden = !warnings.length;
      fill(before, warnings.length ? [h('h3', null, 'Before you start'), warnings] : null);

      missing.hidden = !guide.missing || !guide.steps.length;
      fill(missing, guide.missing ? [icon('question'), h('span', null, guide.missing)] : null);
      renderKit(guide);
      fill(about, tipList(guide.tips));
      whole.update({ objectiveId: null, type: null, done: false, source: 'data', spots: [], note: guide.note, pictures: guide.pictures });

      const steps = guide.steps.map(step => ({ ...step, id: step.objectiveId }));
      const blocks = stepBlocks(steps);
      const maps = questMaps(steps, ui.rowMaps);
      const signature = JSON.stringify(blocks.map(block => block.key));
      if (signature !== order) {
        dropCards();
        order = signature;
        for (const block of blocks) {
          const card = createCard(block);
          cards.set(block.key, card);
          list.append(card.el);
        }
      }
      blocks.forEach((block, index) => cards.get(block.key)?.update(block, index + 1, maps));
      if (!blocks.length) {
        fill(list, h('li', null, emptyState({ iconName: 'quests', title: 'No steps', text: guide.missing ?? 'Nothing is known about what this quest asks for.' })));
        order = '';
      }
    });
  }

  app.on('guide.changed', ({ questId }) => {
    if (questId !== ui.questId) return;
    if (el.hidden) ui.stale = true;
    else load();
  });

  return {
    el,
    /** Shows the guide of a quest, loading it when it is another one or no longer current. */
    show(questId, status = null, rowMaps = []) {
      el.hidden = false;
      const changed = status !== ui.status || JSON.stringify(rowMaps) !== JSON.stringify(ui.rowMaps);
      ui.status = status;
      ui.rowMaps = rowMaps;
      if (questId !== ui.questId) {
        ui.questId = questId;
        ui.guide = null;
        ui.error = null;
        ui.busy.clear();
        whole.reset();
        dropCards();
        el.scrollTop = 0;
        render();
        load();
      } else if (ui.stale || !ui.guide) {
        load();
      } else if (changed) {
        render();
      }
    },
    hide() { el.hidden = true; },
    /** What the player has opened and folded, to come back to. */
    opened: () => [...opened],
    reopen(keys) {
      opened.clear();
      for (const key of keys) opened.add(key);
      if (ui.guide) render();
    },
    /** The data or the progress has changed. */
    refresh() {
      if (!ui.questId) return;
      if (el.hidden) ui.stale = true;
      else load();
    },
    /** No quest is selected any more. */
    clear() {
      token += 1;
      ui.questId = null;
      ui.guide = null;
      ui.error = null;
      dropCards();
      fill(el);
      el.hidden = true;
    },
    /** What follows the steps: the quest's place among the others and its rewards. */
    setFooter(content) {
      fill(footer, content);
    },
  };
}
