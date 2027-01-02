// The wiki screen: every quest of the mode on the left; on the right two tabs about the chosen one.
// GUIDE is the app's own guide (js/guide) and opens first. WIKI PAGE is the app's data about the
// quest and below it the live wiki page: a second web view laid over the ".wiki-page" area
// (docs/CONTRACT.md, "Wiki"), so nothing of the interface can be drawn on top of it, and this screen
// reports where that area is. Nothing here reads anything from the wiki.
import { fill, h, image, safeWikiUrl } from '../dom.js';
import { STATUS_ICON, STATUS_WORD, roman, typeKey } from '../format.js';
import { icon } from '../icons.js';
import { recall, remember } from '../app.js';
import { go, leaving, moved } from '../router.js';
import { countedQuests } from '../ui/before.js';
import { emptyState, errorState, loadingState } from '../ui/states.js';
import { itemTile, rewardTile } from '../ui/items.js';
import { SET_ASIDE, isSetAside, questName } from './quest-detail.js';
import { createGuideView } from '../guide/view.js';

const STATUSES = [
  ['active', 'Active'],
  ['available', 'Available'],
  ['locked', 'Locked'],
  ['complete', 'Completed'],
  ['failed', 'Failed'],
];
// shorter words for the filter, so that they fit its box in a small window
const STATUS_FILTERS = [['', 'All statuses'], ['open', 'Active or available'], ...STATUSES];
const ANY_LOCATION = '*';
const REFUSED = 'That link leaves the wiki, so it was not opened.';
const DIALOGS = 'dialog[open], [role="dialog"], [role="alertdialog"], [aria-modal="true"]';

const byName = (a, b) => questName(a).localeCompare(questName(b), 'en', { sensitivity: 'base', numeric: true });
const statusChip = status => h('span', { class: `wiki-status ${status}` },
  icon(STATUS_ICON[status] ?? 'info'), STATUS_WORD[status] ?? status);

