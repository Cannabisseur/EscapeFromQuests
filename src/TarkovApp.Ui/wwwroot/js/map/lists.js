// The list beside the map: the objectives pinned here, keys, and the objectives that have no
// exact position. Every quest name opens the quest; every pinned line shows its pins.
import { fill, h } from '../dom.js';
import { plural } from '../format.js';
import { icon } from '../icons.js';
import { floorsOf } from '../projection.js';
import { itemIcon } from '../ui/items.js';
import { bringNotes, bringRows } from './bring.js';
import { storyRows } from './story.js';
import { pointedAt } from './filters.js';

// The hint of an objective that counts anywhere starts with the group's own title; drop that.
const ANY_MAP = 'Any map';
const hintText = entry => String(entry.hint ?? '').replace(/^Any map( · )?/, '');

const SIDES = { pmc: 'PMC extract', scav: 'Scav extract', shared: 'Shared: PMC and Scav' };

// Help pins an unplaced objective can point at, by what its hint says is marked.
const HELP = [['boss', /boss spawn areas are marked/i], ['key', /locked door is marked/i]];

const groupBy = (items, key) => {
  const groups = new Map();
  for (const item of items) {
    const k = key(item);
    if (!groups.has(k)) groups.set(k, []);
    groups.get(k).push(item);
  }
  return groups;
};

/** The floors, other than the ground, that a pin is on. */
export function upperFloors(pin, floors) {
  if (!floors || floors.length < 2) return [];
  return floorsOf(pin, floors).filter(id => id !== floors[0].id).map(id => floors.find(f => f.id === id).name);
}

// The things to take along, above the quests they are for; a line with pins shows them.
function bringList({ detail, bring, bringOpen, questName, mapName, selection, hidden, actions }) {
  if (bring?.error) return h('p', { class: 'hint bring-failed' }, `Could not load what to bring: ${bring.error}`);
  // a hidden quest that is pointed at counts while it is
  const rows = bring ? bringRows(bring, line => !hidden.has(line.questId) || selection.focus === line.questId) : [];
  if (!rows.length) return null;
  const list = h('details', { class: 'bring', open: bringOpen || null },
    h('summary', { dataset: { focus: 'bring' } }, h('h2', null, `Bring to this map (${rows.length})`)),
    h('ul', { class: 'groups' }, rows.map(row => {
      const steps = new Set(row.uses.map(use => use.objectiveId));
      const pins = detail.pins.filter(pin => steps.has(pin.objectiveId));
      const quests = new Set(row.uses.map(use => use.questId));
      const content = [
        row.items.length ? itemIcon({ ...row.items[0], foundInRaid: row.countFir > 0 }) : icon('plant'),
        h('span', { class: 'entry-text' }, `${row.name}${row.count > 1 ? ` x${row.count}` : ''}`,
          bringNotes(row, { questName, mapName, map: detail.map }).map(text => h('span', { class: 'entry-note' }, text))),
      ];
      const all = row.items.length > 1 ? row.items.map(item => item.name).join('\n') : null;
      return h('li', null, pins.length
        ? h('button', {
          ...telling(actions, pins[0]), type: 'button', class: 'entry focus-inset', title: all ?? (pointedAt(selection, pins) ? 'Let go' : 'Show where'), dataset: { focus: `bring:${row.key}` },
          'aria-current': pins.every(pin => selection.pinIds.has(pin.id)) ? 'true' : null,
          onclick: () => actions.focus(pins, quests.size === 1 ? row.uses[0].questId : null),
        }, content)
        : h('div', { class: 'entry plain', title: all }, content));
    })));
  list.addEventListener('toggle', () => actions.bringToggled(list.open));
  return list;
}

