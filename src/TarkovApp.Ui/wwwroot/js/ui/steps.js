// A quest's steps as one column of numbered blocks, drawn alike in the guide and in the quest list. A step
// is one calm row: tick, type, text, and the count right after it. Each fact is said once.
import { fill, h } from '../dom.js';
import { typeKey, typeName } from '../format.js';
import { icon } from '../icons.js';
import { conditionList } from './conditions.js';
import { itemIcon, itemTile } from './items.js';

const SHOWN_ITEMS = 6; // of an "any one of" list
const ITEM_WORDS = {
  findItem: 'Find', findQuestItem: 'Find', giveItem: 'Hand over', giveQuestItem: 'Hand over', sellItem: 'Sell',
  buildWeapon: 'Build',
};
// In a raid, but on whichever map. A step at one place with no map is not one: the data just names none.
const ANYWHERE = new Set(['shoot', 'findItem', 'extract', 'experience']);
const NOT_A_MAP = 'ground-zero-tutorial'; // a variant of Ground Zero, not a place of its own

const mapsOf = step => (step.maps ?? []).filter(m => m.map !== NOT_A_MAP);

/** The maps of a quest: its own (`rowMaps`) and those of its steps. */
export function questMaps(steps, rowMaps = []) {
  return new Set([...rowMaps, ...steps.flatMap(step => step.maps ?? [])].map(m => m.map).filter(map => map !== NOT_A_MAP));
}

/** The map words of a step, '' where the head of the quest already says it all. */
export function mapWords(step, maps) {
  if (!maps.size) return '';
  const names = mapsOf(step).map(m => m.name);
  if (names.length) return maps.size > 1 ? names.join(' or ') : '';
  return ANYWHERE.has(step.type) && (step.source ?? 'data') === 'data' ? 'Any map' : '';
}

const unique = (list, keyOf) => [...new Map(list.map(entry => [keyOf(entry), entry])).values()];

export const itemLine = (label, content) => h('div', { class: 'qneed' }, h('span', { class: 'qneed-label' }, label), content);

export const itemList = items => h('ul', { class: 'item-row guide-items' }, items.map(item => itemTile(item, undefined, { brief: true })));

/** The tiles of a list; of a long "any one of" list only the first few. */
export function someItems(items, any) {
  const some = any ? items.slice(0, SHOWN_ITEMS) : items;
  return [itemList(some), items.length > some.length ? h('span', { class: 'hint' }, `and ${items.length - some.length} more`) : null];
}

/**
 * What the steps of a block say under their rows, each thing once:
 * - pictures: step id -> the things its text already names, drawn as pictures in the row
 * - fir: whether "found in raid" still needs saying, no text having said it
 * - lines: the things that need a name of their own
 * - conditions: what makes it count, or null
 * `opened` keeps which long lists are open; `exits` are the buttons of a named exit.
 */
export function blockContent(steps, { opened, exits = null }) {
  const text = steps.map(step => step.text).join('\n').toLowerCase();
  const counted = steps.some(step => step.target > 1);
  const pictures = new Map();
  const lines = [];
  const said = new Set(); // lists already said, so that a hand over does not repeat what was found
  for (const step of steps) {
    const lists = [['Bring', step.bring ?? []], [ITEM_WORDS[step.type] ?? 'Item', step.build ? [] : step.items ?? []]];
    for (const [word, items] of lists) {
      const key = items.map(item => item.id).sort().join(' ');
      if (!items.length || said.has(key)) continue;
      said.add(key);
      // the counter says how many; a thing named in the text only needs its picture
      const shown = items.map(item => (counted ? { ...item, count: 1 } : item));
      const [one] = shown;
      if (shown.length === 1 && !(one.count > 1) && text.includes(String(one.name).toLowerCase())) {
        const picture = h('span', { class: 'qrow-picture', title: word === 'Bring' ? `Bring: ${one.name}` : one.name }, itemIcon(one, 'tiny'));
        pictures.set(step.id, [...(pictures.get(step.id) ?? []), picture]);
        continue;
      }
      const any = Boolean(step.anyItem) && shown.length > 1;
      lines.push(itemLine(any ? `${word} any of` : word, someItems(shown, any)));
    }
  }
  const fir = steps.some(step => step.foundInRaid) && !/\bin[ -]raid\b/.test(text);
  const conditions = unique(steps.flatMap(step => step.conditions ?? []), entry => JSON.stringify(entry));
  const build = steps.find(step => step.build)?.build ?? null;
  return { pictures, fir, lines, conditions: conditionList({ conditions, build }, steps[0].id, { opened, exits }) };
}

