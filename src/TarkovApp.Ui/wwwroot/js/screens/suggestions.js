// "Probably finished": completions the logs missed. Nothing changes until the user confirms.
import { fill, h } from '../dom.js';
import { icon } from '../icons.js';
import { recall, remember } from '../app.js';

export function createSuggestions(app, { open, confirm }) {
  let openState = recall('suggestions-open', false);
  // On wide screens the list is a column of its own and is always shown.
  const wide = window.matchMedia('(min-width: 1500px)');
  const count = h('span', { class: 'badge' });
  const toggle = h('button', {
    type: 'button', class: 'suggest-toggle', dataset: { focus: 'suggest-toggle' },
    onclick: () => {
      openState = !openState;
      remember('suggestions-open', openState);
      sync();
    },
  }, icon('question'), h('h2', null, 'Probably finished'), count, h('span', { class: 'chevron' }, icon('down')));
  const sync = () => {
    const shown = wide.matches || openState;
    toggle.disabled = wide.matches;
    toggle.setAttribute('aria-expanded', String(shown));
    el.classList.toggle('open', shown);
  };
  const list = h('ul', { class: 'suggest-list' });
  const all = h('button', { type: 'button', class: 'btn', dataset: { focus: 'suggest-all' } }, icon('check'), 'Confirm all');
  const body = h('div', { class: 'suggest-body' },
    h('p', { class: 'hint' }, 'A later quest has started, but the logs have no "finished" message for these. Nothing changes until you confirm.'),
    list,
    all);
  const el = h('aside', { class: 'suggestions', 'aria-label': 'Probably finished quests' }, toggle, body);
  wide.addEventListener('change', sync);
  sync();

  function render(items) {
    el.hidden = items.length === 0;
    count.textContent = String(items.length);
    fill(list, items.map(item => h('li', null,
      h('button', { type: 'button', class: 'suggest-name link', dataset: { focus: `suggest:${item.id}` }, onclick: () => open(item.id) }, item.name),
      h('p', null, item.reason),
      h('div', { class: 'suggest-actions' },
        h('button', { type: 'button', class: 'btn small primary', dataset: { focus: `suggest-yes:${item.id}` }, onclick: () => confirm([item.id]) }, 'Yes, finished'),
        h('button', { type: 'button', class: 'btn small', dataset: { focus: `suggest-no:${item.id}` }, onclick: () => app.dismissSuggestion(item.id) }, 'Not now')))));
    all.hidden = items.length < 2;
    all.onclick = () => confirm(items.map(item => item.id));
  }

  return { el, render };
}
