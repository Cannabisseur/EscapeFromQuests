// What a pin says: the popup that opens when it is clicked, and the card under a resting pointer.
import { h } from '../dom.js';
import { icon } from '../icons.js';
import { floorsOf } from '../projection.js';
import { go } from '../router.js';
import { KINDS, SIDE_WORDS } from './filters.js';
import { pinPictures } from './pictures.js';
import { upperFloors } from './lists.js';
import { WORK_WORDS, workOf } from './work.js';

const pinIcon = pin => workOf(pin) ?? pin.kind;
const pinWhat = pin => (workOf(pin) ? `Quest: ${WORK_WORDS[workOf(pin)]}` : KINDS.find(k => k.id === pin.kind)?.one ?? 'Pin');

const head = pin => [
  h('p', { class: 'popup-kind' }, icon(pinIcon(pin)), h('span', null, pin.mine ? 'Your saved spot' : pinWhat(pin))),
  h('p', { class: 'popup-title' }, pin.title),
];
const plain = text => (text ? h('p', { class: 'popup-sub' }, text) : null);

/** `detail` is the map's answer of maps.get; `openQuest(id)` shows the quest; `removeSpot(id)` takes a saved spot away. */
export function pinPopup(pin, detail, openQuest, removeSpot) {
  const floors = upperFloors(pin, detail.floors);
  return h('div', { class: 'pin-popup' },
    head(pin),
    plain(pin.subtitle),
    pin.kind === 'extract' && !pin.faction ? plain('Side not known') : null,
    floors.length ? plain(`Floor: ${floors.join(', ')}`) : null,
    pin.questId
      ? h('button', { type: 'button', class: 'btn small', onclick: () => openQuest(pin.questId) }, icon('quests'), 'Open quest')
      : null,
    pin.kind === 'story'
      ? h('button', { type: 'button', class: 'btn small', onclick: () => go('quests', '', { tab: 'story', start: pin.id }) }, icon('story'), 'Open chapter')
      : null,
    pin.mine && removeSpot && pin.id.startsWith('spot:')
      ? h('button', { type: 'button', class: 'btn small', onclick: () => removeSpot(pin.id.slice(5)) }, icon('cross'), 'Remove spot')
      : null);
}

/**
 * Everything about an objective, a short form otherwise. `questDetail(id)` gives the answer of
 * quests.get, or null while it is asked for; `traderOf(id)` gives the trader's name.
 */
export function pinCard(pin, detail, { questDetail, traderOf, fromYou = () => null, picturesOf = () => [], shots = [] }) {
  const floors = detail.floors;
  const placed = (pin.x ?? null) !== null || (pin.y ?? null) !== null;
  const on = !placed ? [] : pin.kind === 'objective' && floors.length > 1
    ? floorsOf(pin, floors).map(id => floors.find(f => f.id === id).name)
    : upperFloors(pin, floors);
  const line = (label, text) => (text ? h('p', { class: 'popup-sub' }, h('span', { class: 'popup-label' }, `${label}: `), text) : null);
  const floor = line('Floor', on.join(', '));
  if (pin.kind === 'extract') {
    const [, ...conditions] = (pin.subtitle ?? '').split(' · ');
    return [head(pin), line('Used by', SIDE_WORDS[pin.faction] ?? 'side not known'), conditions.map(plain), floor];
  }
  if (pin.kind === 'btr') return [head(pin), line('From your last screenshot', fromYou(pin)), plain('The BTR stops here on its round. Where it is now is not known.')];
  if (pin.kind !== 'objective') {
    return [head(pin), pin.subtitle === 'Transit' ? null : plain(pin.subtitle), floor,
      pin.kind === 'story' || pin.kind === 'key' ? pinPictures(pin, detail, { shots }) : null];
  }

  const quest = questDetail(pin.questId);
  const objective = quest?.objectives.find(o => o.id === pin.objectiveId);
  const items = objective?.items ?? [];
  const names = items.slice(0, 6).map(item => (item.count > 1 ? `${item.name} x${item.count}` : item.name)).join(', ')
    + (items.length > 6 ? ` and ${items.length - 6} more` : '');
  // A locked door on this map that this objective (or the quest as a whole) needs; where there is
  // none for this objective, the quest's own list of keys, named as the quest's.
  const doors = detail.pins.filter(p => p.kind === 'key' && p.questId === pin.questId);
  // (a key pin names only the first objective behind its door; the objective's own pin list names all)
  const here = [...new Set(doors.filter(p => !p.objectiveId || objective?.pinIds.includes(p.id)).map(p => p.title))];
  return [
    head(pin),
    line('Trader', traderOf(pin.questId)),
    plain(pin.subtitle),
    floor,
    objective?.target > 1 ? line('Count', `${objective.count ?? 0} of ${objective.target}`) : null,
    items.length ? line(items.length === 1 ? 'Item' : objective.anyItem ? 'Any of' : 'All of', names) : null,
    objective?.foundInRaid ? plain('Must be found in raid') : null,
    here.length ? line('Key', here.join(', ')) : null,
    !here.length && quest?.requiredKeys.length ? line('Keys for this quest', quest.requiredKeys.map(k => k.name).join(', ')) : null,
    pinPictures(pin, detail, { pictures: picturesOf(pin), shots, items }),
  ];
}