// The main story: the next step of each chapter you have, those of this map first. The game tells nothing
// of it, so each is ticked here, and the one after it takes its place.
function storyList({ detail, story, storyOpen, mapName, selection, actions }) {
  if (!story) return null;
  const rows = storyRows(story, detail.map);
  const list = h('details', { class: 'story-next-list', open: storyOpen || null },
    h('summary', { dataset: { focus: 'story' } }, h('h2', null, `Main story: do next (${rows.length})`)),
    h('ul', { class: 'groups' }, rows.map(({ chapter, step, here, elsewhere }) => {
      const ids = new Set(step.places.map(place => place.id));
      const pins = detail.pins.filter(pin => ids.has(pin.id));
      const content = [icon('story'), h('span', { class: 'entry-text' }, h('strong', null, chapter.name),
        h('span', { class: 'entry-step' }, step.text),
        here && !pins.length ? h('span', { class: 'entry-note' }, 'On this map, without a pin: no exact spot to show.') : null)];
      return h('li', { class: here ? 'here' : null },
        pins.length
          ? h('button', {
            ...telling(actions, pins[0]), type: 'button', class: 'entry focus-inset', dataset: { focus: `story:${chapter.id}` },
            'aria-current': pins.every(pin => selection.pinIds.has(pin.id)) ? 'true' : null, onclick: () => actions.focus(pins, null),
          }, content)
          : h('div', { class: 'entry plain' }, content),
        h('div', { class: 'story-actions' },
          h('button', { type: 'button', class: 'btn small', dataset: { focus: `story-done:${chapter.id}` }, 'aria-label': `Done: ${step.text}`, onclick: () => actions.storyDone(chapter.id, step.id) }, icon('check'), 'Done'),
          elsewhere.map(({ map, pin }) => h('button', { type: 'button', class: 'btn small', dataset: { focus: `story-map:${chapter.id}:${map}` }, onclick: () => actions.openMap(map, pin) }, icon('maps'), mapName(map)))));
    })),
    h('p', { class: 'hint' }, 'The game does not tell the app which chapters you have. ',
      h('button', { type: 'button', class: 'link', dataset: { focus: 'story-set' }, onclick: () => actions.openStory() }, 'Set them under Story')));
  list.addEventListener('toggle', () => actions.storyToggled(list.open));
  return list;
}

// What a row tells while the pointer rests on it: the card of its first pin, pictures and all.
const telling = (actions, pin) => (pin && actions.peek
  ? { onpointerenter: event => actions.peek(pin, event.currentTarget), onpointerleave: () => actions.unpeek() } : {});

// A step without a position, as far as the card can tell of it.
const unplacedPin = entry => ({
  id: `unplaced:${entry.objectiveId}`, kind: 'objective', objectiveType: entry.type, questId: entry.questId, objectiveId: entry.objectiveId,
  title: entry.questName, subtitle: entry.text, x: null, y: null, z: null,
});

