// What decides whether a step counts, beyond what its text says: weapons and their parts, gear, distance, the
// exit and the like. A long list of things opens on demand and stays open when the panel is drawn again.
import { h } from '../dom.js';
import { icon } from '../icons.js';
import { itemIcon, itemTile } from './items.js';

const AT_ONCE = 6; // a list this long or shorter needs no asking
const COMPARE = { '>=': 'at least', '<=': 'at most' };

const tiles = items => h('ul', { class: 'item-row guide-items' }, items.map(item => itemTile(item)));
const line = (...content) => h('div', { class: 'condition-line' }, ...content);

// The button that opens a long list, and the list, which is only built when it is first wanted.
function longList(key, items, opened) {
  const list = h('div', { class: 'condition-list', hidden: true });
  const button = h('button', { type: 'button', class: 'link', dataset: { focus: `list:${key}` } });
  const show = open => {
    if (open && !list.childElementCount) list.append(tiles(items));
    list.hidden = !open;
    button.setAttribute('aria-expanded', String(open));
    button.textContent = open ? 'Hide the list' : `Show all ${items.length}`;
  };
  button.addEventListener('click', () => {
    if (!opened.delete(key)) opened.add(key);
    show(opened.has(key));
  });
  show(opened.has(key));
  return { button, list };
}

function condition({ kind, text, items }, key, { opened, exits }) {
  const long = items.length > AT_ONCE ? longList(key, items, opened) : null;
  const links = kind === 'exit' ? (exits ?? []).map((exit, index) => h('button', {
    type: 'button', class: 'link', dataset: { focus: `exit:${key}:${index}` }, onclick: exit.open,
  }, icon('maps'), exit.label)) : null;
  return h('li', { class: `condition ${kind}` },
    line(items.length === 1 ? itemIcon(items[0], 'small') : null, h('span', null, text), long?.button, links),
    items.length > 1 && !long ? tiles(items) : null,
    long?.list);
}

// A build's weapon and parts are said here, so the step's list of items is left out where there is one.
function weaponBuild({ weapon, needs, needsAnyOf, specs }) {
  const any = needsAnyOf.map(group => `any ${group.toLowerCase()}`).join(' and ');
  return h('li', { class: 'condition build' },
    line(h('span', null, 'Build'), tiles([weapon])),
    needs.length ? [line(h('span', null, needs.length === 1 ? 'Fit this' : 'Fit all of these')), tiles(needs)] : null,
    any ? line(h('span', null, needs.length ? `Also fit ${any}` : `Fit ${any}`)) : null,
    specs.length
      ? [line(h('span', null, 'The finished weapon')), h('dl', { class: 'condition-specs' }, specs.map(spec => h('div', null,
        h('dt', null, spec.name), h('dd', null, `${COMPARE[spec.compare] ?? spec.compare} ${spec.value}`))))]
      : null);
}

/**
 * The conditions of a step or objective, null when it has none. `key` names the step, `opened` keeps which
 * lists are open, `exits` are the buttons of a named exit: { label, open }.
 */
export function conditionList(step, key, { opened, exits = null }) {
  const list = step.conditions ?? [];
  if (!list.length && !step.build) return null;
  return h('ul', { class: 'conditions', 'aria-label': 'What makes it count' },
    list.map((entry, index) => condition(entry, `${key}:${index}`, { opened, exits })),
    step.build ? weaponBuild(step.build) : null);
}
