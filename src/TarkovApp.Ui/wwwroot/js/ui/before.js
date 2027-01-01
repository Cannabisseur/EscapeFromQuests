// What a player should know before starting a quest: how it can fail, what finishing it closes off, and what
// opens it besides earlier quests and levels.
import { h } from '../dom.js';
import { icon } from '../icons.js';

const lines = entries => h('ul', { class: 'before-list' }, entries.map(entry => h('li', null, entry)));

const MODE_DATA = { 'pvp-season': 'seasonal PvP', regular: 'regular PvP', pve: 'PvE' };

/** The line that says a quest comes from another game mode's data, or null for one of the player's own. */
export function borrowedNote(otherMode) {
  return otherMode
    ? h('p', { class: 'borrowed-note', role: 'note' }, icon('info'),
      h('span', null, `From the ${MODE_DATA[otherMode] ?? otherMode} data: your game mode's data does not have this quest.`))
    : null;
}

/** The line that says a quest is probably gone from the game, or null. */
export function removedNote(removed, status) {
  return removed
    ? h('p', { class: 'borrowed-note', role: 'note' }, icon('warning'),
      h('span', null, status === 'active'
        ? 'Probably no longer in the game, but it is marked as active, so it counts like any other.'
        : 'Probably no longer in the game: a patch seems to have removed or replaced it.'))
    : null;
}

/** The quests that count towards a "finish N quests" requirement, to fold out; null for any other. */
export function countedQuests(requirement, link) {
  const counted = requirement.counted ?? [];
  if (!counted.length) return null;
  const done = counted.filter(quest => quest.done).length;
  return h('details', { class: 'counted' },
    h('summary', null, `${done} done; see which quests count (${counted.length})`),
    h('ul', null, counted.map(quest => h('li', { class: quest.done ? 'done' : '' },
      icon(quest.done ? 'check' : 'question', { title: quest.done ? 'done' : 'not known to be done' }),
      link(quest.id, quest.name)))));
}

/** The blocks to show, none when there is nothing to say. `opening` adds what is needed to get the quest. */
export function beforeStart({ fails = [], closes = [], restartable = false, unlock = [] }, { opening = false } = {}) {
  return [
    fails.length
      ? h('div', { class: 'before-fails' },
        h('h4', null, icon('warning'), 'Ways to fail'),
        lines(fails),
        restartable ? h('p', { class: 'hint' }, 'It can be restarted after failing.') : null)
      : null,
    closes.length
      ? h('p', { class: 'before-closes' }, icon('warning'),
        h('span', null, `Finishing this quest fails ${closes.map(name => `"${name}"`).join(', ')}.`))
      : null,
    opening && unlock.length ? h('div', { class: 'before-opening' }, h('h4', null, icon('lock'), 'To get it'), lines(unlock)) : null,
  ].filter(Boolean);
}