export function createWikiScreen(app) {
  const ui = {
    rows: null,
    error: null,
    loaded: false,
    active: false, // this screen is the one on show
    search: '',
    filters: recall('wiki-filters', { trader: '', map: '', status: '' }),
    closed: recall('wiki-header-closed', false),
    selected: null, // quest id
    asideOpen: false, // the group of past events and removed quests
    asked: null, // a quest asked for before the list was there
    askedTab: null, // ... and the tab it was asked for with
    tab: 'guide', // or 'wiki'
    choosing: false, // waiting for the chosen quest's page address
    pageUrl: null, // what the page area is to show, or null
    view: null, // the last wiki.changed
    note: '',
    details: new Map(), // id -> { data } | { error }
  };

  /* ---- the list ---------------------------------------------------------------------------- */

  const search = h('input', {
    type: 'search', class: 'search-field', placeholder: 'Search', 'aria-label': 'Search quests by name, trader or map',
    autocomplete: 'off', spellcheck: 'false', dataset: { mainFocus: '' },
  });
  search.addEventListener('input', () => { ui.search = search.value; renderList(); });
  search.addEventListener('keydown', event => {
    if (event.key === 'Escape' && search.value) { search.value = ''; ui.search = ''; renderList(); }
    if (event.key === 'ArrowDown') { event.preventDefault(); list.querySelector('.wiki-quest')?.focus(); }
  });

  const select = (key, label) => {
    const element = h('select', { class: 'field', 'aria-label': label });
    element.addEventListener('change', () => {
      ui.filters[key] = element.value;
      remember('wiki-filters', ui.filters);
      renderList();
    });
    return element;
  };
  const traderSelect = select('trader', 'Trader');
  const mapSelect = select('map', 'Map');
  const statusSelect = select('status', 'Status');
  const count = h('p', { class: 'wiki-count', 'aria-live': 'polite' });
  const list = h('div', { class: 'wiki-quests' });
  list.addEventListener('keydown', onListKeys);

  const side = h('div', { class: 'wiki-list' },
    h('h1', { class: 'visually-hidden' }, 'Wiki'),
    h('div', { class: 'wiki-filters' },
      h('div', { class: 'search-box' }, search, icon('search')),
      traderSelect, mapSelect, statusSelect, count),
    list);

  /* ---- the quest and its page --------------------------------------------------------------- */

  const head = h('section', { class: 'wiki-head', 'aria-label': 'About the quest', hidden: true });

  const tool = (iconName, label, action) => h('button', {
    type: 'button', class: 'btn small wiki-tool', title: label, 'aria-label': label,
    onclick: event => { if (event.currentTarget.getAttribute('aria-disabled') !== 'true') wikiGo(action); },
  }, icon(iconName));
  // named for what they move through: the bar at the top has the app's own Back and Forward
  const back = tool('back', 'Previous wiki page', 'back');
  const forward = tool('forward', 'Next wiki page', 'forward');
  const reload = tool('refresh', 'Reload the wiki page', 'reload');
  const pageTitle = h('span', { class: 'wiki-page-title' });
  const spinner = h('span', { class: 'loading-bar wiki-loading', role: 'status', 'aria-label': 'Loading the page', hidden: true });
  const note = h('p', { class: 'wiki-note', role: 'status' });
  const problem = h('p', { class: 'wiki-problem', role: 'alert', hidden: true });
  const toolbar = h('div', { class: 'wiki-toolbar', role: 'toolbar', 'aria-label': 'Wiki page', hidden: true },
    h('span', { class: 'wiki-toolbar-label', 'aria-hidden': 'true' }, 'In the wiki'),
    back, forward, reload, pageTitle, spinner, note, problem);

  const page = h('div', { class: 'wiki-page' });
  const guide = createGuideView(app);
  const main = h('div', { class: 'wiki-main' }, head, toolbar, guide.el, page);
  const el = h('div', { class: 'screen wiki-screen' }, side, main);

  /* ---- the native view ---------------------------------------------------------------------- */

  let shown = false; // the app has been asked to show the view
  let shownUrl = null;
  let shownAt = '';
  let waiting = 0; // wiki.show requests not yet answered
  let timer = 0;

  const dialogOpen = () => [...document.querySelectorAll(DIALOGS)].some(element => element.checkVisibility());

  function area() {
    if (!ui.active || ui.tab !== 'wiki' || !ui.pageUrl || dialogOpen()) return null;
    const box = page.getBoundingClientRect();
    if (box.width < 1 || box.height < 1) return null;
    return { x: box.left, y: box.top, width: box.width, height: box.height, viewport: window.innerWidth };
  }

  // Tells the app where the view belongs, or that it must not be seen.
  function sync() {
    timer = 0;
    const rect = area();
    if (!rect) {
      if (shown) {
        shown = false;
        app.call('wiki.hide').catch(failed);
      }
      return;
    }
    const at = JSON.stringify(rect);
    if (!shown || shownUrl !== ui.pageUrl) {
      shown = true;
      shownUrl = ui.pageUrl;
      shownAt = at;
      waiting += 1;
      app.call('wiki.show', { url: ui.pageUrl, ...rect }).catch(failed).finally(() => { waiting -= 1; });
    } else if (at !== shownAt) {
      shownAt = at;
      app.call('wiki.move', rect).catch(failed);
    }
  }
  const schedule = () => { timer ||= setTimeout(sync, 0); };

  const failed = error => app.toast(`The wiki page: ${error.message}`, { kind: 'error' });
  const wikiGo = action => app.call('wiki.go', { action }).catch(failed);

  new ResizeObserver(schedule).observe(page);
  window.addEventListener('resize', schedule);
  new MutationObserver(schedule).observe(document.body, {
    subtree: true, childList: true, attributes: true, attributeFilter: ['open', 'hidden', 'aria-modal', 'role'],
  });

  let noteTimer = 0;
  app.on('wiki.refused', () => {
    clearTimeout(noteTimer);
    ui.note = REFUSED;
    renderToolbar();
    noteTimer = setTimeout(() => { ui.note = ''; renderToolbar(); }, 8000);
  });

  app.on('wiki.changed', state => {
    ui.view = state;
    // While a quest is being chosen, the old page's news must not change the choice back.
    if (ui.tab === 'wiki' && !ui.choosing && waiting === 0 && ui.pageUrl && safeWikiUrl(state.url)) {
      ui.pageUrl = state.url; // the player's place in the wiki, to come back to
      shownUrl = state.url;
      if (state.questIds?.length && !state.questIds.includes(ui.selected)) follow(state.questIds);
    }
    renderToolbar();
    renderPage();
  });

  // Alt+number pressed while the wiki page had the keyboard.
  app.on('wiki.key', ({ key }) => window.dispatchEvent(new KeyboardEvent('keydown', { key, altKey: true })));

  /* ---- data --------------------------------------------------------------------------------- */

  const rowById = id => ui.rows?.find(row => row.id === id) ?? null;

  let loadToken = 0;
  async function load({ quiet = false } = {}) {
    const token = ++loadToken;
    if (!quiet) { ui.rows = null; ui.error = null; renderList(); }
    try {
      const rows = await app.call('quests.list');
      if (token !== loadToken) return;
      ui.rows = rows;
      ui.error = null;
    } catch (error) {
      if (token !== loadToken) return;
      if (!ui.rows) ui.error = error.message;
      else app.toast(`Could not refresh the quests: ${error.message}`, { kind: 'error' });
    }
    ui.loaded = ui.rows !== null;
    if (ui.selected && ui.rows && !rowById(ui.selected)) clearSelection();
    renderList();
    renderHead();
    renderPage();
    renderPanels();
    if (ui.asked && ui.rows) choose(ui.asked, ui.askedTab);
    schedule();
  }

  async function loadDetail(id) {
    try {
      ui.details.set(id, { data: await app.call('quests.get', { id }) });
    } catch (error) {
      ui.details.set(id, { ...ui.details.get(id), error: error.message });
    }
  }

  // The data is normally there at once. Drawing "Loading…" first would resize the page under it twice.
  async function detailFor(id) {
    if (ui.details.get(id)?.data) return;
    const late = setTimeout(renderHead, 200);
    await loadDetail(id);
    clearTimeout(late);
  }

  function clearSelection() {
    ui.selected = null;
    ui.pageUrl = null;
    ui.choosing = false;
    renderHead();
    renderToolbar();
    renderPage();
    renderPanels();
    schedule();
  }

  function mark(id) {
    ui.selected = id;
    // a quest can join while another screen is on show, and the address is that screen's then
    if (ui.active) moved('wiki', id);
    renderList();
    list.querySelector('[aria-current="true"]')?.scrollIntoView({ block: 'nearest' });
  }

  // Picked on this screen: where you were is one step back.
  function pick(id) {
    if (id !== ui.selected) leaving();
    choose(id);
  }

  // A quest picked by the player: its guide, unless the wiki page was asked for. `at` is a page of the wiki
  // to come back to.
  async function choose(id, tab, at) {
    ui.asked = null;
    ui.askedTab = null;
    if (!rowById(id)) {
      app.toast('That quest is not in the list for this mode.', { kind: 'error' });
      return;
    }
    ui.choosing = true;
    ui.tab = tab === 'wiki' ? 'wiki' : 'guide';
    ui.note = '';
    mark(id);
    renderPanels();
    sync(); // the page of the quest before must not lie over the new guide
    await detailFor(id);
    if (ui.selected !== id) return;
    ui.choosing = false;
    ui.pageUrl = safeWikiUrl(at) ?? safeWikiUrl(ui.details.get(id)?.data?.wikiUrl);
    if (ui.view && ui.view.url !== ui.pageUrl) ui.view = null; // the last page's title and error
    shownUrl = null; // ask for the page even if the view was last sent there
    renderHead();
    renderToolbar();
    renderPage();
    renderPanels();
    sync();
  }

  /* ---- the tabs ------------------------------------------------------------------------------ */

  function setTab(tab) {
    if (tab === ui.tab) return;
    ui.tab = tab;
    renderHead();
    renderToolbar();
    renderPage();
    renderPanels();
    sync(); // the page's view is hidden at once when the guide shows
    head.querySelector(`[data-focus="tab:${tab}"]`)?.focus();
  }

  function renderPanels() {
    const row = ui.selected ? rowById(ui.selected) : null;
    const onGuide = Boolean(row) && ui.tab === 'guide';
    page.hidden = onGuide;
    if (onGuide) guide.show(row.id, row.status, row.maps);
    else if (row) guide.hide();
    else guide.clear();
  }

  function tabs() {
    const tab = (id, label, iconName) => h('button', {
      type: 'button', role: 'tab', class: 'tab', 'aria-selected': ui.tab === id, tabIndex: ui.tab === id ? 0 : -1,
      dataset: { focus: `tab:${id}` },
      onclick: () => setTab(id),
      onkeydown: event => {
        if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
        event.preventDefault();
        setTab(id === 'guide' ? 'wiki' : 'guide');
      },
    }, icon(iconName), label);
    return h('div', { class: 'tabs wiki-tabs', role: 'tablist', 'aria-label': 'About the quest' },
      tab('guide', 'Guide', 'list'), tab('wiki', 'Wiki page', 'wiki'));
  }

  // The player went to another quest's page inside the wiki: the list and the data follow.
  async function follow(ids) {
    const found = ids.map(rowById).filter(Boolean);
    const next = found.find(row => row.status === 'active') ?? found.find(row => row.status === 'available')
      ?? found.find(row => !isSetAside(row)) ?? found[0];
    if (!next) return;
    mark(next.id);
    await detailFor(next.id);
    renderHead();
  }

  /* ---- drawing the list --------------------------------------------------------------------- */

  function options(element, entries, value) {
    const key = JSON.stringify(entries);
    if (element.dataset.entries !== key) {
      element.dataset.entries = key; // filling it again would close an open list
      fill(element, entries.map(([id, label]) => h('option', { value: id }, label)));
    }
    element.value = entries.some(([key]) => key === value) ? value : '';
  }

  // `anyStatus` for the quests set aside: they stand apart whatever status is picked.
  function matches(row, { anyStatus = false } = {}) {
    const { trader, map } = ui.filters;
    const status = anyStatus ? '' : ui.filters.status;
    if (trader && row.trader.name !== trader) return false;
    if (map === ANY_LOCATION ? row.maps.length : map && !row.maps.some(m => m.map === map)) return false;
    if (status === 'open' ? !['active', 'available'].includes(row.status) : status && row.status !== status) return false;
    const query = ui.search.trim().toLowerCase();
    return !query || [questName(row), row.trader.name, ...row.maps.map(m => m.name)]
      .some(text => String(text).toLowerCase().includes(query));
  }

  function entry(row) {
    return h('li', null, h('button', {
      type: 'button', class: `wiki-quest focus-inset status-${row.status}`, dataset: { id: row.id },
      'aria-current': row.id === ui.selected ? 'true' : 'false',
      onclick: () => pick(row.id),
    },
    image(row.trader.imageUrl, { fallback: () => h('span', { class: 'initials' }, String(row.trader.name).slice(0, 2)), className: 'portrait' }),
    h('span', { class: 'wiki-quest-text' },
      h('span', { class: 'wiki-quest-name' }, questName(row)),
      h('span', { class: 'wiki-quest-sub' }, h('span', null, row.trader.name), statusChip(row.status)))));
  }

  function renderList() {
    const rows = ui.rows ?? [];
    const traders = [...new Set(rows.map(row => row.trader.name))].sort((a, b) => a.localeCompare(b));
    const maps = new Map(rows.flatMap(row => row.maps.filter(m => m.map !== 'ground-zero-tutorial').map(m => [m.map, m.name])));
    options(traderSelect, [['', 'All traders'], ...traders.map(name => [name, name])], ui.filters.trader);
    options(mapSelect, [['', 'All maps'], ...[...maps].sort((a, b) => a[1].localeCompare(b[1])), [ANY_LOCATION, 'Any location']], ui.filters.map);
    options(statusSelect, STATUS_FILTERS, ui.filters.status);

    const focused = list.contains(document.activeElement) ? document.activeElement.dataset.id : null;
    const top = list.scrollTop;
    if (ui.error && !ui.rows) {
      count.textContent = '';
      fill(list, errorState('Could not load your quests', ui.error, () => load()));
      return;
    }
    if (!ui.rows) {
      count.textContent = '';
      fill(list, loadingState('Loading quests…'));
      return;
    }
    // the open quest stays listed whatever the filters say
    const listed = rows.filter(row => !isSetAside(row));
    const found = listed.filter(row => row.id === ui.selected || matches(row));
    const aside = rows.filter(row => isSetAside(row) && (row.id === ui.selected || matches(row, { anyStatus: true })));
    count.textContent = found.length === listed.length ? `${listed.length} quests` : `${found.length} of ${listed.length} quests`;
    if (!found.length && !aside.length) {
      fill(list, emptyState(rows.length
        ? { iconName: 'search', title: 'Nothing matches', actions: [h('button', { type: 'button', class: 'btn', onclick: showAll }, 'Show all')] }
        : { iconName: 'quests', title: 'No quests yet', text: 'No quests are known for this mode.' }));
      return;
    }
    fill(list, STATUSES.map(([status, label]) => {
      const group = found.filter(row => row.status === status).sort(byName);
      return group.length
        ? h('section', { class: 'wiki-group' }, h('h2', null, `${label} (${group.length})`), h('ul', null, group.map(entry)))
        : null;
    }), aside.length ? asideGroup(aside) : null);
    list.scrollTop = top;
    if (focused) list.querySelector(`[data-id="${CSS.escape(focused)}"]`)?.focus({ preventScroll: true });
  }

  function asideGroup(aside) {
    const group = h('details', { class: 'wiki-group wiki-aside', open: ui.asideOpen || aside.some(row => row.id === ui.selected) },
      h('summary', null, `${SET_ASIDE} (${aside.length})`),
      h('ul', null, [...aside].sort(byName).map(entry)));
    group.addEventListener('toggle', () => { ui.asideOpen = group.open; });
    return group;
  }

  function showAll() {
    ui.filters = { trader: '', map: '', status: '' };
    remember('wiki-filters', ui.filters);
    search.value = '';
    ui.search = '';
    renderList();
  }

  // The arrows only move the focus: opening loads a page, so it takes Enter or a click.
  function onListKeys(event) {
    const button = event.target.closest('.wiki-quest');
    if (!button || !['ArrowUp', 'ArrowDown', 'Home', 'End'].includes(event.key)) return;
    const all = [...list.querySelectorAll('.wiki-quest')].filter(b => !b.closest('details:not([open])'));
    const next = event.key === 'Home' ? 0 : event.key === 'End' ? all.length - 1
      : all.indexOf(button) + (event.key === 'ArrowDown' ? 1 : -1);
    if (next < 0) search.focus();
    else all[Math.min(next, all.length - 1)].focus();
    event.preventDefault();
  }

  /* ---- drawing the quest -------------------------------------------------------------------- */

  const questLink = (id, label) => (rowById(id)
    ? h('button', { type: 'button', class: 'link', dataset: { focus: `quest:${id}` }, onclick: () => pick(id) }, label)
    : h('span', null, label));

  const block = (title, content) => h('div', { class: 'wiki-block' }, h('h3', null, title), content);

  // Three stacks: how the quest hangs together, what to do, and what it needs and gives. The guide
  // has its own steps and needs, so under it come only the other quests and the rewards.
  function facts(row, detail, { forGuide = false } = {}) {
    // the guide of a quest not started says at its top what it takes to get it
    const atTop = forGuide && (row.status === 'locked' || row.status === 'available');
    const { fromGuides } = row; // its line is what the guides say, not all there may be
    const needs = detail.requirements.filter(r => r.kind !== 'level' && r.kind !== 'loyalty'
      && !(atTop && !r.counted?.length && ['standing', 'questCount', 'dialogue', 'delay', 'other'].includes(r.kind)));
    const keys = detail.requiredKeys ?? [];
    const rewards = detail.rewards ?? [];
    const unlocks = detail.unlocks ?? [];
    const links = [
      block('Before this', needs.length
        ? h('ul', { class: 'wiki-needs' }, needs.map(need => {
          const [markName, word, cls] = need.met === true ? ['check', 'met', 'met']
            : need.met === false ? ['cross', 'not met', 'unmet'] : ['question', 'the app cannot check this', 'unknown'];
          return h('li', { class: cls }, icon(markName, { title: word }), need.questId ? questLink(need.questId, need.text) : h('span', null, need.text, countedQuests(need, questLink)));
        }))
        : h('p', { class: 'hint' }, fromGuides ? 'No earlier quest is listed.' : 'No earlier quest is needed.')),
      block('Unlocks', unlocks.length
        ? h('ul', { class: 'wiki-unlocks' }, unlocks.map(quest => h('li', null, questLink(quest.id, quest.name))))
        : h('p', { class: 'hint' }, fromGuides ? 'No later quest is listed.' : 'No quest needs this one.')),
    ];
    const tasks = block('Objectives', detail.objectives.length
      ? h('ul', { class: 'wiki-objectives' }, detail.objectives.map(objective => h('li', { class: objective.done ? 'done' : '' },
        icon(objective.done ? 'check' : typeKey(objective.type), { title: objective.done ? 'done' : undefined }),
        h('span', null, objective.text,
          objective.optional ? h('span', { class: 'optional' }, 'optional') : null,
          objective.foundInRaid ? h('span', { class: 'optional' }, 'found in raid') : null,
          objective.target ? h('span', { class: 'optional' }, `${objective.count ?? 0} / ${objective.target}`) : null))))
      : h('p', { class: 'hint' }, 'No objectives listed.'));
    const goods = [
      keys.length && !forGuide ? block('Keys needed', h('ul', { class: 'item-row' }, keys.map(item => itemTile(item)))) : null,
      rewards.length ? block('Rewards', h('ul', { class: 'item-row' }, rewards.map(rewardTile))) : null,
    ];
    return h('div', { class: 'wiki-columns' }, h('div', null, links), forGuide ? null : h('div', null, tasks), h('div', null, goods));
  }

  // Said here once, so that the steps need not repeat it.
  function mapLine(row) {
    const names = row.maps.filter(m => m.map !== 'ground-zero-tutorial').map(m => m.name);
    if (!names.length) return null;
    // beyond a few, the buttons beside this line name them
    return h('span', { class: 'wiki-maps' }, icon('maps'), names.length > 3 ? `${names.length} maps` : names.join(', '));
  }

  function renderHead() {
    const row = ui.selected ? rowById(ui.selected) : null;
    head.hidden = !row;
    if (!row) return;
    const entryFor = ui.details.get(row.id);
    const detail = entryFor?.data;
    const pins = new Set(detail?.objectives.filter(o => o.pinIds.length).flatMap(o => o.maps) ?? []);
    const toggle = h('button', {
      type: 'button', class: 'btn small wiki-toggle', 'aria-expanded': !ui.closed, dataset: { focus: 'toggle' },
      onclick: () => {
        ui.closed = !ui.closed;
        remember('wiki-header-closed', ui.closed);
        renderHead();
        head.querySelector('.wiki-toggle')?.focus();
      },
    }, icon(ui.closed ? 'down' : 'up'), ui.closed ? 'Show details' : 'Hide details');

    const focused = head.contains(document.activeElement) ? document.activeElement.dataset.focus : null;
    const scrolled = head.dataset.quest === row.id ? head.querySelector('.wiki-facts')?.scrollTop ?? 0 : 0;
    head.dataset.quest = row.id;
    fill(head,
      h('div', { class: 'wiki-title-row' },
        image(row.trader.imageUrl, { className: 'portrait', fallback: () => h('span', { class: 'initials' }, String(row.trader.name).slice(0, 2)) }),
        h('div', { class: 'wiki-title' },
          h('h2', null, questName(row)),
          h('p', { class: 'wiki-meta' },
            h('span', null, `From ${row.trader.name}`),
            row.loyaltyLevel ? h('span', null, `Loyalty level ${roman(row.loyaltyLevel)}`) : null,
            row.minLevel ? h('span', null, `Player level ${row.minLevel}`) : null,
            mapLine(row),
            statusChip(row.status))),
        h('div', { class: 'wiki-actions' },
          row.maps.map(map => h('button', {
            type: 'button', class: `btn small${pins.has(map.map) ? ' primary' : ''}`, dataset: { focus: `map:${map.map}` },
            title: `Show this quest on the ${map.name} map`,
            onclick: () => go('maps', map.map, { quest: row.id }),
          }, icon('maps'), `Show on ${map.name}`)),
          row.known && ui.tab === 'wiki' ? toggle : null)),
      tabs(),
      row.known && !ui.closed && ui.tab === 'wiki'
        ? h('div', { class: 'wiki-facts' }, detail ? facts(row, detail)
          : entryFor?.error ? errorState('Could not load this quest', entryFor.error, async () => { await loadDetail(row.id); choose(row.id); })
            : h('p', { class: 'hint', role: 'status' }, 'Loading…'))
        : null);
    guide.setFooter(detail && row.known ? facts(row, detail, { forGuide: true }) : null);
    if (scrolled) head.querySelector('.wiki-facts')?.scrollTo(0, scrolled);
    if (focused) head.querySelector(`[data-focus="${CSS.escape(focused)}"]`)?.focus({ preventScroll: true });
  }

  /* ---- the toolbar and what lies under the page ---------------------------------------------- */

  function renderToolbar() {
    const state = ui.view;
    toolbar.hidden = !ui.pageUrl || ui.tab !== 'wiki';
    back.setAttribute('aria-disabled', String(!state?.canGoBack));
    forward.setAttribute('aria-disabled', String(!state?.canGoForward));
    pageTitle.textContent = state?.title ?? '';
    pageTitle.title = state?.title ?? '';
    spinner.hidden = !state?.loading;
    fill(note, ui.note ? [icon('info'), h('span', null, ui.note)] : null);
    const error = state?.error ?? '';
    problem.hidden = !error;
    if (problem.dataset.message !== error) { // filling it again would announce it again
      problem.dataset.message = error;
      fill(problem, error
        ? [icon('warning'), h('span', null, error),
          h('button', { type: 'button', class: 'btn small', onclick: () => wikiGo('reload') }, icon('refresh'), 'Try again')]
        : null);
    }
  }

  // Seen only while the native view is not there: before the first page, when a page did not
  // arrive, for quests without one, and in a plain browser.
  function renderPage() {
    const row = ui.selected ? rowById(ui.selected) : null;
    if (!row) {
      fill(page, emptyState({ iconName: 'wiki', title: 'Pick a quest', text: 'Its guide opens here, with the wiki page beside it.' }));
    } else if (ui.choosing) {
      fill(page, loadingState('Loading the wiki page…'));
    } else if (!ui.pageUrl) {
      const text = row.known ? 'This quest has no wiki page.' : 'tarkov.dev does not list this quest, so there is no wiki page for it.';
      fill(page, emptyState({ iconName: 'wiki', title: 'No wiki page', text }));
    } else if (ui.view?.error) {
      fill(page, errorState('The wiki page did not load', `${ui.view.error} What the app knows about the quest stays above.`, () => wikiGo('reload')));
    } else if (app.mock) {
      fill(page, h('div', { class: 'wiki-placeholder' },
        icon('wiki'),
        h('p', null, 'The live wiki page appears here inside the app.'),
        h('p', { class: 'wiki-placeholder-url' }, ui.pageUrl)));
    } else {
      fill(page, loadingState('Loading the wiki page…'));
    }
  }

  app.on('quests', async () => {
    if (!ui.loaded) return;
    const open = ui.selected;
    const kept = ui.details.get(open);
    ui.details.clear();
    if (kept) ui.details.set(open, kept);
    await load({ quiet: true });
    guide.refresh();
    if (ui.selected && ui.selected === open) {
      await loadDetail(open);
      renderHead();
    }
  });
  app.on('state', ({ state, previous }) => {
    if (!ui.loaded) return;
    if (previous && previous.mode !== state.mode) {
      ui.details.clear();
      clearSelection();
      load();
    }
  });

  /* ---- back and forward --------------------------------------------------------------------- */

  function restore(state) {
    ui.active = true;
    Object.assign(ui, { search: state.search, filters: { ...state.filters }, closed: state.closed, asideOpen: state.asideOpen });
    search.value = ui.search;
    guide.reopen(state.guide);
    if (!ui.loaded) {
      ui.asked = state.selected;
      ui.askedTab = state.tab;
      load();
    } else if (!state.selected) {
      clearSelection();
      renderList();
    } else if (state.selected !== ui.selected) {
      renderList();
      choose(state.selected, state.tab, state.pageUrl);
    } else {
      ui.tab = state.tab;
      if (state.pageUrl && state.pageUrl !== ui.pageUrl) {
        ui.pageUrl = safeWikiUrl(state.pageUrl);
        shownUrl = null;
      }
      renderList();
      renderHead();
      renderToolbar();
      renderPage();
      renderPanels();
    }
    schedule();
  }

  function isAt(route) {
    const quest = route.arg || null;
    const tab = route.params.get('tab');
    return (!quest || quest === ui.selected) && (!tab || tab === ui.tab);
  }

  renderList();
  renderPage();

  return {
    el,
    place() {
      const row = ui.selected ? rowById(ui.selected) : null;
      return row ? `Wiki: ${questName(row)}` : 'Wiki';
    },
    isAt,
    snapshot: () => ({
      selected: ui.selected, tab: ui.tab, search: ui.search, filters: { ...ui.filters }, closed: ui.closed,
      asideOpen: ui.asideOpen, pageUrl: ui.tab === 'wiki' ? ui.pageUrl : null, guide: guide.opened(),
    }),
    restore,
    scrollers: () => ({ quests: list, guide: guide.el, facts: head.querySelector('.wiki-facts') }),
    show(route) {
      ui.active = true;
      if (route.arg) {
        ui.asked = route.arg;
        ui.askedTab = route.params?.get('tab') ?? null;
      }
      if (!ui.loaded) load();
      else if (ui.asked) choose(ui.asked, ui.askedTab);
      else renderPanels();
      schedule();
    },
    hide() {
      ui.active = false;
      sync();
    },
  };
}
