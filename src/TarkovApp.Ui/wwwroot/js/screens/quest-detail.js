// The part of a quest row that opens in place: picture and facts, objectives to tick, items,
// rewards and the manual status.
import { fill, h, image, safeWikiUrl } from '../dom.js';
import { formatDate, formatDateTime, typeName } from '../format.js';
import { icon } from '../icons.js';
import { href } from '../router.js';
import { beforeStart, borrowedNote, countedQuests, guidesNote, removedNote } from '../ui/before.js';
import { itemTile, rewardTile } from '../ui/items.js';
import { stepBlocks } from '../ui/pairs.js';
import { blockContent, createBlock, mapWords, questMaps, stepRow } from '../ui/steps.js';

export const isNamed = quest => quest.known || (Boolean(quest.name) && !/^unknown quest/i.test(quest.name));
export const questName = quest => (isNamed(quest) ? quest.name : 'Unknown quest');
/** Gone from the game or of a past event, and nothing says otherwise: listed apart, in a closed group. */
export const isSetAside = quest => Boolean(quest.removed || quest.eventOver || quest.eventEndUnknown) && (quest.status === 'locked' || quest.status === 'available');
export const SET_ASIDE = 'Past events and removed quests';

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
    // a quest of a past event that the logs only started is not active: they still say when it was started
    const verb = { active: 'Started', complete: 'Completed', failed: 'Failed' }[quest.status] ?? (quest.eventOver ? 'Started' : 'Seen');
    return `${verb}${since ? ` ${since}` : ''}, from your game logs`;
  }
  // active with no word from the logs or from you: a removed quest a screenshot showed
  if (quest.status === 'active') return `Seen${since ? ` ${since}` : ''} in your Tasks screenshot`;
  if (quest.removed || quest.eventOver || quest.eventEndUnknown) return 'Not in your logs.';
  if (quest.fromGuides) return 'Not in your logs. Worked out from the unlock order in player guides.';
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

const CARRIED = new Set(['plantItem', 'mark', 'useItem']); // what the guide calls "bring", as GuideBuilder does

// An objective of quests.get, as the list of steps takes it.
function stepOf(objective, row, handlers) {
  const carried = CARRIED.has(objective.type);
  return {
    ...objective,
    bring: carried ? objective.items : [],
    items: carried ? [] : objective.items,
    maps: objective.maps.map(map => ({ map, name: row.maps.find(m => m.map === map)?.name ?? handlers.mapName(map) })),
  };
}

// The quest's objectives, drawn as the guide draws its steps.
function objectiveList(row, detail, handlers) {
  const steps = detail.objectives.map(objective => stepOf(objective, row, handlers));
  const maps = questMaps(steps, row.maps);
  return h('ol', { class: 'steps', 'aria-label': 'Objectives' }, stepBlocks(steps).map((block, index) => {
    const number = index + 1;
    const key = `done:${row.id}:${block.key}`;
    const done = block.steps.every(step => step.done);
    const closed = done && !handlers.opened.has(key);
    const content = blockContent(block.steps, { opened: handlers.opened });
    const view = createBlock();
    view.update({
      number,
      done,
      closed,
      key,
      onFold: () => handlers.fold(key),
      made: block.steps.map((step, i) => stepRow(step, {
        number,
        focus: `obj:${step.id}`,
        tick: (nextDone, count) => {
          if (nextDone) handlers.opened.delete(key); // a finished block folds, also one opened before
          handlers.tick(step, nextDone, count);
        },
        busy: handlers.busy.has(step.id),
        closed,
        chip: mapWords(step, maps),
        tags: [
          step.optional ? h('span', { class: 'optional' }, 'optional') : null,
          i === 0 && content.fir ? h('span', { class: 'optional' }, 'found in raid') : null,
          step.doneSource === 'screenshot' ? h('span', { class: 'from-screenshot' }, icon('camera'), h('span', null, 'from screenshot')) : null,
        ].filter(Boolean),
        actions: step.pinIds.length ? h('span', { class: 'qrow-actions' }, h('button', {
          type: 'button', class: 'qact', 'aria-label': 'Show this objective on the map', title: 'Show this objective on the map',
          dataset: { focus: `obj:${step.id}:map` },
          onclick: () => handlers.showOnMap(step.maps.find(m => row.maps.some(r => r.map === m.map))?.map ?? step.maps[0]?.map, step.id),
        }, icon('maps'))) : null,
        picture: closed ? null : content.pictures.get(step.id),
        slot: !closed && content.pictures.size > 0,
      })),
    });
    fill(view.body, h('div', { class: 'qblock-detail' }, h('div', { class: 'qblock-info' }, content.lines, content.conditions)));
    return view.el;
  }));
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
      // a quest that is gone or of a past event is never available, so that cannot be chosen
      STATUS_CHOICES.filter(([value]) => !((row.removed || row.eventOver || row.eventEndUnknown) && value === 'available')).map(([value, label]) => h('button', {
        type: 'button',
        'aria-pressed': current === value,
        'aria-disabled': handlers.busy.has('status') ? 'true' : null,
        dataset: { focus: `status:${value ?? 'auto'}` },
        onclick: () => { if (current !== value) handlers.setStatus(value); },
      }, label))),
    h('p', { class: 'hint' }, 'Your change stays until you pick Automatic, which goes back to what the logs say.')));
}