export function renderLists(container, { detail, story, storyOpen, bring, bringOpen, questName, mapName, selection, anyOpen, hidden, actions }) {
  // Exits an objective names are quest places too; keys and boss areas are help, listed elsewhere.
  const pinned = detail.pins.filter(p => p.questId && !['key', 'boss'].includes(p.kind));
  const keys = detail.pins.filter(p => p.kind === 'key' && !hidden.has(p.questId));
  const here = detail.unplaced.filter(u => !u.anyMap);
  const anywhere = detail.unplaced.filter(u => u.anyMap);
  // A shared door or boss area names only one quest, so who it belongs to is asked when clicked.
  const hasHelp = entry => HELP.some(([kind, says]) => says.test(entry.hint ?? '') && detail.pins.some(p => p.kind === kind));
  const name = (questId, fallback) => questName(questId) ?? fallback ?? 'Quest';

  // The eye shows or hides one quest: its pins on the map, and its objectives here.
  const eye = (questId, label, place) => {
    const off = hidden.has(questId);
    return h('button', {
      type: 'button', class: 'group-eye focus-inset', 'aria-pressed': !off, dataset: { focus: `eye:${questId}:${place}` },
      'aria-label': `Show the objectives of ${label}`, title: off ? 'Hidden. Show this quest' : 'Hide this quest',
      onclick: () => actions.hide([questId], !off),
    }, icon(off ? 'eye-off' : 'eye'));
  };
  const groupClass = (questId, current) => `quest-group${current ? ' current' : ''}${hidden.has(questId) ? ' off' : ''}`;

  const heading = (questId, label, pins) => h('div', { class: 'group-head' },
    eye(questId, label, pins ? 'pin' : 'list'),
    pins
      ? h('button', { type: 'button', class: 'group-name focus-inset', dataset: { focus: `quest:${questId}` }, title: pointedAt(selection, pins) ? 'Let go of these pins' : 'Show these pins', onclick: () => actions.focus(pins, questId) }, label)
      : h('span', { class: 'group-name' }, label),
    h('button', { type: 'button', class: 'group-open focus-inset', dataset: { focus: `open:${questId}:${pins ? 'pin' : 'list'}` }, 'aria-label': `Open quest ${label}`, title: 'Open quest', onclick: () => actions.open(questId) }, icon('external')));

  const pinnedGroups = [...groupBy(pinned, p => p.questId)].map(([questId, pins]) => {
    const label = name(questId, pins.find(p => p.kind === 'objective')?.title);
    const objectives = [...groupBy(pins, p => p.objectiveId ?? p.id)];
    return h('li', { class: groupClass(questId, selection.quest === questId) },
      heading(questId, label, pins),
      hidden.has(questId) ? null : h('ul', null, objectives.map(([objectiveId, places]) => {
        const floors = [...new Set(places.flatMap(p => upperFloors(p, detail.floors)))];
        const current = places.some(p => selection.pinIds.has(p.id));
        const side = places[0].kind === 'extract' ? SIDES[places[0].faction] ?? 'Extract, side not known' : null;
        return h('li', null, h('button', {
          ...telling(actions, places[0]),
          type: 'button', class: 'entry focus-inset', 'aria-current': current ? 'true' : null,
          dataset: { focus: `entry:${objectiveId}` },
          onclick: () => actions.focus(places, questId),
        },
        icon(places[0].kind === 'objective' && places[0].objectiveType ? actions.typeIcon(places[0].objectiveType) : places[0].kind),
        h('span', { class: 'entry-text' }, places[0].kind === 'objective' ? places[0].subtitle : places[0].title,
          side || places.length > 1 || floors.length
            ? h('span', { class: 'entry-note' }, [side, places.length > 1 ? plural(places.length, 'place') : null, floors.join(', ')].filter(Boolean).join(' · '))
            : null)));
      })));
  });

  const keyList = keys.map(pin => h('li', null, h('button', {
    ...telling(actions, pin),
    type: 'button', class: 'entry focus-inset', 'aria-current': selection.pinIds.has(pin.id) ? 'true' : null,
    dataset: { focus: `entry:${pin.id}` },
    onclick: () => actions.focus([pin], pin.questId),
  },
  icon('key'),
  h('span', { class: 'entry-text' }, pin.title,
    h('span', { class: 'entry-note' }, [pin.subtitle, ...upperFloors(pin, detail.floors)].filter(Boolean).join(' · '))))));

  const unplacedGroups = items => [...groupBy(items, u => u.questId)].map(([questId, entries]) => h('li', {
    class: groupClass(questId, selection.focus === questId),
  },
  heading(questId, name(questId, entries[0].questName), null),
  hidden.has(questId) ? null : h('ul', null, entries.map(entry => {
    const content = [
      icon(entry.type ? actions.typeIcon(entry.type) : 'other'),
      h('span', { class: 'entry-text' }, entry.text,
        hintText(entry) ? h('span', { class: 'entry-note' }, hintText(entry)) : null),
    ];
    return h('li', null, hasHelp(entry)
      ? h('button', { ...telling(actions, unplacedPin(entry)), type: 'button', class: 'entry focus-inset', dataset: { focus: `help:${entry.objectiveId}` }, onclick: () => actions.showObjective(questId, entry.objectiveId) },
        content, h('span', { class: 'entry-show' }, icon('maps'), h('span', null, 'Show')))
      : h('div', { ...telling(actions, entry.objectiveId ? unplacedPin(entry) : null), class: 'entry plain' }, content));
  }))));

  const anyBody = h('ul', { class: 'groups' });
  if (anyOpen) fill(anyBody, unplacedGroups(anywhere));
  const any = h('details', { class: 'any-map', open: anyOpen || null },
    h('summary', { dataset: { focus: 'any-map' } }, `${ANY_MAP} (${anywhere.length})`),
    anyBody);
  any.addEventListener('toggle', () => {
    if (any.open && !anyBody.childElementCount) fill(anyBody, unplacedGroups(anywhere));
    actions.anyToggled(any.open);
  });

  // All of them at once: hide all, then show the few you are here for.
  const listed = [...new Set([...pinned, ...here, ...anywhere].map(entry => entry.questId))];
  const off = listed.filter(id => hidden.has(id));
  const allButton = (key, label, ids, hide) => h('button', {
    type: 'button', class: 'link', dataset: { focus: key }, onclick: () => actions.hide(ids, hide),
  }, label);
  const all = listed.length ? h('div', { class: 'eye-all' },
    h('span', { role: 'status' }, off.length ? `${plural(off.length, 'quest')} hidden` : 'The eye hides a quest'),
    off.length ? allButton('eyes-show', 'Show all', off, false) : null,
    off.length < listed.length ? allButton('eyes-hide', 'Hide all', listed, true) : null) : null;

  fill(container,
    storyList({ detail, story, storyOpen, mapName, selection, actions }),
    bringList({ detail, bring, bringOpen, questName, mapName, selection, hidden, actions }),
    all,
    h('h2', null, 'Pinned here'),
    pinnedGroups.length ? h('ul', { class: 'groups' }, pinnedGroups) : h('p', { class: 'hint' }, 'No objective of an active quest has a position on this map.'),
    keys.length ? [h('h2', null, 'Keys your quests need'), h('ul', { class: 'groups keys' }, keyList)] : null,
    h('h2', null, 'No exact position'),
    here.length ? h('ul', { class: 'groups' }, unplacedGroups(here)) : h('p', { class: 'hint' }, 'Nothing without a position for this map.'),
    anywhere.length ? any : null);
}
