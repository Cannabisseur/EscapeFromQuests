// Item tiles, as in the game: a square bordered icon with the name beside it, and a small tick on
// the icon for "found in raid".
import { h, image } from '../dom.js';
import { icon } from '../icons.js';

export const formatCount = count => String(Math.trunc(count)).replace(/\B(?=(\d{3})+(?!\d))/g, ' ');

export function itemIcon(item, className = '') {
  const name = item.name ?? '';
  return h('span', { class: `item-icon ${className}`.trim() },
    image(item.iconUrl, { alt: name, fallback: () => h('span', { class: 'item-fallback' }, item.iconUrl ? String(item.shortName ?? '?').slice(0, 6) : icon('items')) }),
    item.foundInRaid ? h('span', { class: 'fir', title: 'Found in raid' }, icon('check'), h('span', { class: 'visually-hidden' }, 'found in raid')) : null);
}

/** `brief` leaves "found in raid" to the tick on the icon, where the words are said elsewhere. */
export function itemTile(item, note, { brief = false } = {}) {
  return h('li', { class: 'item-tile' },
    itemIcon(item),
    h('span', { class: 'item-name' },
      note ? h('span', { class: 'item-note' }, note) : null,
      `${item.name}${item.count > 1 ? ` (${formatCount(item.count)})` : ''}`,
      item.foundInRaid && !brief ? h('span', { class: 'item-fir-word' }, 'Found in raid') : null));
}

export function rewardTile(reward) {
  if (reward.item) return itemTile(reward.item, reward.kind === 'unlock' ? 'Unlocks' : null);
  const [label, mark] = {
    experience: ['Experience', h('span', { class: 'exp' }, 'EXP')],
    standing: ['Standing', icon('stats')],
    skill: ['Skill', icon('skill')],
  }[reward.kind] ?? ['Reward', icon('info')];
  return h('li', { class: 'item-tile' },
    h('span', { class: 'item-icon symbol' }, mark),
    h('span', { class: 'item-name' }, h('span', { class: 'item-note' }, label), reward.text));
}
