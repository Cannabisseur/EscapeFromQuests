// The quest list: tabs, search, filters, sortable columns and rows that open in place.
import { fill, h, image } from '../dom.js';
import { STATUS_ICON, STATUS_WORD, formatDateTime, plural, roman, seenShort, typeKey, typeName } from '../format.js';
import { icon } from '../icons.js';
import { recall, remember } from '../app.js';
import { go } from '../router.js';
import { emptyState, errorState } from '../ui/states.js';
import { SET_ASIDE, isNamed, isSetAside, questDetail, questName } from './quest-detail.js';
import { createOperationalTab } from './operational.js';
import { createStoryTab } from './story.js';
import { createSuggestions } from './suggestions.js';

const TABS = [
  { id: 'story', label: 'Story', icon: 'story' },
  { id: 'side', label: 'Side', icon: 'side' },
  { id: 'operational', label: 'Operational', icon: 'operational' },
];

const FILTERS = [
  { id: 'active', label: 'Active', statuses: ['active'] },
  { id: 'available', label: 'Available', statuses: ['available'] },
  { id: 'finished', label: 'Finished and failed', statuses: ['complete', 'failed'] },
  { id: 'locked', label: 'Locked', statuses: ['locked'] },
];

const STATUS_ORDER = { active: 0, available: 1, locked: 2, complete: 3, failed: 4 };
const ROW_FIELDS = ['id', 'name', 'known', 'group', 'trader', 'type', 'loyaltyLevel', 'minLevel', 'maps', 'status', 'source', 'since', 'objectivesDone', 'objectivesTotal', 'pinCount', 'removed', 'eventOver', 'eventEndUnknown', 'oldName', 'gameProgress', 'fromGuides'];

const compareText = (a, b) => String(a).localeCompare(String(b), 'en', { sensitivity: 'base', numeric: true });
const locationText = row => {
  if (!row.known && !row.maps.length) return 'unknown';
  if (!row.maps.length) return 'Any location';
  if (row.maps.length <= 2) return row.maps.map(m => m.name).join(', ');
  return `${row.maps.length} maps`;
};
const progressRatio = row => {
  if (row.status === 'complete') return 2;
  if (row.status !== 'active') return -1;
  if (row.gameProgress) return row.gameProgress.percent / 100;
  return row.objectivesTotal ? row.objectivesDone / row.objectivesTotal : -1;
};

const COLUMNS = [
  { id: 'trader', label: 'Trader', sort: (a, b) => compareText(a.trader.name, b.trader.name) },
  { id: 'type', label: 'Type', sort: (a, b) => compareText(typeName(a.type), typeName(b.type)) },
  { id: 'level', label: 'Level', sort: (a, b) => (a.loyaltyLevel ?? 9) - (b.loyaltyLevel ?? 9) || (a.minLevel ?? 0) - (b.minLevel ?? 0) },
  { id: 'name', label: 'Task', sort: (a, b) => compareText(questName(a), questName(b)) },
  { id: 'location', label: 'Location', sort: (a, b) => compareText(a.maps[0]?.name ?? '￿', b.maps[0]?.name ?? '￿') },
  { id: 'status', label: 'Status', sort: (a, b) => STATUS_ORDER[a.status] - STATUS_ORDER[b.status] || compareText(b.since ?? '', a.since ?? '') },
  { id: 'progress', label: 'Progress', title: 'A percentage is what the game showed in your Tasks screenshot; otherwise the objectives ticked. The logs hold no progress.', sort: (a, b) => progressRatio(a) - progressRatio(b), first: -1 },
];

