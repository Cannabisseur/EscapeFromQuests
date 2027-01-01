// The frame around the screens: banners, bottom navigation with mode and raid status, messages.
import { fill, h } from '../dom.js';
import { icon } from '../icons.js';
import { elapsed, formatDateTime } from '../format.js';
import { go, href } from '../router.js';
import { updateNotice } from '../screens/updates.js';

const SCREENS = [
  { id: 'quests', label: 'Quests', icon: 'quests' },
  { id: 'maps', label: 'Maps', icon: 'maps' },
  { id: 'items', label: 'Items', icon: 'items' },
  { id: 'wiki', label: 'Wiki', icon: 'wiki' },
  { id: 'stats', label: 'Stats', icon: 'stats' },
];

export function createFrame(app, root) {
  const banners = h('div', { class: 'banners' });
  const main = h('main', { class: 'screens', id: 'screens' });
  const mode = h('span', { class: 'mode', title: 'Game mode. Change it in Settings.' }, '…');
  const raid = h('a', { class: 'raid', href: href('maps') }, 'Not in a raid');
  const mockTag = app.mock
    ? h('span', { class: 'mock-tag', title: 'Invented quest states, shown because the page runs outside the app.' }, 'Mock data')
    : null;

  const badge = h('span', { class: 'badge', hidden: true });
  const links = SCREENS.map(screen => h('a', { class: 'nav-button', href: href(screen.id), dataset: { screen: screen.id } },
    icon(screen.icon),
    h('span', null, screen.label),
    screen.id === 'quests' ? badge : null));
  const settings = h('a', { class: 'nav-button settings-button', href: href('settings'), dataset: { screen: 'settings' }, title: 'Settings' },
    icon('settings'),
    h('span', { class: 'settings-label' }, 'Settings'));

  const bar = h('footer', { class: 'bottom-bar' },
    h('div', { class: 'bar-status' }, mode, raid, mockTag),
    h('nav', { class: 'main-nav', 'aria-label': 'Screens' }, links),
    h('div', { class: 'bar-end' }, updateNotice(app), settings));

  const toasts = h('div', { class: 'toasts', 'aria-live': 'polite' });

  fill(root,
    h('a', { class: 'skip-link', href: '#screens', onclick: event => { event.preventDefault(); main.querySelector('.screen:not([hidden]) [data-main-focus]')?.focus(); } }, 'Skip to content'),
    banners, main, bar, toasts);

  function renderBanners() {
    const appState = app.state.appState;
    const lines = [];
    if (!navigator.onLine) {
      lines.push({ icon: 'offline', text: 'You are offline. Saved data is shown; maps and pictures you have not opened before may be missing.' });
    }
    for (const warning of appState?.warnings ?? []) lines.push({ icon: 'warning', text: String(warning) });
    fill(banners, lines.map(line => h('div', { class: 'banner', role: 'status' },
      icon(line.icon),
      h('span', null, line.text),
      line.icon === 'warning' && appState?.dataUpdated
        ? h('span', { class: 'banner-note' }, `Data last updated ${formatDateTime(appState.dataUpdated)}`)
        : null)));
  }

  let timer = null;
  function renderStatus() {
    const appState = app.state.appState;
    if (!appState) return;
    mode.textContent = appState.mode === 'regular' ? 'PvP' : 'PvE';
    const current = appState.raid;
    clearInterval(timer);
    if (!current) {
      raid.className = 'raid';
      raid.href = href('maps');
      fill(raid, h('span', null, 'Not in a raid'));
      return;
    }
    const clock = h('span', { class: 'raid-clock' });
    const tick = () => { clock.textContent = elapsed(current.startedAt); };
    tick();
    timer = setInterval(tick, 1000);
    raid.className = 'raid in-raid';
    raid.href = href('maps', current.map);
    const side = current.side === 'pmc' ? 'PMC' : current.side === 'scav' ? 'Scav' : null;
    const mapName = app.state.mapNames?.get(current.map) ?? current.map;
    fill(raid,
      h('span', { class: 'raid-dot', 'aria-hidden': 'true' }),
      h('span', null, `In raid: ${mapName}${side ? `, ${side}` : ''}`),
      clock);
  }

  app.on('state', () => { renderStatus(); renderBanners(); });
  app.on('map-names', renderStatus);
  app.on('suggestions', list => {
    badge.hidden = list.length === 0;
    badge.textContent = String(list.length);
    badge.setAttribute('title', `${list.length} to confirm`);
  });
  window.addEventListener('online', renderBanners);
  window.addEventListener('offline', renderBanners);

  function toast(message, { action, kind = 'info', timeout } = {}) {
    const close = () => element.remove();
    const element = h('div', { class: `toast ${kind}` },
      icon(kind === 'error' ? 'warning' : 'info'),
      h('span', { class: 'toast-text' }, message),
      action ? h('button', { class: 'btn small', type: 'button', onclick: () => { close(); action.run(); } }, action.label) : null,
      h('button', { class: 'toast-close', type: 'button', 'aria-label': 'Close message', onclick: close }, icon('close')));
    toasts.append(element);
    while (toasts.children.length > 3) toasts.firstElementChild.remove();
    let remaining = setTimeout(close, timeout ?? (kind === 'error' ? 10000 : 6000));
    element.addEventListener('pointerenter', () => clearTimeout(remaining));
    element.addEventListener('focusin', () => clearTimeout(remaining));
    element.addEventListener('pointerleave', () => { remaining = setTimeout(close, 4000); });
  }
  app.toast = toast;

  // "/" jumps to search, Alt+1..5 switch screens.
  window.addEventListener('keydown', event => {
    const typing = event.target.closest?.('input, textarea, select');
    if (event.key === '/' && !typing) {
      const search = main.querySelector('.screen:not([hidden]) input[type="search"]');
      if (search) { event.preventDefault(); search.focus(); }
    } else if (event.altKey && !event.ctrlKey && /^[1-6]$/.test(event.key)) {
      event.preventDefault();
      go(event.key === '6' ? 'settings' : SCREENS[Number(event.key) - 1].id);
    }
  });

  return {
    main,
    setCurrent(screen) {
      for (const link of [...links, settings]) {
        if (link.dataset.screen === screen) link.setAttribute('aria-current', 'page');
        else link.removeAttribute('aria-current');
      }
    },
  };
}
