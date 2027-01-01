// The part of a quest row that opens in place: picture and facts, objectives to tick, items,
// rewards and the manual status.
import { h, image, safeWikiUrl } from '../dom.js';
import { formatDate, formatDateTime, typeKey, typeName } from '../format.js';
import { icon } from '../icons.js';
import { href } from '../router.js';
import { beforeStart, borrowedNote, countedQuests, removedNote } from '../ui/before.js';
import { conditionList } from '../ui/conditions.js';
import { itemIcon, itemTile, rewardTile } from '../ui/items.js';

export const isNamed = quest => quest.known || (Boolean(quest.name) && !/^unknown quest/i.test(quest.name));
export const questName = quest => (isNamed(quest) ? quest.name : 'Unknown quest');
/** Probably gone from the game and nothing says otherwise: listed apart, in a closed group. */
export const isSetAside = quest => Boolean(quest.removed) && (quest.status === 'locked' || quest.status === 'available');
export const SET_ASIDE = 'Probably no longer in the game';

const STATUS_CHOICES = [
  [null, 'Automatic'],
  ['active', 'Active'],
  ['complete', 'Completed'],
  ['failed', 'Failed'],
  ['available', 'Available'],
  ['locked', 'Locked'],
];

export function statusLine(quest) {
  const since = quest.since ? formatDate(quest.since) : null;
  if (quest.source === 'manual') return `Set by you${since ? ` on ${since}` : ''}`;
  if (quest.source === 'log') {
    const verb = { active: 'Started', complete: 'Completed', failed: 'Failed' }[quest.status] ?? 'Seen';
    return `${verb}${since ? ` ${since}` : ''}, from your game logs`;
  }
  // active with no word from the logs or from you: a removed quest a screenshot showed
  if (quest.status === 'active') return `Seen${since ? ` ${since}` : ''} in your Tasks screenshot`;
  if (quest.removed) return 'Not in your logs.';
  return 'Not in your logs. Worked out from tarkov.dev\'s unlock rules.';
}

function requirementList(detail, handlers) {
  if (!detail.requirements.length) return h('p', { class: 'hint' }, 'No requirements listed.');
  return h('ul', { class: 'requirements' }, detail.requirements.map(requirement => {
    const [mark, word, cls] = requirement.met === true ? ['check', 'met', 'met']
      : requirement.met === false ? ['cross', 'not met', 'unmet'] : ['question', 'the app cannot check this', 'unknown'];
    return h('li', { class: cls },
      icon(mark),
      h('span', null, requirement.text, h('span', { class: 'req-word' }, word),
        countedQuests(requirement, (id, name) => h('button', {
          type: 'button', class: 'link', dataset: { focus: `req:${id}` }, onclick: () => handlers.open(id),
        }, name))),
      requirement.questId
        ? h('button', {
          type: 'button', class: 'link', dataset: { focus: `req:${requirement.questId}` },
          onclick: () => handlers.open(requirement.questId),
        }, 'Open')
        : null);
  }));
}

function gameProgress(row, handlers) {
  if (row.gameProgress) return `${Math.round(row.gameProgress.percent)}% in game, seen ${formatDateTime(row.gameProgress.seenAt)} in your Tasks screenshot`;
  if (row.status !== 'active') return null;
  return handlers.taskScreens
    ? 'Not seen. The logs do not record it; a screenshot of the Tasks screen would.'
    : 'Not known. The logs do not record it, and reading Tasks screenshots is off.';
}

function facts(row, handlers) {
  const progress = gameProgress(row, handlers);
  const level = [
    row.loyaltyLevel ? `loyalty level ${row.loyaltyLevel}` : null,
    row.minLevel ? `player level ${row.minLevel}` : null,
  ].filter(Boolean).join(', ');
  const where = row.maps.length ? row.maps.map(m => m.name).join(', ') : 'Any location';
  return h('dl', { class: 'facts' },
    h('dt', null, 'Trader'), h('dd', null, row.trader.name),
    h('dt', null, 'Type'), h('dd', null, typeName(row.type)),
    h('dt', null, 'Location'), h('dd', null, row.known || row.maps.length ? where : 'unknown'),
    level ? [h('dt', null, 'Unlocks at'), h('dd', null, level)] : null,
    h('dt', null, 'Status'), h('dd', null, statusLine(row)),
    progress ? [h('dt', null, 'Progress'), h('dd', null, progress)] : null);
}

function mapButtons(row, detail, handlers) {
  if (!row.maps.length) return null;
  const withPins = new Set(detail.objectives.filter(o => o.pinIds.length).flatMap(o => o.maps));
  return row.maps.slice(0, 4).map(map => h('button', {
    type: 'button', class: `btn${withPins.has(map.map) ? ' primary' : ''}`,
    dataset: { focus: `map:${map.map}` },
    onclick: () => handlers.showOnMap(map.map, null),
  }, icon('maps'), withPins.has(map.map) ? `Show pins on ${map.name}` : `Open ${map.name} map`));
}