export function createQuestsScreen(app) {
  const ui = {
    tab: 'side',
    search: '',
    filters: recall('quest-filters', { active: true, available: false, finished: false, locked: false }),
    sort: recall('quest-sort', { column: 'trader', direction: 1 }),
    rows: null,
    error: null,
    expanded: null,
    reveal: null,
    settle: null,
    loaded: false,
    details: new Map(), // id -> { data } | { error }
    drafts: new Map(), // id -> name being typed
    busy: new Map(), // id -> Set of controls waiting for the app
    opened: new Set(), // long lists and finished blocks opened in the quest details
    asideOpen: false, // the group of quests probably gone from the game
  };
  app.holdsUnsaved(() => [...ui.drafts].some(([id, name]) => {
    const row = ui.rows?.find(r => r.id === id);
    return name.trim() !== '' && !(row && isNamed(row) && row.name === name.trim());
  }));

  /* ---- static parts ------------------------------------------------------------------------ */

  const tabButtons = TABS.map(tab => h('button', {
    type: 'button', class: 'tab', role: 'tab', id: `tab-${tab.id}`, 'aria-controls': 'quest-panel',
    dataset: { tab: tab.id },
    onclick: () => selectTab(tab.id),
  }, icon(tab.icon), h('span', null, tab.label)));
  const tabs = h('div', { class: 'tabs', role: 'tablist', 'aria-label': 'Quest kind' }, tabButtons);
  tabs.addEventListener('keydown', event => {
    const step = event.key === 'ArrowRight' ? 1 : event.key === 'ArrowLeft' ? -1 : 0;
    if (!step) return;
    event.preventDefault();
    const index = TABS.findIndex(t => t.id === ui.tab);
    const next = TABS[(index + step + TABS.length) % TABS.length].id;
    selectTab(next);
    tabButtons.find(b => b.dataset.tab === next).focus();
  });

  const search = h('input', {
    type: 'search', class: 'search-field', placeholder: 'Search', 'aria-label': 'Search quests by name, trader or map',
    autocomplete: 'off', spellcheck: 'false', dataset: { mainFocus: '' },
  });
  search.addEventListener('input', () => { ui.search = search.value; renderList(); });
  search.addEventListener('keydown', event => {
    if (event.key === 'Escape' && search.value) { search.value = ''; ui.search = ''; renderList(); }
    if (event.key === 'ArrowDown') { event.preventDefault(); tbody.querySelector('.quest-name')?.focus(); }
  });
  const searchBox = h('div', { class: 'search-box' }, search, icon('search'));

  const filterInputs = new Map();
  const filterCounts = new Map();
  const filterBar = h('div', { class: 'filters', role: 'group', 'aria-label': 'Show quests that are' },
    FILTERS.map(filter => {
      const input = h('input', { type: 'checkbox', checked: Boolean(ui.filters[filter.id]) });
      input.addEventListener('change', () => {
        ui.filters[filter.id] = input.checked;
        remember('quest-filters', ui.filters);
        renderList();
      });
      const count = h('span', { class: 'count' });
      filterInputs.set(filter.id, input);
      filterCounts.set(filter.id, count);
      return h('label', { class: 'check' }, input, h('span', null, filter.label), count);
    }));
  const logsOff = h('p', { class: 'logs-off' }, icon('warning'), 'Log reading is off: statuses change only when you set them.');
  const hiddenNote = h('p', { class: 'hidden-note' });
  const filterRow = h('div', { class: 'filter-row' }, filterBar, hiddenNote, logsOff);

  const headerButtons = new Map();
  const headRow = h('tr', null, COLUMNS.map(column => {
    const button = h('button', {
      type: 'button', class: 'sort focus-inset', title: column.title ?? `Sort by ${column.label.toLowerCase()}`,
      onclick: () => sortBy(column.id),
    }, h('span', null, column.label), h('span', { class: 'sort-mark', 'aria-hidden': 'true' }));
    const cell = h('th', { scope: 'col', class: `c-${column.id}` }, button);
    headerButtons.set(column.id, { cell, button });
    return cell;
  }));
  const tbody = h('tbody');
  const table = h('table', { class: 'quest-table' },
    h('caption', { class: 'visually-hidden' }, 'Quests'),
    h('thead', null, headRow), tbody);
  const stateSlot = h('div', { class: 'list-state' });
  const scroller = h('div', { class: 'table-scroll' }, table, stateSlot);
  tbody.addEventListener('keydown', onRowKeys);

  const suggestions = createSuggestions(app, { open: id => go('quests', '', { quest: id }), confirm: confirmSuggestions });
  const mainColumn = h('div', { class: 'quest-main' }, filterRow, scroller);
  const listPanel = h('div', { class: 'quest-body' }, suggestions.el, mainColumn);
  const laterPanel = h('div', { class: 'quest-later' });
  const tabScreens = { story: createStoryTab(app), operational: createOperationalTab(app) }; // tabs that draw themselves
  const panel = h('div', { class: 'quest-panel', id: 'quest-panel', role: 'tabpanel' }, listPanel, laterPanel);
  const head = h('div', { class: 'quest-head' }, h('h1', { class: 'visually-hidden' }, 'Quests'), tabs, searchBox);
  const el = h('div', { class: 'screen quests-screen' }, head, panel);

  /* ---- data -------------------------------------------------------------------------------- */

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
    ui.loaded = true;
    if (ui.reveal && ui.rows) reveal(ui.reveal);
    else renderList();
    if (ui.expanded) loadDetail(ui.expanded);
  }

  async function loadDetail(id) {
    try {
      const data = await app.call('quests.get', { id });
      ui.details.set(id, { data });
    } catch (error) {
      ui.details.set(id, { ...ui.details.get(id), error: error.message });
    }
    if (ui.expanded !== id) return;
    renderList();
    settle();
  }

  const busyFor = id => {
    if (!ui.busy.has(id)) ui.busy.set(id, new Set());
    return ui.busy.get(id);
  };

  // Folds the app's answer (a row, or a whole detail) into what is shown.
  function apply(result) {
    if (!result?.id || !ui.rows) return;
    const index = ui.rows.findIndex(r => r.id === result.id);
    if (index >= 0) {
      const row = { ...ui.rows[index] };
      for (const field of ROW_FIELDS) if (field in result) row[field] = result[field];
      ui.rows[index] = row;
    }
    if (result.objectives) ui.details.set(result.id, { data: result });
  }

  async function mutate(id, control, method, params) {
    const busy = busyFor(id);
    if (busy.has(control)) return false;
    busy.add(control);
    renderList();
    let ok = false;
    try {
      apply(await app.call(method, params));
      ok = true;
    } catch (error) {
      app.toast(`Not saved: ${error.message}`, { kind: 'error' });
    }
    busy.delete(control);
    renderList();
    return ok;
  }

  async function confirmSuggestions(ids) {
    let done = 0;
    for (const id of ids) {
      try {
        apply(await app.call('quests.override', { id, status: 'complete' }));
        done += 1;
      } catch (error) {
        app.toast(`Not saved: ${error.message}`, { kind: 'error' });
        break;
      }
    }
    await app.refreshSuggestions();
    renderList();
    if (done) app.toast(`${plural(done, 'quest')} marked as finished.`);
  }

  const handlersFor = row => ({
    busy: busyFor(row.id),
    opened: ui.opened, // long lists and finished blocks
    fold: key => {
      if (!ui.opened.delete(key)) ui.opened.add(key);
      renderList();
    },
    mapName: map => app.state.mapNames.get(map) ?? map,
    taskScreens: app.state.appState?.readTaskScreens !== false,
    tick: (objective, done, count) => mutate(row.id, objective.id, 'objectives.set', { questId: row.id, objectiveId: objective.id, done, count }),
    setStatus: status => mutate(row.id, 'status', 'quests.override', { id: row.id, status }),
    saveName: async name => {
      if (await mutate(row.id, 'name', 'quests.name', { id: row.id, name })) {
        ui.drafts.delete(row.id);
        app.toast(name ? 'Name saved.' : 'Name removed.');
      }
    },
    showOnMap: (map, objectiveId) => go('maps', map, { quest: row.id, objective: objectiveId ?? '' }),
    open: id => go('quests', '', { quest: id }),
    nameDraft: {
      get: () => ui.drafts.get(row.id),
      set: value => ui.drafts.set(row.id, value),
    },
  });

  /* ---- list -------------------------------------------------------------------------------- */

  const inFilter = row => FILTERS.some(f => ui.filters[f.id] && f.statuses.includes(row.status));
  const inSearch = row => {
    const query = ui.search.trim().toLowerCase();
    if (!query) return true;
    return [questName(row), row.trader.name, typeName(row.type), ...row.maps.filter(m => m.map !== 'ground-zero-tutorial').map(m => m.name)]
      .some(text => String(text).toLowerCase().includes(query));
  };

  function sortedRows(rows) {
    const column = COLUMNS.find(c => c.id === ui.sort.column) ?? COLUMNS[0];
    return [...rows].sort((a, b) => ui.sort.direction * column.sort(a, b) || compareText(questName(a), questName(b)));
  }

  function sortBy(column) {
    const first = COLUMNS.find(c => c.id === column)?.first ?? 1;
    ui.sort = { column, direction: ui.sort.column === column ? -ui.sort.direction : first };
    remember('quest-sort', ui.sort);
    renderList();
  }

  function toggle(id) {
    ui.expanded = ui.expanded === id ? null : id;
    ui.settle = ui.expanded;
    renderList();
    if (ui.expanded) loadDetail(id);
  }

  // Once the opened quest has its content, move it up if it does not fit where it is (as the
  // game's list does). The header row stays above it.
  function settle() {
    const id = ui.settle;
    if (!id || ui.expanded !== id || !ui.details.get(id)) return;
    ui.settle = null;
    const row = tbody.querySelector(`tr[data-id="${CSS.escape(id)}"]`);
    const detail = row?.nextElementSibling;
    if (!detail) return;
    const view = scroller.getBoundingClientRect();
    const header = headRow.getBoundingClientRect().height;
    const top = row.getBoundingClientRect().top;
    if (top < view.top + header || detail.getBoundingClientRect().bottom > view.bottom) {
      scroller.scrollTop += top - view.top - header - 3;
    }
  }

  function levelCell(row) {
    return h('span', { class: 'level' },
      row.loyaltyLevel
        ? h('span', { class: 'level-badge', title: `Loyalty level ${row.loyaltyLevel}` }, roman(row.loyaltyLevel))
        : h('span', { class: 'level-none', title: 'No loyalty level' }, icon('list'), h('span', { class: 'visually-hidden' }, 'no loyalty level')),
      row.minLevel ? h('span', { class: 'min-level', title: `Needs player level ${row.minLevel}` }, `lv ${row.minLevel}`) : null);
  }

  // Two different things, drawn differently: the game's own percentage (from a Tasks screenshot)
  // has a bar; what was ticked here is a count with the word "ticked".
  function progressCell(row) {
    const seen = row.status === 'active' ? row.gameProgress : null;
    if (seen) {
      const percent = Math.max(0, Math.min(100, Math.round(seen.percent)));
      const full = `Read from your Tasks screenshot, ${formatDateTime(seen.seenAt)}`;
      return h('div', { class: 'progress from-game', title: full },
        h('span', { class: 'progress-text' }, `${percent}%`),
        h('span', { class: 'bar', 'aria-hidden': 'true' }, h('span', { style: { width: `${percent}%` } })),
        h('span', { class: 'seen', 'aria-hidden': 'true' }, `seen ${seenShort(seen.seenAt)}`),
        h('span', { class: 'visually-hidden' }, full));
    }
    if (row.status === 'active' && row.objectivesTotal) {
      return h('div', { class: 'progress ticks' },
        h('span', { class: 'progress-text' }, `${row.objectivesDone} of ${row.objectivesTotal}`),
        h('span', { class: 'progress-word' }, 'ticked'));
    }
    const done = row.status === 'complete';
    return h('div', { class: 'progress' },
      h('span', { class: 'progress-text' }, done ? 'done' : '—', done ? null : h('span', { class: 'visually-hidden' }, 'nothing to count')));
  }

  function rowElement(row) {
    const selected = ui.expanded === row.id;
    const name = questName(row);
    const tags = [
      row.source === 'manual' ? h('span', { class: 'tag' }, icon('edit'), 'set by you') : null,
      !row.known ? h('span', { class: 'tag' }, icon('question'), !row.oldName && isNamed(row) ? 'named by you' : 'not in tarkov.dev') : null,
      row.fromGuides ? h('span', { class: 'tag' }, icon('list'), 'from guides') : null,
      (row.removed || row.eventOver || row.eventEndUnknown) && !isSetAside(row) && row.status !== 'complete'
        ? h('span', { class: 'tag' }, icon('warning'), row.eventOver ? 'event over' : row.eventEndUnknown ? 'event may be over' : 'probably removed') : null,
    ].filter(Boolean);

    const tr = h('tr', {
      class: `quest status-${row.status}${selected ? ' selected' : ''}${row.known ? '' : ' unknown'}`,
      dataset: { id: row.id },
    },
    h('td', { class: 'c-trader' }, image(row.trader.imageUrl, {
      alt: row.trader.name,
      className: 'portrait',
      fallback: () => h('span', { class: 'initials' }, String(row.trader.name).slice(0, 2)),
    })),
    h('td', { class: 'c-type', title: typeName(row.type) }, icon(typeKey(row.type)), h('span', { class: 'visually-hidden' }, typeName(row.type))),
    h('td', { class: 'c-level' }, levelCell(row)),
    h('td', { class: 'c-name' }, h('div', { class: 'name-wrap' },
      h('button', {
        type: 'button', class: 'quest-name focus-inset', 'aria-expanded': selected, dataset: { focus: `row:${row.id}` },
      }, name),
      tags.length || !row.known ? h('span', { class: 'tags' }, tags,
        !row.known && !row.oldName && !selected ? h('button', { type: 'button', class: 'btn small name-it', dataset: { focus: `nameit:${row.id}` } }, isNamed(row) ? 'Rename' : 'Name it') : null) : null)),
    h('td', { class: 'c-location', title: row.maps.map(m => m.name).join(', ') || null }, locationText(row)),
    h('td', { class: 'c-status' }, h('span', { class: `status ${row.status}` }, icon(STATUS_ICON[row.status] ?? 'info'), STATUS_WORD[row.status] ?? row.status)),
    h('td', { class: 'c-progress' }, progressCell(row)));

    tr.addEventListener('click', event => {
      if (event.target.closest('.name-it')) {
        if (ui.expanded !== row.id) toggle(row.id);
        requestAnimationFrame(() => tbody.querySelector(`[data-focus="name:${CSS.escape(row.id)}"]`)?.focus());
        return;
      }
      if (event.target.closest('a, input, label')) return;
      toggle(row.id);
    });
    return tr;
  }

  function detailRow(row) {
    const entry = ui.details.get(row.id);
    let content;
    if (entry?.data) content = questDetail(row, entry.data, handlersFor(row));
    else if (!row.known) content = questDetail(row, { objectives: [] }, handlersFor(row));
    else if (entry?.error) content = h('div', { class: 'detail' }, errorState('Could not load this quest', entry.error, () => { ui.details.delete(row.id); renderList(); loadDetail(row.id); }));
    else content = h('div', { class: 'detail detail-loading', role: 'status' }, h('div', { class: 'loading-bar' }), h('span', null, 'Loading…'));
    return h('tr', { class: 'detail-row' }, h('td', { colspan: COLUMNS.length }, content));
  }

  function onRowKeys(event) {
    const button = event.target.closest('.quest-name');
    if (event.key === 'Escape' && ui.expanded) {
      const id = ui.expanded;
      ui.expanded = null;
      renderList();
      tbody.querySelector(`[data-focus="row:${CSS.escape(id)}"]`)?.focus();
      event.preventDefault();
      return;
    }
    if (!button || !['ArrowUp', 'ArrowDown', 'Home', 'End'].includes(event.key)) return;
    const all = [...tbody.querySelectorAll('.quest-name')];
    const index = all.indexOf(button);
    const next = event.key === 'Home' ? 0 : event.key === 'End' ? all.length - 1 : index + (event.key === 'ArrowDown' ? 1 : -1);
    if (next < 0) search.focus();
    else all[Math.min(next, all.length - 1)].focus();
    event.preventDefault();
  }

  function skeletonRows() {
    return Array.from({ length: 8 }, () => h('tr', { class: 'skeleton-row', 'aria-hidden': 'true' },
      COLUMNS.map(column => h('td', { class: `c-${column.id}` }, h('span', { class: 'skeleton' })))));
  }

  function keepFocus(change) {
    const focused = el.contains(document.activeElement) ? document.activeElement : null;
    const key = focused?.dataset.focus;
    const selection = key && typeof focused.selectionStart === 'number' ? [focused.selectionStart, focused.selectionEnd] : null;
    const top = scroller.scrollTop;
    change();
    scroller.scrollTop = top;
    if (!key) return;
    const find = name => el.querySelector(`[data-focus="${CSS.escape(name)}"]`);
    // a counter gone with its block folding hands the keyboard to the row's tick
    const target = find(key) ?? find(key.replace(/:(minus|plus)$/, ''));
    if (target && target !== document.activeElement) {
      target.focus({ preventScroll: true });
      if (selection) target.setSelectionRange(selection[0], selection[1]);
    }
  }

  function renderList() {
    keepFocus(() => {
      const onSide = ui.tab === 'side';
      listPanel.hidden = !onSide;
      searchBox.hidden = !onSide;
      laterPanel.hidden = onSide;
      for (const button of tabButtons) {
        const selected = button.dataset.tab === ui.tab;
        button.setAttribute('aria-selected', String(selected));
        button.tabIndex = selected ? 0 : -1;
      }
      panel.setAttribute('aria-labelledby', `tab-${ui.tab}`);
      if (!onSide) return;

      for (const column of COLUMNS) {
        const { cell, button } = headerButtons.get(column.id);
        const sorted = ui.sort.column === column.id;
        cell.setAttribute('aria-sort', sorted ? (ui.sort.direction > 0 ? 'ascending' : 'descending') : 'none');
        fill(button.querySelector('.sort-mark'), sorted ? icon(ui.sort.direction > 0 ? 'up' : 'down') : null);
      }

      const rows = ui.rows ?? [];
      const listed = rows.filter(r => !isSetAside(r));
      for (const filter of FILTERS) {
        filterCounts.get(filter.id).textContent = ui.rows ? String(listed.filter(r => filter.statuses.includes(r.status)).length) : '';
        filterInputs.get(filter.id).checked = Boolean(ui.filters[filter.id]);
      }
      logsOff.hidden = app.state.appState?.readLogs !== false;

      const suggestionItems = app.visibleSuggestions();
      suggestions.render(suggestionItems);
      listPanel.classList.toggle('with-suggestions', suggestionItems.length > 0);

      // A quest that is open stays listed even when a change moves it out of the filters.
      const matching = listed.filter(r => r.id === ui.expanded || (inFilter(r) && inSearch(r)));
      const hiddenMatches = ui.search.trim() ? listed.filter(r => inSearch(r) && !inFilter(r) && r.id !== ui.expanded).length : 0;
      // past events and removed quests stand apart at the end, whatever the ticked states
      const aside = rows.filter(r => isSetAside(r) && (r.id === ui.expanded || inSearch(r)));
      fill(hiddenNote, hiddenMatches
        ? [`${plural(hiddenMatches, 'more match', 'more matches')} hidden by the filters.`, h('button', { type: 'button', class: 'link', dataset: { focus: 'show-hidden' }, onclick: showAll }, 'Show all')]
        : null);

      stateSlot.hidden = true;
      table.hidden = false;
      if (ui.error && !ui.rows) {
        fill(tbody);
        table.hidden = true;
        stateSlot.hidden = false;
        fill(stateSlot, errorState('Could not load your quests', ui.error, () => load()));
        return;
      }
      if (!ui.rows) {
        fill(tbody, skeletonRows());
        stateSlot.hidden = false;
        fill(stateSlot, h('p', { class: 'visually-hidden', role: 'status' }, 'Loading quests…'));
        return;
      }
      if (!matching.length && !aside.length) {
        fill(tbody);
        table.hidden = true;
        stateSlot.hidden = false;
        fill(stateSlot, emptyList(rows));
        return;
      }
      const lines = list => sortedRows(list).flatMap(row => (row.id === ui.expanded ? [rowElement(row), detailRow(row)] : [rowElement(row)]));
      const open = ui.asideOpen || aside.some(r => r.id === ui.expanded);
      // with nothing else to show the list still says so, unless a search found only those set aside
      const empty = !matching.length && !ui.search.trim()
        ? h('tr', { class: 'empty-row' }, h('td', { colspan: COLUMNS.length }, emptyList(rows)))
        : null;
      fill(tbody, empty, lines(matching), aside.length ? [asideHeader(aside, open), open ? lines(aside) : null] : null);
      fill(stateSlot);
    });
  }

  function asideHeader(aside, open) {
    return h('tr', { class: 'group-row' }, h('td', { colspan: COLUMNS.length },
      h('button', {
        type: 'button', class: 'group-toggle focus-inset', 'aria-expanded': open, dataset: { focus: 'group:aside' },
        onclick: () => {
          ui.asideOpen = !open;
          if (open && aside.some(r => r.id === ui.expanded)) ui.expanded = null;
          renderList();
        },
      }, icon(open ? 'down' : 'forward'), h('span', null, `${SET_ASIDE} (${aside.length})`))));
  }

  function emptyList(rows) {
    const settingsButton = h('button', { type: 'button', class: 'btn', onclick: () => go('settings') }, icon('settings'), 'Open settings');
    if (!rows.length) {
      const state = app.state.appState;
      if (state?.mode === 'regular') {
        return emptyState({ iconName: 'quests', title: 'No PvP quests yet', text: 'Nothing has been read for PvP. Switch to PvE in Settings, or play a PvP session with log reading on.', actions: [settingsButton] });
      }
      return emptyState({
        iconName: 'quests',
        title: 'No quests yet',
        text: state?.readLogs === false
          ? 'Log reading is off. Turn it on in Settings to see your quests.'
          : 'No quest data has been read. Check that the game folder in Settings is right and that the app has downloaded the quest data at least once.',
        actions: [settingsButton, h('button', { type: 'button', class: 'btn', onclick: () => load() }, icon('refresh'), 'Try again')],
      });
    }
    if (ui.search.trim()) {
      return emptyState({
        iconName: 'search', title: 'Nothing matches', text: `No quest, trader or map matches "${ui.search.trim()}" with these filters.`,
        actions: [h('button', { type: 'button', class: 'btn', onclick: () => { search.value = ''; ui.search = ''; renderList(); search.focus(); } }, 'Clear search'), h('button', { type: 'button', class: 'btn', onclick: showAll }, 'Show all')],
      });
    }
    return emptyState({ iconName: 'list', title: 'Nothing to show', text: 'No quest has any of the ticked states.', actions: [h('button', { type: 'button', class: 'btn', onclick: showAll }, 'Show all')] });
  }

  function showAll() {
    for (const filter of FILTERS) ui.filters[filter.id] = true;
    remember('quest-filters', ui.filters);
    renderList();
  }

  function selectTab(tab, route) {
    ui.tab = tab;
    fill(laterPanel, tabScreens[tab]?.el);
    tabScreens[tab]?.show(route);
    renderList();
  }

  // Opens a quest asked for from elsewhere (a map pin, a suggestion, a requirement).
  function reveal(id) {
    ui.reveal = null;
    const row = ui.rows?.find(r => r.id === id);
    if (!row) {
      app.toast('That quest is not in the list for this mode.', { kind: 'error' });
      renderList();
      return;
    }
    ui.tab = 'side';
    if (!inSearch(row)) { search.value = ''; ui.search = ''; }
    if (isSetAside(row)) ui.asideOpen = true;
    ui.expanded = id;
    ui.settle = id;
    renderList();
    loadDetail(id);
    requestAnimationFrame(() => {
      const element = tbody.querySelector(`tr[data-id="${CSS.escape(id)}"]`);
      if (!element) return;
      // Scroll the list alone, leaving the row just under the header.
      scroller.scrollTop += element.getBoundingClientRect().top - scroller.getBoundingClientRect().top
        - headRow.getBoundingClientRect().height - 3;
      element.querySelector('.quest-name')?.focus({ preventScroll: true });
    });
  }

  /* ---- back and forward --------------------------------------------------------------------- */

  const place = () => {
    if (ui.tab !== 'side') return `Quests: ${TABS.find(t => t.id === ui.tab).label}`;
    const row = ui.expanded && ui.rows?.find(r => r.id === ui.expanded);
    return row ? `Quests: ${questName(row)}` : 'Quests';
  };

  // Whether the route asks for nothing but what is on show: then going there is no step.
  function isAt(route) {
    const quest = route.params.get('quest');
    const tab = route.params.get('tab');
    if (route.params.get('start')) return false;
    if (quest) return ui.tab === 'side' && ui.expanded === quest;
    return !tab || tab === ui.tab;
  }

  const snapshot = () => ({
    tab: ui.tab, search: ui.search, filters: { ...ui.filters }, sort: { ...ui.sort }, expanded: ui.expanded,
    opened: [...ui.opened], asideOpen: ui.asideOpen, story: tabScreens.story.snapshot(),
  });

  function restore(state) {
    Object.assign(ui, {
      tab: state.tab, search: state.search, filters: { ...state.filters }, sort: { ...state.sort },
      expanded: state.expanded, opened: new Set(state.opened), asideOpen: state.asideOpen, reveal: null, settle: null,
    });
    search.value = ui.search;
    fill(laterPanel, tabScreens[ui.tab]?.el);
    if (ui.tab === 'story') tabScreens.story.restore(state.story);
    else tabScreens[ui.tab]?.show();
    renderList();
    if (!ui.loaded) load();
    else if (ui.expanded) loadDetail(ui.expanded);
  }

  app.on('quests', () => { if (ui.loaded) load({ quiet: true }); });
  app.on('suggestions', () => { if (ui.loaded) renderList(); });
  app.on('state', ({ state, previous }) => {
    if (!ui.loaded) return;
    if (previous && previous.mode !== state.mode) {
      ui.expanded = null;
      ui.details.clear();
      load();
    } else renderList();
  });

  return {
    el,
    place,
    isAt,
    snapshot,
    restore,
    scrollers: () => ({ list: scroller, later: laterPanel, ...tabScreens.story.scrollers() }),
    show(route) {
      const tab = route.params.get('tab');
      if (TABS.some(t => t.id === tab)) selectTab(tab, route);
      const quest = route.params.get('quest');
      if (quest) {
        ui.tab = 'side';
        fill(laterPanel);
        ui.reveal = quest;
      }
      if (!ui.loaded) {
        renderList();
        load();
      } else if (ui.reveal) reveal(ui.reveal);
      else renderList();
    },
  };
}
