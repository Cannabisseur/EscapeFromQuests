// The GUIDE tab of the wiki screen: the app's own guide to one quest, its steps as numbered cards.
// Cards are updated in place, so the scroll position, the keyboard and the small maps stay put.
import { fill, h } from '../dom.js';
import { typeKey, typeName } from '../format.js';
import { icon } from '../icons.js';
import { go } from '../router.js';
import { beforeStart, borrowedNote, removedNote } from '../ui/before.js';
import { conditionList } from '../ui/conditions.js';
import { emptyState, errorState, loadingState } from '../ui/states.js';
import { itemTile } from '../ui/items.js';
import { createMiniMaps } from './mini-maps.js';
import { createStepTools } from './step-tools.js';

const SHOWN_ITEMS = 6; // of an "any one of" list
const ITEM_WORDS = {
  findItem: 'Find', findQuestItem: 'Find', giveItem: 'Hand over', giveQuestItem: 'Hand over', sellItem: 'Sell',
  buildWeapon: 'Build',
};
const NOT_STARTED = new Set(['locked', 'available']); // what opens the quest is still of use
// Steps that happen at one place, which the data either marks or does not.
const PLACES = new Set(['visit', 'plantItem', 'plantQuestItem', 'mark', 'findQuestItem', 'useItem']);
// In a raid, but on whichever map. A step at one place with no map is not one: the data just names none.
const ANYWHERE = new Set(['shoot', 'findItem', 'extract', 'experience']);

const itemRow = items => h('ul', { class: 'item-row guide-items' }, items.map(item => itemTile(item)));

const line = (label, content) => h('div', { class: 'guide-need' }, h('span', { class: 'guide-label' }, label), content);

function some(items, any) {
  const shown = any ? items.slice(0, SHOWN_ITEMS) : items;
  return [itemRow(shown), items.length > shown.length ? h('p', { class: 'hint' }, `and ${items.length - shown.length} more`) : null];
}

export function tipList(tips) {
  if (!tips?.length) return null;
  return h('ul', { class: 'guide-tips', 'aria-label': 'Tips' }, tips.map(tip => h('li', null,
    icon('info'),
    h('span', null, tip.text, tip.checked ? null : h('span', { class: 'guide-unchecked' }, 'not checked')))));
}