function objective(objectiveData, row, handlers) {
  const { done, count, target } = objectiveData;
  const busy = handlers.busy.has(objectiveData.id);
  const set = (nextDone, nextCount) => handlers.tick(objectiveData, nextDone, nextCount);
  const counted = target !== null && target !== undefined;
  const mapName = objectiveData.maps.find(m => row.maps.some(r => r.map === m)) ?? objectiveData.maps[0];
  const items = objectiveData.items.slice(0, 6);
  const fromScreenshot = objectiveData.doneSource === 'screenshot';

  return h('li', { class: `objective${done ? ' done' : ''}` },
    h('div', { class: 'objective-bar' },
      h('button', {
        type: 'button', class: 'objective-main focus-inset', 'aria-pressed': done, 'aria-disabled': busy ? 'true' : null,
        dataset: { focus: `obj:${objectiveData.id}` },
        onclick: () => set(!done, counted ? (done ? 0 : target) : null),
        title: `${fromScreenshot ? 'Read from your Tasks screenshot. ' : ''}${done ? 'Ticked. Press to undo.' : 'Press to tick as done.'}`,
      },
      h('span', { class: 'objective-type', title: typeName(objectiveData.type) }, icon(typeKey(objectiveData.type))),
      h('span', { class: 'objective-text' },
        objectiveData.text,
        objectiveData.optional ? h('span', { class: 'optional' }, 'optional') : null,
        objectiveData.foundInRaid ? h('span', { class: 'optional' }, 'found in raid') : null),
      fromScreenshot ? h('span', { class: 'from-screenshot' }, icon('camera'), h('span', null, 'from screenshot')) : null,
      h('span', { class: 'tick' }, done ? icon('check') : null, h('span', { class: 'visually-hidden' }, done ? 'done' : 'not done'))),
      counted
        ? h('span', { class: 'stepper', role: 'group', 'aria-label': 'How many are done' },
          h('button', {
            type: 'button', class: 'step', 'aria-label': 'One less', 'aria-disabled': busy || (count ?? 0) <= 0 ? 'true' : null,
            dataset: { focus: `obj:${objectiveData.id}:minus` },
            onclick: () => { if ((count ?? 0) > 0) set(false, (count ?? 0) - 1); },
          }, icon('minus')),
          h('span', { class: 'count', 'aria-live': 'polite' }, `${count ?? 0} / ${target}`),
          h('button', {
            type: 'button', class: 'step', 'aria-label': 'One more', 'aria-disabled': busy || (count ?? 0) >= target ? 'true' : null,
            dataset: { focus: `obj:${objectiveData.id}:plus` },
            onclick: () => { if ((count ?? 0) < target) set((count ?? 0) + 1 >= target, (count ?? 0) + 1); },
          }, icon('plus')))
        : null,
      objectiveData.pinIds.length
        ? h('button', {
          type: 'button', class: 'pin-link', dataset: { focus: `obj:${objectiveData.id}:map` },
          onclick: () => handlers.showOnMap(mapName, objectiveData.id),
          title: 'Show this objective on the map',
        }, icon('maps'), h('span', null, 'On map'))
        : null),
    items.length && !objectiveData.build
      ? h('div', { class: 'objective-items' },
        h('span', { class: 'objective-items-label' },
          objectiveData.items.length === 1 ? 'Item:' : objectiveData.anyItem ? 'Any of:' : 'All of:'),
        h('ul', null, items.map(item => h('li', null, itemIcon(item, 'small'), h('span', { class: 'visually-hidden' }, item.name)))),
        objectiveData.items.length > 1
          ? h('span', { class: 'objective-items-label' }, objectiveData.items.length > items.length ? `and ${objectiveData.items.length - items.length} more` : '')
          : h('span', { class: 'objective-item-name' }, items[0].count > 1 ? `${items[0].name} x${items[0].count}` : items[0].name))
      : null,
    conditionList(objectiveData, objectiveData.id, { opened: handlers.opened }));
}

function section(title, content, extra) {
  return h('section', { class: 'detail-section' },
    h('div', { class: 'detail-section-head' }, h('h3', null, title), extra),
    content);
}

