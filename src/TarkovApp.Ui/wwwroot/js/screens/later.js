// "Comes later" screens: what the screen will do and what it will not be able to know.
import { h } from '../dom.js';
import { icon } from '../icons.js';

export const LATER = {
  items: {
    icon: 'items',
    title: 'Items',
    lead: 'One list of everything your quests and hideout still need, with counts and found-in-raid marks.',
    points: [
      'Your stash is not in the game logs, so the list shows what is needed, not what you already have.',
      'Hideout levels will be entered by hand: the logs do not have them.',
    ],
  },
  stats: {
    icon: 'stats',
    title: 'Stats',
    lead: 'Level, raids, survival rate, K/D, skills and achievements, with their history, and raids per map.',
    points: [
      'The game logs have no level, K/D or survival. These will come from a profile file you save from tarkov.dev, so they update only when you import one.',
      'Raid maps, sides and lengths are in the logs.',
    ],
  },
};

export function laterBlock(key) {
  const screen = LATER[key];
  return h('section', { class: 'later' },
    h('div', { class: 'later-head' },
      icon(screen.icon),
      h('h1', { tabindex: '-1', dataset: { mainFocus: '' } }, screen.title),
      h('span', { class: 'later-tag' }, 'Comes later')),
    h('p', { class: 'later-lead' }, screen.lead),
    h('ul', { class: 'later-points' }, screen.points.map(point => h('li', null, point))));
}

export function createLaterScreen(key) {
  const el = h('div', { class: 'screen later-screen' }, laterBlock(key));
  return { el, show() {} };
}