export function createGuideView(app) {
  const ui = { questId: null, status: null, guide: null, error: null, stale: false, busy: new Set() };
  const cards = new Map(); // objective id -> card
  const opened = new Set(); // long lists the player has opened
  const drafts = new Map(); // "quest:step" -> a note typed and not saved yet
  app.holdsUnsaved(() => drafts.size > 0);
  let order = '';
  let token = 0;
  // a quest from the guides that is not in the logs: nothing of it can be ticked or kept
  const readOnly = () => ui.status === 'notSeen';

  const el = h('div', { class: 'wiki-guide', role: 'tabpanel', 'aria-label': 'Guide', hidden: true, tabindex: '-1' });
  const borrowed = h('div', { class: 'guide-from', hidden: true });
  const before = h('section', { class: 'guide-before', 'aria-label': 'Before you start', hidden: true });
  const missing = h('p', { class: 'guide-missing', role: 'note', hidden: true });
  const kit = h('div', { class: 'guide-kit' });
  const about = h('div', { class: 'guide-about' });
  const list = h('ol', { class: 'guide-steps' });
  const footer = h('div', { class: 'guide-footer' });
  const state = h('div', { class: 'guide-state' });
  const whole = createStepTools(app, { questId: () => ui.questId, drafts }); // the quest's own note and pictures

  const showSpot = (spot, objectiveId) => go('maps', spot.map, {
    quest: ui.questId, objective: objectiveId, spot: [spot.x, spot.y, spot.z, spot.mine ? 'mine' : ''].filter(v => v !== '').join(','),
  });
  const maps = createMiniMaps(app, el, showSpot);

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

  // Keeps the keyboard where it was while parts of the panel are made anew.
  function keepFocus(change) {
    const focused = el.contains(document.activeElement) ? document.activeElement : null;
    const key = focused?.dataset.focus;
    change();
    if (key && !focused.isConnected) el.querySelector(`[data-focus="${CSS.escape(key)}"]`)?.focus({ preventScroll: true });
  }

  async function tick(step, done, count) {
    if (ui.busy.has(step.objectiveId)) return;
    const questId = ui.questId;
    ui.busy.add(step.objectiveId);
    render();
    try {
      await app.call('objectives.set', { questId, objectiveId: step.objectiveId, done, count });
    } catch (error) {
      app.toast(`Not saved: ${error.message}`, { kind: 'error' });
    }
    ui.busy.delete(step.objectiveId);
    if (ui.questId === questId) await load();
  }

  function stepBar(step, number) {
    const task = [
      h('span', { class: 'guide-step-type', title: typeName(step.type) }, icon(typeKey(step.type))),
      h('span', { class: 'guide-step-text' },
        h('span', { class: 'visually-hidden' }, `Step ${number}: `),
        step.text,
        step.optional ? h('span', { class: 'optional' }, 'optional') : null,
        step.foundInRaid ? h('span', { class: 'optional' }, 'found in raid') : null,
        step.source === 'screenshot' ? h('span', { class: 'optional' }, 'read from a screenshot') : null,
        step.source === 'guides' ? h('span', { class: 'optional' }, step.confirmed ? 'from guides' : 'from guides, not confirmed') : null),
    ];
    if (readOnly()) return [h('span', { class: 'guide-number' }, number), h('div', { class: 'guide-step-main plain' }, task)];
    const { done, count, target } = step;
    const busy = ui.busy.has(step.objectiveId);
    const counted = target !== null && target !== undefined;
    return [
      h('span', { class: 'guide-number' }, number),
      h('button', {
        type: 'button', class: 'guide-step-main focus-inset', 'aria-pressed': done, 'aria-disabled': busy ? 'true' : null,
        dataset: { focus: `step:${step.objectiveId}` },
        onclick: () => tick(step, !done, counted ? (done ? 0 : target) : null),
        title: done ? 'Ticked. Press to undo.' : 'Press to tick as done.',
      },
      task,
      h('span', { class: 'tick' }, done ? icon('check') : null, h('span', { class: 'visually-hidden' }, done ? 'done' : 'not done'))),
      counted
        ? h('span', { class: 'stepper', role: 'group', 'aria-label': 'How many are done' },
          h('button', {
            type: 'button', class: 'step', 'aria-label': 'One less', 'aria-disabled': busy || (count ?? 0) <= 0 ? 'true' : null,
            dataset: { focus: `step:${step.objectiveId}:minus` },
            onclick: () => { if ((count ?? 0) > 0) tick(step, false, (count ?? 0) - 1); },
          }, icon('minus')),
          h('span', { class: 'count', 'aria-live': 'polite' }, `${count ?? 0} / ${target}`),
          h('button', {
            type: 'button', class: 'step', 'aria-label': 'One more', 'aria-disabled': busy || (count ?? 0) >= target ? 'true' : null,
            dataset: { focus: `step:${step.objectiveId}:plus` },
            onclick: () => { if ((count ?? 0) < target) tick(step, (count ?? 0) + 1 >= target, (count ?? 0) + 1); },
          }, icon('plus')))
        : null,
    ];
  }

  // Where the step is: its maps, then what the data does not know about it.
  function where(step) {
    const names = step.maps.map(map => map.name).join(' or ');
    const text = names || (ANYWHERE.has(step.type) && step.source === 'data' ? 'Any map' : '');
    return [
      text ? h('p', { class: 'guide-where' }, icon('maps'), h('span', null, text)) : null,
      !step.spots.length && PLACES.has(step.type) && step.source === 'data'
        ? h('p', { class: 'hint' }, 'The data does not mark this place.')
        : null,
    ];
  }

  function needs(step) {
    const out = [];
    if (step.bring.length) out.push(line(step.anyItem && step.bring.length > 1 ? 'Bring any of' : 'Bring', some(step.bring, step.anyItem)));
    // a weapon build says its weapon and parts among the conditions
    if (step.items?.length && !step.build) {
      const word = ITEM_WORDS[step.type] ?? 'Item';
      out.push(line(step.anyItem && step.items.length > 1 ? `${word} any of` : word, some(step.items, step.anyItem)));
    }
    const groups = step.keyGroups?.length ? step.keyGroups : step.keys.map(key => [key]);
    for (const group of groups) out.push(line(group.length > 1 ? 'One of these keys' : 'Key', itemRow(group)));
    return out;
  }

  function createCard(step) {
    const bar = h('div', { class: 'guide-step-bar' });
    const info = h('div', { class: 'guide-step-info' });
    const own = readOnly() ? null : createStepTools(app, { questId: () => ui.questId, drafts });
    const body = h('div', { class: 'guide-step-body' }, h('div', { class: 'guide-step-side' }, info, own?.el));
    const item = h('li', { class: 'guide-step' }, bar, body);
    let mini = null;
    let spots = '';
    return {
      el: item,
      update(next, number) {
        item.classList.toggle('done', next.done);
        fill(bar, stepBar(next, number));
        const key = JSON.stringify(next.spots);
        if (key !== spots) {
          spots = key;
          mini?.destroy();
          mini?.el.remove();
          mini = next.spots.length ? maps.create(next) : null;
          if (mini) body.prepend(mini.el);
          body.classList.toggle('with-map', Boolean(mini));
        }
        fill(info, where(next), conditionList(next, next.objectiveId, { opened, exits: exits(next) }), needs(next), tipList(next.tips));
        own?.update(next);
        body.hidden = !own && !mini && !info.childElementCount;
      },
      destroy() { mini?.destroy(); },
    };
  }

  function renderKit(guide) {
    const choices = name => (guide.choices ?? []).filter(choice => choice.list === name);
    const block = (title, items, list) => (items.length || choices(list).length
      ? h('section', { class: 'guide-kit-block' }, h('h3', null, title),
        items.length ? itemRow(items) : null,
        choices(list).map(choice => line('Any one of', some(choice.items, true))))
      : null);
    fill(kit,
      block('Bring into raid', guide.bring, 'bring'),
      block('Keys', guide.keys, ''),
      block('Hand in', guide.handIn, 'handIn'),
      block('The trader gives you', guide.given ?? [], ''));
  }

  function render() {
    keepFocus(() => {
      const guide = ui.guide;
      if (!guide) {
        fill(state, ui.error ? errorState('Could not load the guide', ui.error, () => { ui.error = null; render(); load(); }) : loadingState('Loading the guide…'));
        fill(el, state, footer);
        return;
      }
      if (list.parentNode !== el) fill(el, borrowed, before, missing, kit, about, whole.el, list, footer);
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
      whole.el.hidden = readOnly();
      if (!readOnly()) {
        whole.update({ objectiveId: null, type: null, done: false, source: 'data', spots: [], note: guide.note, pictures: guide.pictures });
      }

      const ids = JSON.stringify(guide.steps.map(step => step.objectiveId));
      if (ids !== order) {
        dropCards();
        order = ids;
        for (const step of guide.steps) {
          const card = createCard(step);
          cards.set(step.objectiveId, card);
          list.append(card.el);
        }
      }
      guide.steps.forEach((step, index) => cards.get(step.objectiveId)?.update(step, index + 1));
      if (!guide.steps.length) {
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
    show(questId, status = null) {
      el.hidden = false;
      const changed = status !== ui.status;
      ui.status = status;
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
