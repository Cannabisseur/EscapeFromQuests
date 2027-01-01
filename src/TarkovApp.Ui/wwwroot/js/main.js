import { createApp } from './app.js';
import { fill, h } from './dom.js';
import { createSpotOffer } from './guide/spot-offer.js';
import { parseHash } from './router.js';
import { createTransport } from './transport.js';
import { createFrame } from './ui/frame.js';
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

  function show() {
    const route = parseHash(window.location.hash);
    const name = FACTORIES[route.screen] ? route.screen : 'quests';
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
    screen.show(route);
  }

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
    window.addEventListener('hashchange', show);
    show();
    app.refreshMapNames();
    app.refreshSuggestions();
    app.call('update.state').then(update => app.setUpdate(update), () => {});
    taskScreens.start();
  }

  app.on('quests', () => app.refreshSuggestions());
  app.on('state', ({ state, previous }) => {
    if (previous && previous.mode !== state.mode) {
      app.refreshMapNames();
      app.refreshSuggestions();
    }
  });

  await start();
}

boot().catch(error => {
  fill(document.getElementById('app'), errorState('The interface did not start', error.message));
});