function statusControl(row, handlers) {
  const current = row.source === 'manual' ? row.status : null;
  return section('Status', h('div', { class: 'status-control' },
    h('div', { class: 'segmented', role: 'group', 'aria-label': 'Set the status yourself' },
      // a quest that is probably gone is never available, so that cannot be chosen
      STATUS_CHOICES.filter(([value]) => !(row.removed && value === 'available')).map(([value, label]) => h('button', {
        type: 'button',
        'aria-pressed': current === value,
        'aria-disabled': handlers.busy.has('status') ? 'true' : null,
        dataset: { focus: `status:${value ?? 'auto'}` },
        onclick: () => { if (current !== value) handlers.setStatus(value); },
      }, label))),
    h('p', { class: 'hint' }, 'Your change stays until you pick Automatic, which goes back to what the logs say.')));
}

const guideLink = row => h('a', { class: 'btn', href: href('wiki', row.id), dataset: { focus: 'guide' } }, icon('list'), 'Guide');

function unknownQuest(row, handlers) {
  const draft = handlers.nameDraft.get() ?? (isNamed(row) ? row.name : '');
  const input = h('input', {
    class: 'field', type: 'text', maxlength: '80', value: draft, placeholder: 'For example: the Skier parts quest',
    'aria-label': 'Name for this quest', dataset: { focus: `name:${row.id}` }, autocomplete: 'off',
  });
  input.addEventListener('input', () => handlers.nameDraft.set(input.value));
  return h('div', { class: 'detail' },
    h('p', { class: 'unknown-text' }, row.fromGuides
      ? 'tarkov.dev does not list this quest yet. Its guide is in our own words, from player guides, and the map has no pins for it.'
      : 'tarkov.dev does not list this quest, so there are no objectives, pictures or map pins. The logs give only the trader and when it started. You can give it a name to tell it apart.'),
    row.likelyNames.length ? h('div', { class: 'likely-names' },
      h('p', { class: 'hint' }, 'Going by what you have finished, it may be one of these. Pick one if the game calls it that.'),
      row.likelyNames.map(name => h('button', {
        type: 'button', class: 'btn small', 'aria-disabled': handlers.busy.has('name') ? 'true' : null,
        dataset: { focus: `likely:${row.id}:${name}` }, onclick: () => handlers.saveName(name),
      }, name))) : null,
    h('form', {
      class: 'name-form',
      // a name given by mistake is taken away with an empty one
      onsubmit: event => { event.preventDefault(); if (input.value.trim() || isNamed(row)) handlers.saveName(input.value.trim()); },
    }, input, h('button', { type: 'submit', class: 'btn primary', 'aria-disabled': handlers.busy.has('name') ? 'true' : null }, 'Save name')),
    facts(row, handlers),
    h('div', { class: 'detail-actions' }, guideLink(row)),
    statusControl(row, handlers));
}

export function questDetail(row, detail, handlers) {
  if (!row.known) return unknownQuest(row, handlers);
  const wiki = safeWikiUrl(detail.wikiUrl);
  const required = detail.requiredKeys ?? [];
  const equipment = detail.startItems ?? [];
  const rewards = detail.rewards ?? [];
  const warnings = beforeStart(detail);

  return h('div', { class: 'detail' },
    h('div', { class: 'detail-top' },
      h('div', { class: 'detail-picture' },
        image(detail.imageUrl, { eager: true, fallback: () => h('div', { class: 'picture-missing' }, icon('camera'), h('span', null, 'No picture')) })),
      h('div', { class: 'detail-info' },
        removedNote(row.removed, row.status),
        borrowedNote(detail.otherMode),
        detail.description ? h('p', { class: 'description' }, detail.description) : null,
        facts(row, handlers),
        h('h3', null, 'Requirements'),
        requirementList(detail, handlers),
        warnings.length ? h('div', { class: 'before-start' }, warnings) : null,
        h('div', { class: 'detail-actions' },
          mapButtons(row, detail, handlers),
          // the app's own guide and the wiki page are the two tabs of the wiki screen
          guideLink(row),
          wiki
            ? h('a', { class: 'btn', href: href('wiki', row.id, { tab: 'wiki' }), dataset: { focus: 'wiki' } }, icon('wiki'), 'Wiki page')
            : h('span', { class: 'no-wiki' }, icon('wiki'), 'No wiki page')))),
    section('Objective(s)',
      detail.objectives.length
        ? h('ul', { class: 'objectives' }, detail.objectives.map(o => objective(o, row, handlers)))
        : h('p', { class: 'hint' }, 'No objectives listed for this quest.'),
      h('span', { class: 'cannot-know' }, icon('info'), 'Tick what you have done: the game does not log this.')),
    required.length ? section('Required keys', h('ul', { class: 'item-row' }, required.map(item => itemTile(item)))) : null,
    equipment.length ? section('Initial equipment', h('ul', { class: 'item-row' }, equipment.map(item => itemTile(item)))) : null,
    rewards.length ? section('Rewards', h('ul', { class: 'item-row' }, rewards.map(rewardTile))) : null,
    statusControl(row, handlers));
}