const guideLink = row => h('a', { class: 'btn', href: href('wiki', row.id), dataset: { focus: 'guide' } }, icon('list'), 'Guide');

// the player names a quest that no list has a name for
function nameForm(row, handlers) {
  const draft = handlers.nameDraft.get() ?? (isNamed(row) ? row.name : '');
  const input = h('input', {
    class: 'field', type: 'text', maxlength: '80', value: draft, placeholder: 'For example: the Skier parts quest',
    'aria-label': 'Name for this quest', dataset: { focus: `name:${row.id}` }, autocomplete: 'off',
  });
  input.addEventListener('input', () => handlers.nameDraft.set(input.value));
  return h('form', {
    class: 'name-form',
    // a name given by mistake is taken away with an empty one
    onsubmit: event => { event.preventDefault(); if (input.value.trim() || isNamed(row)) handlers.saveName(input.value.trim()); },
  }, input, h('button', { type: 'submit', class: 'btn primary', 'aria-disabled': handlers.busy.has('name') ? 'true' : null }, 'Save name'));
}

function unknownQuest(row, handlers) {
  return h('div', { class: 'detail' },
    removedNote(row.removed, row.status, row.eventOver, row.eventEndUnknown),
    h('p', { class: 'unknown-text' }, row.oldName
      ? 'tarkov.dev does not list this quest, so there are no objectives, pictures or map pins. Its name is from the app\'s own list of old and event quests.'
      : 'tarkov.dev does not list this quest, so there are no objectives, pictures or map pins. The logs give only the trader and when it started. You can give it a name to tell it apart.'),
    row.oldName ? null : nameForm(row, handlers),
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
        removedNote(row.removed, row.status, row.eventOver, row.eventEndUnknown),
        borrowedNote(detail.otherMode),
        guidesNote(row.fromGuides),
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
    // as in the guide: the steps, and beside them on a wide window what the quest needs and gives
    h('div', { class: 'detail-body' },
      h('div', { class: 'detail-main' }, section('Objective(s)',
        detail.objectives.length
          ? objectiveList(row, detail, handlers)
          : h('p', { class: 'hint' }, 'No objectives listed for this quest.'),
        h('span', { class: 'cannot-know' }, icon('info'), 'Tick what you have done: the game does not log this.'))),
      required.length || equipment.length || rewards.length ? h('div', { class: 'detail-side' },
        required.length ? section('Required keys', h('ul', { class: 'item-row' }, required.map(item => itemTile(item)))) : null,
        equipment.length ? section('Initial equipment', h('ul', { class: 'item-row' }, equipment.map(item => itemTile(item)))) : null,
        rewards.length ? section('Rewards', h('ul', { class: 'item-row' }, rewards.map(rewardTile))) : null) : null),
    statusControl(row, handlers));
}
