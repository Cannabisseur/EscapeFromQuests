import { createApp } from './app.js';
import { fill, h } from './dom.js';
import { createSpotOffer } from './guide/spot-offer.js';
import { bindHistoryInput, createHistory, focusName, keepPlace } from './history.js';
import { href, parseHash, setKeeper } from './router.js';
import { createTransport } from './transport.js';
import { createFrame } from './ui/frame.js';
import { createHistoryBar } from './ui/history-bar.js';
import { errorState, loadingState } from './ui/states.js';
import { createItemsScreen } from './screens/items.js';
import { createMapsScreen } from './screens/maps.js';
import { createQuestsScreen } from './screens/quests.js';
import { createSettingsScreen } from './screens/settings.js';
import { createStatsScreen } from './screens/stats.js';
import { createTaskScreens } from './screens/taskscreens.js';
import { createWikiScreen } from './screens/wiki.js';

const FACTORIES = {
  quests: createQuestsScreen,
  maps: createMapsScreen,
  items: createItemsScreen,
  wiki: createWikiScreen,
  stats: createStatsScreen,
  settings: createSettingsScreen,
};

const TITLES = { quests: 'Quests', maps: 'Maps', items: 'Items', wiki: 'Wiki', stats: 'Stats', settings: 'Settings' };

async function boot() {
  const root = document.getElementById('app');
  const app = createApp(await createTransport());
  const frame = createFrame(app, root);
  root.querySelector('.bottom-bar').before(createSpotOffer(app).el);
  const taskScreens = createTaskScreens(app);
  const screens = new Map();
  let current = null;

  window.addEventListener('unhandledrejection', event => {
    app.toast(`Something went wrong: ${event.reason?.message ?? event.reason}`, { kind: 'error' });
  });
  window.addEventListener('error', event => {
    app.toast(`Something went wrong: ${event.message}`, { kind: 'error' });
  });

  // Puts a screen on show; the history says what it is to show.
  function display(name) {
    let screen = screens.get(name);
    if (!screen) {
      screen = FACTORIES[name](app);
      screens.set(name, screen);
      frame.main.append(screen.el);
    }
    if (current !== screen) {
      current?.hide?.();
      for (const other of screens.values()) other.el.hidden = other !== screen;
      current = screen;
    }
    frame.setCurrent(name);
    document.title = app.state.about ? `${TITLES[name]} - ${app.state.about.name}` : TITLES[name];
    return screen;
  }

  const history = createHistory({
    display,
    // replaced, never added to: the browser's own Back has nothing to go back to
    address: route => window.history.replaceState(null, '', href(route.screen, route.arg, Object.fromEntries(route.params))),
    changed: () => bar.render(),
    focused: screen => focusName(screen.el),
    keep: keepPlace,
  });
  const bar = createHistoryBar(history);
  root.querySelector('.banners').before(bar.el);
  const known = route => (FACTORIES[route.screen] ? route : { ...route, screen: 'quests' });
  setKeeper({
    go: (route, options) => history.go(known(route), options),
    leaving: () => history.leaving(),
    moved: route => history.moved(route),
  });
  const followAddress = () => history.go(known(parseHash(window.location.hash)));
  bindHistoryInput(window, history, {
    blocked: () => [...document.querySelectorAll('dialog[open], [aria-modal="true"]')].some(box => box.checkVisibility()),
  });
  // a link inside the app is a step of the app's own history
  document.addEventListener('click', event => {
    if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    const link = event.target.closest('a[href^="#/"]');
    if (!link) return;
    event.preventDefault();
    history.go(known(parseHash(link.getAttribute('href'))));
  });

  async function start() {
    fill(frame.main, loadingState('Loading…'));
    try {
      app.state.about = await app.call('app.about');
      app.setAppState(await app.call('app.state'));
    } catch (error) {
      fill(frame.main, h('div', { class: 'screen' }, errorState('The app did not start', error.message, start)));
      return;
    }
    fill(frame.main);
    screens.clear();
    current = null;
    window.addEventListener('hashchange', followAddress); // an address set from outside
    followAddress();
    app.refreshMapNames();
    app.refreshSuggestions();
    app.call('update.state').then(update => app.setUpdate(update), () => {});
    taskScreens.start();
  }

  app.on('quests', () => app.refreshSuggestions());
  app.on('state', ({ state, previous }) => {
    if (previous && previous.mode !== state.mode) {
      history.clear();
      app.refreshMapNames();
      app.refreshSuggestions();
    }
  });

  await start();
}

boot().catch(error => {
  fill(document.getElementById('app'), errorState('The interface did not start', error.message));
});
