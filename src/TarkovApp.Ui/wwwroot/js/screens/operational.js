// The OPERATIONAL tab of the quests screen. The game logs say only that a daily or weekly task was
// completed, with which trader and when, so that is all there is to show; the page says so.
import { fill, h, image } from '../dom.js';
import { formatDate, formatDateTime } from '../format.js';
import { icon } from '../icons.js';
import { errorState, loadingState } from '../ui/states.js';

const portrait = trader => image(trader.imageUrl, {
  className: 'operational-face',
  fallback: () => h('span', { class: 'operational-face initials' }, String(trader.name).slice(0, 2)),
});

export function createOperationalTab(app) {
  const ui = { data: null, error: null, loaded: false };
  const el = h('div', { class: 'operational' });
  let token = 0;

  async function load() {
    const mine = ++token;
    try {
      const data = await app.call('operational.get');
      if (mine !== token) return;
      ui.data = data;
      ui.error = null;
    } catch (error) {
      if (mine !== token) return;
      if (ui.data) app.toast(`Could not refresh the daily tasks: ${error.message}`, { kind: 'error' });
      else ui.error = error.message;
    }
    render();
  }

  function traders(data) {
    const head = ['Trader', 'Completed', 'Last 7 days', 'Last one'];
    return h('table', { class: 'operational-traders' },
      h('caption', { class: 'visually-hidden' }, 'Completed daily and weekly tasks per trader'),
      h('thead', null, h('tr', null, head.map(name => h('th', { scope: 'col' }, name)))),
      h('tbody', null, data.traders.map(({ trader, total, lastWeek, lastAt }) => h('tr', null,
        h('th', { scope: 'row' }, h('span', { class: 'operational-trader' }, portrait(trader), h('span', null, trader.name))),
        h('td', null, String(total)),
        h('td', null, String(lastWeek)),
        h('td', null, formatDateTime(lastAt))))));
  }

  function body(data) {
    const since = data.resetAt ? `since your character was created on ${formatDate(data.resetAt)}` : 'in the logs read so far';
    if (!data.total) {
      return h('p', { class: 'operational-none' }, `No completed daily or weekly task ${since}.`);
    }
    return [
      h('h3', null, `${data.total} completed ${since}`),
      traders(data),
      h('h3', null, data.total > data.recent.length ? `The latest ${data.recent.length}` : 'Each one'),
      h('ul', { class: 'operational-recent' }, data.recent.map(({ trader, at }) => h('li', null,
        h('span', { class: 'operational-when' }, formatDateTime(at)),
        h('span', null, trader.name)))),
    ];
  }

  function render() {
    if (!ui.data) {
      fill(el, ui.error
        ? errorState('The daily tasks could not be loaded', ui.error, () => { ui.error = null; render(); load(); })
        : loadingState('Loading…'));
      return;
    }
    fill(el, h('section', { class: 'operational-page', 'aria-labelledby': 'operational-title' },
      h('h2', { id: 'operational-title' }, 'Daily and weekly tasks'),
      h('p', { class: 'operational-why' }, icon('info'),
        h('span', null, 'The game logs only that one was completed: with which trader, and when. Not which task it was, '
          + 'whether it was a daily or a weekly one, or anything about those open now, so the app cannot list them.')),
      app.state.appState?.readLogs === false
        ? h('p', { class: 'operational-off' }, icon('warning'), 'Reading the game logs is off in Settings, so new ones are not counted.')
        : null,
      body(ui.data)));
  }

  app.on('quests', () => { if (ui.loaded) load(); }); // also raised for a completion and a new wipe
  app.on('state', ({ state, previous }) => {
    if (!ui.loaded || !previous) return;
    if (previous.mode !== state.mode) load();
    else if (previous.readLogs !== state.readLogs) render();
  });

  return {
    el,
    show() {
      if (ui.loaded) {
        render();
        return;
      }
      ui.loaded = true;
      render();
      load();
    },
  };
}