/**
 * One step as a row. `tick(done, count)` is null where nothing can be ticked. `focus` names the row for the
 * keyboard: the tick keeps it, the counter's buttons add ":minus" and ":plus". `closed` is the quiet line of
 * a finished block.
 */
export function stepRow(step, { number, focus, tick, busy = false, closed = false, chip = '', tags = [], marks = [], actions = null, picture = null, slot = false }) {
  const { done, count, target } = step;
  const counted = target !== null && target !== undefined;
  const label = [
    tick ? h('span', { class: 'qrow-box', 'aria-hidden': 'true' }, done ? icon('check') : null) : null,
    h('span', { class: 'qrow-type', title: typeName(step.type) }, icon(typeKey(step.type))),
    picture?.length ? h('span', { class: 'qrow-item', 'aria-hidden': 'true' }, picture)
      : slot ? h('span', { class: 'qrow-item', 'aria-hidden': 'true' }) : null,
    h('span', { class: 'qrow-text' },
      h('span', { class: 'visually-hidden' }, `Step ${number}: `),
      chip ? h('span', { class: 'qrow-map' }, chip, h('span', { class: 'visually-hidden' }, ': ')) : null,
      step.text,
      tags,
      marks),
  ];
  const main = tick
    ? h('button', {
      type: 'button', class: 'qrow-main focus-inset', 'aria-pressed': done, 'aria-disabled': busy ? 'true' : null,
      dataset: { focus },
      title: closed ? `${step.text} (ticked, press to undo)` : done ? 'Ticked. Press to undo.' : 'Press to tick as done.',
      onclick: () => tick(!done, counted ? (done ? 0 : target) : null),
    }, label, h('span', { class: 'visually-hidden' }, done ? ' done' : ' not done'))
    : h('div', { class: 'qrow-main plain' }, label, done ? h('span', { class: 'visually-hidden' }, ' done') : null);
  const change = (by, name, iconName, possible) => h('button', {
    type: 'button', class: 'step', 'aria-label': name, 'aria-disabled': busy || !possible ? 'true' : null,
    dataset: { focus: `${focus}:${by > 0 ? 'plus' : 'minus'}` },
    onclick: () => { if (possible) tick((count ?? 0) + by >= target, (count ?? 0) + by); },
  }, icon(iconName));
  const stepper = tick && !closed && target > 1
    ? h('span', { class: 'stepper', role: 'group', 'aria-label': 'How many are done' },
      change(-1, 'One less', 'minus', (count ?? 0) > 0),
      h('span', { class: 'count', 'aria-live': 'polite' }, `${count ?? 0} / ${target}`),
      change(1, 'One more', 'plus', (count ?? 0) < target))
    : null;
  return h('div', { class: `qrow${done ? ' done' : ''}` }, main, stepper, closed ? null : actions);
}

/**
 * The numbered box that holds a block's rows and, under them, its `body`, which the caller fills.
 * A finished block can be folded to its rows and opened again.
 */
export function createBlock() {
  const number = h('span', { class: 'qblock-number', 'aria-hidden': 'true' });
  const rows = h('div', { class: 'qblock-rows' });
  const side = h('div', { class: 'qblock-side' });
  const body = h('div', { class: 'qblock-body' });
  const el = h('li', { class: 'qblock' }, number, rows, side, body);
  return {
    el,
    body,
    update({ number: at, made, done, closed, key, onFold }) {
      el.classList.toggle('done', done);
      el.classList.toggle('closed', closed);
      el.classList.toggle('pair', made.length > 1);
      number.textContent = String(at);
      fill(rows, made);
      fill(side, done ? h('button', {
        type: 'button', class: 'qblock-fold focus-inset', 'aria-expanded': !closed, 'aria-label': `Details of step ${at}`,
        title: closed ? 'Show in full' : 'Fold away', dataset: { focus: `fold:${key}` }, onclick: onFold,
      }, icon(closed ? 'down' : 'up')) : null);
      body.hidden = closed;
    },
  };
}
