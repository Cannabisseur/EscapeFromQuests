// The items screen: what quests and the hideout still ask for, what you say you have, and the
// hideout's levels. Item tiles are square cells, as in the game's stash.
import { recall, remember } from '../app.js';
import { fill, h, image } from '../dom.js';
import { plural } from '../format.js';
import { icon } from '../icons.js';
import { missing, missingFromBoth, parseCount, shownNeed, stepFor } from '../needs.js';
import { href, leaving } from '../router.js';
import { formatCount, itemIcon } from '../ui/items.js';
import { emptyState, errorState } from '../ui/states.js';

const TABS = [
  { id: 'items', label: 'Items', icon: 'items', list: 'items' },
  { id: 'raid', label: 'Take into raid', icon: 'plant', list: 'intoRaid' },
  { id: 'keys', label: 'Keys', icon: 'key', list: 'keys' },
  { id: 'money', label: 'Money', icon: 'money', list: 'currency' },
  { id: 'hideout', label: 'Hideout', icon: 'hideout' },
];
const SCOPES = [
  { id: 'active', label: 'Open quests and next hideout levels' },
  { id: 'all', label: 'Everything' },
];
const CHECKS = [
  { id: 'quests', label: 'Quests' },
  { id: 'hideout', label: 'Hideout' },
  { id: 'fir', label: 'Found in raid' },
  { id: 'missing', label: 'Still missing' },
];
const DEFAULT_CHECKS = { quests: true, hideout: true, fir: false, missing: false };
const CHOICE_ICONS = 10;
const LISTS = ['items', 'intoRaid', 'keys', 'currency'];

const firMark = () => h('span', { class: 'fir', title: 'Found in raid' }, icon('check'), h('span', { class: 'visually-hidden' }, 'found in raid'));

/** "Gunsmith" or "Gunsmith and Debut": the quests whose completion makes this one unnecessary. */
function choiceNote(source) {
  const rivals = source.notNeededIf ?? [];
  if (!rivals.length) return null;
  const own = source.name.replace(/ \((BEAR|USEC)\)$/, '');
  const names = [...new Set(rivals.map(rival => (rival.name === own ? `the other "${rival.name}"` : `"${rival.name}"`)))];
  const list = names.length > 1 ? `${names.slice(0, -1).join(', ')} or ${names.at(-1)}` : names[0];
  return `Not needed if you complete ${list}.`;
}

const questLink = source => h('a', { class: 'link', href: href('quests', '', { quest: source.id }) }, source.name);

export function createItemsScreen(app) {
  const ui = {
    tab: 'items',
    scope: recall('items-scope', 'active') === 'all' ? 'all' : 'active',
    checks: { ...DEFAULT_CHECKS, ...recall('items-filters', {}) },
    search: '',
    lists: null,
    stations: null,
    error: null,
    selected: null, // the item shown in the side panel
    station: null, // the station a source link led to
    pinned: new Set(), // items just changed here stay listed until the view changes
    pending: new Map(), // item id -> { have, haveFir } not yet confirmed by the app
    sending: new Set(),
    stale: false,
  };

  /* ---- static parts ------------------------------------------------------------------------ */

  const tabButtons = TABS.map(tab => h('button', {
    type: 'button', class: 'tab', role: 'tab', id: `items-tab-${tab.id}`, 'aria-controls': 'items-panel',
    dataset: { tab: tab.id },
    onclick: () => selectTab(tab.id),
  }, icon(tab.icon), h('span', null, tab.label)));
  const tabs = h('div', { class: 'tabs', role: 'tablist', 'aria-label': 'Item lists' }, tabButtons);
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
    type: 'search', class: 'search-field', placeholder: 'Search', 'aria-label': 'Search items by name or by quest',
    autocomplete: 'off', spellcheck: 'false', dataset: { mainFocus: '' },
  });
  const setSearch = value => {
    search.value = value;
    ui.search = value;
    ui.pinned.clear();
    render();
  };
  search.addEventListener('input', () => setSearch(search.value));
  search.addEventListener('keydown', event => {
    if (event.key === 'Escape' && search.value) setSearch('');
  });
  const searchBox = h('div', { class: 'search-box' }, search, icon('search'));

  const scopeButtons = SCOPES.map(scope => h('button', {
    type: 'button', dataset: { scope: scope.id, focus: `scope:${scope.id}` }, onclick: () => selectScope(scope.id),
  }, scope.label));
  const checkInputs = CHECKS.map(check => {
    const input = h('input', { type: 'checkbox', dataset: { focus: `check:${check.id}` } });
    input.addEventListener('change', () => {
      ui.checks[check.id] = input.checked;
      ui.pinned.clear();
      remember('items-filters', ui.checks);
      render();
    });
    return { id: check.id, input, el: h('label', { class: 'check' }, input, h('span', null, check.label)) };
  });
  const summary = h('p', { class: 'need-summary', role: 'status' });
  const filterRow = h('div', { class: 'items-filters' },
    h('div', { class: 'segmented', role: 'group', 'aria-label': 'How far ahead to look' }, scopeButtons),
    h('div', { class: 'filters', role: 'group', 'aria-label': 'Show' }, checkInputs.map(check => check.el)),
    summary);
  const notes = h('div', { class: 'need-notes' });

  const grid = h('ul', { class: 'need-grid' });
  const choiceSlot = h('div', { class: 'choice-slot' });
  const stateSlot = h('div', { class: 'list-state' });
  const scroller = h('div', { class: 'need-scroll' }, grid, choiceSlot, stateSlot);
  // Focusable, so that Escape still closes the panel after a click on its text.
  const detail = h('aside', { class: 'need-detail', 'aria-label': 'Item details', hidden: true, tabindex: '-1' });
  const body = h('div', { class: 'items-body' }, scroller, detail);
  const panel = h('div', { class: 'items-panel', id: 'items-panel', role: 'tabpanel' }, filterRow, notes, body);
  const head = h('div', { class: 'items-head' }, h('h1', { class: 'visually-hidden' }, 'Items'), tabs, searchBox);
  const el = h('div', { class: 'screen items-screen' }, head, panel);
  el.addEventListener('keydown', event => {
    if (event.key === 'Escape' && ui.selected && event.target !== search) {
      event.preventDefault();
      closeDetail();
    }
  });

  /* ---- data -------------------------------------------------------------------------------- */

  let loadToken = 0;
  async function load({ quiet = false } = {}) {
    const token = ++loadToken;
    ui.stale = false;
    if (!quiet) {
      ui.lists = null;
      ui.error = null;
      render();
    }
    try {
      const [lists, stations] = await Promise.all([app.call('items.needed', { scope: ui.scope }), app.call('hideout.list')]);
      if (token !== loadToken) return;
      ui.lists = lists;
      ui.stations = stations;
      ui.error = null;
    } catch (error) {
      if (token !== loadToken) return;
      if (!ui.lists) ui.error = error.message;
      else app.toast(`Could not refresh the items: ${error.message}`, { kind: 'error' });
    }
    render();
  }

  let reloadTimer = 0;
  function reloadSoon() {
    clearTimeout(reloadTimer);
    reloadTimer = setTimeout(() => load({ quiet: true }), 120);
  }

  // Sends absolute counts, one request per item at a time, so that the last press is what is stored.
  async function setOwned(id, next) {
    ui.pending.set(id, next);
    ui.pinned.add(id);
    render();
    if (ui.sending.has(id)) return;
    ui.sending.add(id);
    try {
      let sent = ui.pending.get(id);
      while (sent) {
        const reply = await app.call('items.setHave', { id, ...sent });
        if (ui.pending.get(id) === sent) {
          // Only what you have is taken from the answer: what is needed depends on the view.
          for (const list of LISTS) {
            for (const row of ui.lists?.[list] ?? []) {
              if (row.item.id === id) Object.assign(row, { have: reply.have, haveFir: reply.haveFir });
            }
          }
          ui.pending.delete(id);
        }
        sent = ui.pending.get(id);
      }
    } catch (error) {
      ui.pending.delete(id);
      app.toast(`Not saved: ${error.message}`, { kind: 'error' });
    }
    ui.sending.delete(id);
    render();
  }

  let levelToken = 0;
  async function setLevel(id, level) {
    const station = ui.stations?.find(s => s.id === id);
    if (!station || station.level === level) return;
    const token = ++levelToken;
    station.level = level;
    render();
    try {
      const stations = await app.call('hideout.set', { id, level });
      if (token !== levelToken) return;
      ui.stations = stations;
      render();
    } catch (error) {
      app.toast(`Not saved: ${error.message}`, { kind: 'error' });
      load({ quiet: true });
    }
  }

  /* ---- what is shown ----------------------------------------------------------------------- */

  const owned = row => ui.pending.get(row.item.id) ?? { have: row.have, haveFir: row.haveFir };

  // The same stock serves "Items" and "Take into raid", so enough for one list may not be enough for both.
  const OTHER = { items: { list: 'intoRaid', words: 'to take into raid' }, intoRaid: { list: 'items', words: 'to hand in' } };

  const twinOf = (list, id) => (OTHER[list] ? ui.lists?.[OTHER[list].list]?.find(r => r.item.id === id) : undefined);
  const alsoText = (list, need) => (need ? `${formatCount(need)} ${OTHER[list].words}` : '');

  function viewOf(list, row) {
    const need = shownNeed(row, ui.checks);
    const have = owned(row);
    const twin = twinOf(list, row.item.id);
    const other = twin ? shownNeed(twin, ui.checks) : { need: 0, needFir: 0 };
    const gap = missing(need, have);
    return {
      row, ...need, ...have, gap,
      // Short for this list, or for this list and the other together.
      short: other.need ? missingFromBoth(need, other, have).total : gap.total,
      also: alsoText(list, other.need),
    };
  }

  // Where nothing has to be found in raid (keys, money, as a rule what is taken in), the filter is not offered:
  // it would only empty the list.
  const hasFir = list => (ui.lists?.[list] ?? []).some(row => row.needFir > 0)
    || (ui.lists?.choices ?? []).some(choice => choice.list === list && choice.foundInRaid);
  const firOnly = list => ui.checks.fir && hasFir(list);

  const matches = (...texts) => {
    const query = ui.search.trim().toLowerCase();
    return !query || texts.some(text => String(text).toLowerCase().includes(query));
  };

  const rowViews = list => (ui.lists?.[list] ?? [])
    .map(row => viewOf(list, row))
    .filter(view => view.need > 0
      && (!firOnly(list) || view.needFir > 0)
      && (!ui.checks.missing || view.short > 0 || ui.pinned.has(view.row.item.id))
      && matches(view.row.item.name, view.row.item.shortName, ...view.row.sources.map(source => source.name)));

  const choicesOf = list => (ui.lists?.choices ?? []).filter(choice => choice.list === list
    && ui.checks.quests
    && (!firOnly(list) || choice.foundInRaid)
    && matches(choice.text, choice.source.name, ...choice.items.map(item => item.name)));

  /* ---- tiles ------------------------------------------------------------------------------- */

  // One control for a count: minus, the number (which can be typed), plus.
  function stepper(label, what, focusKey, onChange) {
    let value = 0;
    let step = 1;
    let typing = false;
    const minus = h('button', { type: 'button', class: 'need-step', dataset: { focus: `${focusKey}:minus` } }, icon('minus'));
    const plus = h('button', { type: 'button', class: 'need-step', dataset: { focus: `${focusKey}:plus` } }, icon('plus'));
    const input = h('input', { type: 'text', class: 'need-value', inputmode: 'numeric', autocomplete: 'off', dataset: { focus: `${focusKey}:value` } });
    const text = h('span', { class: 'need-label' });
    minus.addEventListener('click', () => { if (value > 0) onChange(Math.max(0, value - step)); });
    plus.addEventListener('click', () => onChange(value + step));
    input.addEventListener('input', () => { typing = true; });
    input.addEventListener('blur', () => { typing = false; input.value = String(value); });
    input.addEventListener('change', () => {
      typing = false;
      const parsed = parseCount(input.value);
      if (parsed === null) input.value = String(value);
      else onChange(parsed);
    });
    input.addEventListener('focus', () => input.select());
    const element = h('div', { class: 'need-stepper' }, text, minus, input, plus);
    return {
      el: element,
      set(next, nextStep, shownLabel = label) {
        value = next;
        step = nextStep;
        text.textContent = shownLabel;
        const by = step > 1 ? ` ${formatCount(step)}` : ' one';
        minus.setAttribute('aria-label', `Remove${by}: ${what} ${shownLabel}`);
        plus.setAttribute('aria-label', `Add${by}: ${what} ${shownLabel}`);
        minus.setAttribute('aria-disabled', String(value <= 0));
        input.setAttribute('aria-label', `${what} you have, ${shownLabel}`);
        if (!typing) input.value = String(value);
      },
    };
  }

  // The controls for what you have of one item: a tick for keys, counts for everything else.
  function haveControls(id, itemName, list, focusKey) {
    if (list === 'keys') {
      let have = 0;
      let haveFir = 0;
      const tick = h('button', { type: 'button', class: 'need-tick', 'aria-pressed': 'false', dataset: { focus: `${focusKey}:tick` } },
        h('span', { class: 'box', 'aria-hidden': 'true' }, icon('check')), h('span', null, 'I have it'));
      tick.addEventListener('click', () => setOwned(id, have + haveFir > 0 ? { have: 0, haveFir: 0 } : { have: 1, haveFir: 0 }));
      return {
        el: tick,
        update(view) {
          ({ have, haveFir } = view);
          tick.setAttribute('aria-pressed', String(have + haveFir > 0));
          tick.setAttribute('aria-label', `I have the ${itemName}`);
        },
      };
    }
    let current = { have: 0, haveFir: 0 };
    const fir = stepper('FIR', itemName, `${focusKey}:fir`, value => setOwned(id, { ...current, haveFir: value }));
    const other = stepper('Have', itemName, `${focusKey}:other`, value => setOwned(id, { ...current, have: value }));
    const element = h('div', { class: 'need-steppers' }, fir.el, other.el);
    return {
      el: element,
      update(view) {
        current = { have: view.have, haveFir: view.haveFir };
        const showFir = view.needFir > 0 || view.haveFir > 0;
        const showOther = view.need > view.needFir || view.have > 0;
        fir.el.hidden = !showFir;
        other.el.hidden = !showOther;
        const step = stepFor(view.need);
        fir.set(view.haveFir, step);
        other.set(view.have, step, showFir ? 'Other' : 'Have');
      },
    };
  }

  const tiles = new Map(); // "list:itemId" -> tile
  function createTile(list, row) {
    const id = row.item.id;
    const key = `${list}:${id}`;
    const short = h('span', { class: 'need-short', 'aria-hidden': 'true' });
    const fir = firMark();
    const cell = h('span', { class: 'need-cell' },
      image(row.item.iconUrl, { alt: '', fallback: () => h('span', { class: 'item-fallback' }, row.item.shortName) }),
      short, fir);
    const name = h('span', { class: 'need-name' });
    const count = h('span', { class: 'need-count' });
    const firLine = h('span', { class: 'need-fir' });
    const status = h('span', { class: 'need-status' });
    const tag = h('span', { class: 'need-tag' }, icon('choice'), 'depends on a choice');
    const also = h('span', { class: 'need-tag' });
    const open = h('button', { type: 'button', class: 'need-open focus-inset', dataset: { focus: `open:${key}` } },
      h('span', { class: 'need-top' }, cell, h('span', { class: 'need-numbers' }, count, firLine, status)),
      name, also, tag);
    open.addEventListener('click', () => toggleDetail(id));
    const controls = haveControls(id, row.item.name, list, key);
    const element = h('li', { class: 'need-tile' }, open, controls.el);
    return {
      el: element,
      update(view) {
        const total = view.have + view.haveFir;
        short.textContent = view.row.item.shortName;
        name.textContent = view.row.item.name;
        name.title = view.row.item.name;
        fir.hidden = view.needFir === 0;
        count.hidden = list === 'keys';
        fill(count, formatCount(total), h('span', { class: 'need-of' }, ` / ${formatCount(view.need)}`));
        count.setAttribute('aria-label', `have ${total} of ${view.need}`);
        firLine.hidden = view.needFir === 0;
        firLine.textContent = `FIR ${formatCount(view.haveFir)} / ${formatCount(view.needFir)}`;
        firLine.title = `Found in raid: you have ${view.haveFir} of ${view.needFir}`;
        const done = view.short === 0;
        fill(status, done ? [icon('check'), list === 'keys' ? 'you have it' : 'enough']
          : list === 'keys' ? 'not yet'
            : view.gap.total ? `${formatCount(view.gap.total)} missing` : `${formatCount(view.short)} short for both`);
        tag.hidden = !(ui.checks.quests && view.row.sources.some(source => (source.notNeededIf?.length ?? 0) > 0));
        also.textContent = view.also && `also ${view.also}`;
        also.hidden = !view.also;
        element.classList.toggle('done', done);
        element.classList.toggle('selected', ui.selected === id);
        open.setAttribute('aria-expanded', String(ui.selected === id));
        controls.update(view);
      },
    };
  }

  // Tiles are kept and updated in place, so that icons do not reload and nothing jumps under the pointer.
  function showTiles(list, views) {
    const wanted = views.map(view => {
      const key = `${list}:${view.row.item.id}`;
      let tile = tiles.get(key);
      if (!tile) tiles.set(key, tile = createTile(list, view.row));
      tile.update(view);
      return tile.el;
    });
    const current = [...grid.children];
    if (current.length !== wanted.length || current.some((element, i) => element !== wanted[i])) grid.replaceChildren(...wanted);
  }

  function choiceRow(choice) {
    const shown = choice.items.slice(0, CHOICE_ICONS);
    const more = choice.items.length - shown.length;
    const note = choiceNote(choice.source);
    return h('li', { class: 'choice' },
      h('ul', { class: 'choice-items', 'aria-label': 'Any one of these' },
        shown.map(item => h('li', { title: item.name }, itemIcon(item, 'small'), h('span', { class: 'visually-hidden' }, item.name))),
        more > 0 ? h('li', { class: 'choice-more', title: choice.items.slice(CHOICE_ICONS, CHOICE_ICONS + 30).map(i => i.name).join(', ') }, `+${more}`) : null),
      h('div', { class: 'choice-text' },
        h('p', null, choice.text || 'Any one of these'),
        h('p', { class: 'choice-source' }, questLink(choice.source), note ? h('span', { class: 'need-note' }, note) : null)),
      h('span', { class: 'choice-count' },
        choice.list === 'keys' ? 'one key' : `× ${formatCount(choice.count)}`,
        choice.foundInRaid ? h('span', { class: 'item-fir-word' }, 'Found in raid') : null));
  }

  /* ---- the side panel ---------------------------------------------------------------------- */

  let panelOf = null; // { key, controls, name, need, list, sources, also }
  const rowOf = id => {
    const first = TABS.find(t => t.id === ui.tab)?.list;
    for (const list of [first, ...LISTS]) {
      const row = ui.lists?.[list]?.find(r => r.item.id === id);
      if (row) return { list, row };
    }
    return null;
  };

  function buildDetail(list, row) {
    const name = h('h2', null, row.item.name);
    const need = h('p', { class: 'detail-need' });
    const controls = haveControls(row.item.id, row.item.name, list, `detail:${list}:${row.item.id}`);
    const sources = h('ul', { class: 'source-list' });
    const also = h('div', { class: 'detail-also' });
    const close = h('button', { type: 'button', class: 'btn small detail-close', dataset: { focus: 'detail-close' }, onclick: closeDetail }, icon('close'), 'Close');
    fill(detail,
      h('div', { class: 'detail-head' }, itemIcon({ ...row.item, foundInRaid: false }), h('div', null, name, h('p', { class: 'detail-short' }, row.item.shortName)), close),
      need,
      h('div', { class: 'detail-have' }, h('h3', null, 'You have'), controls.el),
      h('h3', null, 'Needed for'),
      sources,
      also);
    return { key: `${list}:${row.item.id}`, list, controls, need, sources, also };
  }

  function sourceRow(source) {
    const note = choiceNote(source);
    const what = source.kind === 'quest'
      ? questLink(source)
      : h('button', { type: 'button', class: 'link', dataset: { focus: `source:${source.id}:${source.name}` }, onclick: () => showStation(source.id) }, source.name);
    return h('li', null,
      h('span', { class: 'source-kind', title: source.kind === 'quest' ? 'Quest' : 'Hideout' }, icon(source.kind === 'quest' ? 'quests' : 'hideout'),
        h('span', { class: 'visually-hidden' }, source.kind === 'quest' ? 'Quest' : 'Hideout')),
      h('span', { class: 'source-name' }, what,
        source.foundInRaid ? h('span', { class: 'item-fir-word' }, 'Found in raid') : null,
        note ? h('span', { class: 'need-note' }, note) : null),
      h('span', { class: 'source-count' }, `× ${formatCount(source.count)}`));
  }

  function renderDetail() {
    const found = ui.selected && ui.tab !== 'hideout' ? rowOf(ui.selected) : null;
    detail.hidden = !found;
    body.classList.toggle('with-detail', Boolean(found));
    if (!found) {
      panelOf = null;
      return;
    }
    const { list, row } = found;
    if (panelOf?.key !== `${list}:${row.item.id}`) panelOf = buildDetail(list, row);
    // The panel says everything left, whatever the source filters hide from the tiles.
    const have = owned(row);
    const twin = twinOf(list, row.item.id);
    const gap = missing(row, have);
    const short = twin ? missingFromBoth(row, twin, have).total : gap.total;
    fill(panelOf.need,
      list === 'keys' ? 'One is enough' : `Needed: ${formatCount(row.need)}${row.needFir ? `, ${formatCount(row.needFir)} of them found in raid` : ''}`,
      twin ? h('span', { class: 'need-note' }, `Also needed, from the same stock: ${alsoText(list, twin.need)}.`) : null,
      h('span', { class: short ? 'need-status' : 'need-status enough' },
        !short ? [icon('check'), 'You have enough.']
          : list === 'keys' ? 'You do not have it yet.'
            : gap.total ? `${formatCount(gap.total)} still missing.` : `Enough for this list, ${formatCount(short)} short for both.`));
    panelOf.controls.update({ row, ...have, need: row.need, needFir: row.needFir });
    fill(panelOf.sources, row.sources.map(sourceRow));
    const also = (ui.lists.choices ?? []).filter(choice => choice.items.some(item => item.id === row.item.id));
    fill(panelOf.also, also.length
      ? [h('h3', null, 'Also accepted for'), h('ul', { class: 'source-list' }, also.map(choice => h('li', null,
        h('span', { class: 'source-kind' }, icon('choice')),
        h('span', { class: 'source-name' }, questLink(choice.source), h('span', { class: 'need-note' }, choice.text)),
        h('span', { class: 'source-count' }, `× ${formatCount(choice.count)}`))))]
      : null);
  }

  function toggleDetail(id) {
    ui.selected = ui.selected === id ? null : id;
    render();
    if (ui.selected) scroller.querySelector('.need-tile.selected')?.scrollIntoView({ block: 'nearest' });
  }

  function closeDetail() {
    const id = ui.selected;
    ui.selected = null;
    render();
    const list = TABS.find(t => t.id === ui.tab)?.list;
    el.querySelector(`[data-focus="open:${CSS.escape(`${list}:${id}`)}"]`)?.focus();
  }

  /* ---- hideout ----------------------------------------------------------------------------- */

  const stationList = h('ul', { class: 'station-grid' });

  function stationCard(station) {
    const levels = [];
    for (let level = station.minLevel; level <= station.maxLevel; level += 1) levels.push(level);
    const built = station.level >= station.maxLevel;
    const classes = ['station', built ? 'done' : '', ui.station === station.id ? 'target' : ''].filter(Boolean).join(' ');
    return h('li', { class: classes, dataset: { station: station.id } },
      image(station.imageUrl, { alt: '', className: 'station-image', fallback: () => h('span', { class: 'station-image' }, icon('hideout')) }),
      h('div', { class: 'station-text' },
        h('h3', null, station.name),
        h('p', null, built ? [icon('check'), 'fully built'] : station.level ? `level ${station.level} of ${station.maxLevel}` : 'not built')),
      h('div', { class: 'segmented', role: 'group', 'aria-label': `${station.name} level` },
        levels.map(level => h('button', {
          type: 'button', 'aria-pressed': level === station.level, dataset: { focus: `station:${station.id}:${level}` },
          onclick: () => setLevel(station.id, level),
        }, String(level)))));
  }

  function showStation(id) {
    leaving(); // from the item to the station: Back returns
    selectTab('hideout');
    ui.station = id;
    render();
    const card = stationList.querySelector(`[data-station="${CSS.escape(id)}"]`);
    card?.scrollIntoView({ block: 'center' });
    (card?.querySelector('[aria-pressed="true"]') ?? card?.querySelector('button'))?.focus({ preventScroll: true });
  }

  /* ---- rendering --------------------------------------------------------------------------- */

  function keepFocus(change) {
    const focused = el.contains(document.activeElement) ? document.activeElement : null;
    const key = focused?.dataset.focus;
    const top = scroller.scrollTop;
    change();
    scroller.scrollTop = top;
    if (!key || focused === document.activeElement) return;
    el.querySelector(`[data-focus="${CSS.escape(key)}"]`)?.focus({ preventScroll: true });
  }

  function notesFor(tab) {
    const note = (iconName, text, ...more) => h('p', { class: 'need-hint' }, icon(iconName), h('span', null, text), more);
    const list = [];
    if (!ui.lists || tab.id === 'hideout') return list;
    const unentered = Boolean(ui.stations?.length) && ui.stations.every(station => station.level === station.minLevel);
    if (unentered && ui.checks.hideout && (tab.id === 'items' || tab.id === 'money')) {
      list.push(note('warning', 'Hideout levels are not in the game logs. Set yours, so that built levels drop out.',
        h('button', { type: 'button', class: 'btn small', dataset: { focus: 'set-levels' }, onclick: () => selectTab('hideout') }, 'Set hideout levels')));
    }
    if (!ui.lists.faction) list.push(note('question', 'The logs have not shown your faction yet: BEAR and USEC quests are both listed, never added together.'));
    if (tab.id === 'items') list.push(note('info', 'Your stash is not in the logs, so the counts are yours. Not counted: weapon builds, sell objectives and quests tarkov.dev has no data for.'));
    if (tab.id === 'raid') list.push(note('info', 'Things to place, mark with or use during a raid.'));
    if (tab.id === 'keys') list.push(note('info', 'Keys are not handed in: one of each is enough.'));
    return list;
  }

  const unfiltered = () => {
    ui.search = '';
    search.value = '';
    ui.checks = { ...DEFAULT_CHECKS };
    ui.pinned.clear();
    remember('items-filters', ui.checks);
    render();
    search.focus();
  };

  function emptyFor(tab) {
    const has = (ui.lists[tab.list]?.length ?? 0) > 0 || (ui.lists.choices ?? []).some(c => c.list === tab.list);
    if (has) {
      return emptyState({
        iconName: 'search', title: 'Nothing matches',
        text: ui.search.trim() ? `Nothing here matches "${ui.search.trim()}" with these filters.` : 'Everything here is hidden by the filters.',
        actions: [h('button', { type: 'button', class: 'btn', onclick: unfiltered }, 'Show all')],
      });
    }
    const [title, text] = {
      items: ['Nothing to collect', 'No quest or hideout level here asks for items.'],
      raid: ['Nothing to take into a raid', 'No quest here has something to place, mark or use.'],
      keys: ['No keys needed', 'No quest here asks for a key.'],
      money: ['No money needed', 'No quest or hideout level here asks for money.'],
    }[tab.id];
    return emptyState({
      iconName: tab.icon, title, text,
      actions: ui.scope === 'active' ? [h('button', { type: 'button', class: 'btn', onclick: () => selectScope('all') }, 'Show everything')] : [],
    });
  }

  function render() {
    keepFocus(() => {
      const tab = TABS.find(t => t.id === ui.tab);
      const hideout = tab.id === 'hideout';
      for (const button of tabButtons) {
        const selected = button.dataset.tab === ui.tab;
        button.setAttribute('aria-selected', String(selected));
        button.tabIndex = selected ? 0 : -1;
      }
      panel.setAttribute('aria-labelledby', `items-tab-${ui.tab}`);
      for (const button of scopeButtons) button.setAttribute('aria-pressed', String(button.dataset.scope === ui.scope));
      for (const check of checkInputs) {
        check.input.checked = Boolean(ui.checks[check.id]);
        check.el.hidden = check.id === 'fir' && !hideout && Boolean(ui.lists) && !hasFir(tab.list);
      }
      searchBox.hidden = hideout;
      filterRow.hidden = hideout;
      fill(notes, notesFor(tab));
      grid.hidden = true;
      choiceSlot.hidden = true;
      stateSlot.hidden = true;
      summary.textContent = '';

      if (ui.error && !ui.lists) {
        stateSlot.hidden = false;
        fill(stateSlot, errorState('Could not load the items', ui.error, () => load()));
      } else if (!ui.lists) {
        grid.hidden = false;
        grid.replaceChildren(...Array.from({ length: 12 }, () => h('li', { class: 'need-tile skeleton', 'aria-hidden': 'true' })));
        stateSlot.hidden = false;
        fill(stateSlot, h('p', { class: 'visually-hidden', role: 'status' }, 'Loading items…'));
      } else if (hideout) {
        stateSlot.hidden = false;
        fill(stationList, (ui.stations ?? []).map(stationCard));
        fill(stateSlot, ui.stations?.length
          ? [h('p', { class: 'need-hint' }, icon('info'), h('span', null, 'The logs do not have your hideout: press the level you have built.')), stationList]
          : emptyState({ iconName: 'hideout', title: 'No hideout data', text: 'The hideout stations have not been downloaded yet.' }));
      } else {
        const views = rowViews(tab.list);
        const choices = choicesOf(tab.list);
        grid.hidden = views.length === 0;
        grid.classList.toggle('money', tab.id === 'money');
        showTiles(tab.list, views);
        choiceSlot.hidden = choices.length === 0;
        fill(choiceSlot, choices.length
          ? [h('h2', null, tab.id === 'keys' ? 'Either key' : 'Any of these'), h('ul', { class: 'choice-list' }, choices.map(choiceRow))]
          : null);
        const open = views.filter(view => view.short > 0).length;
        summary.textContent = views.length ? `${plural(views.length, tab.id === 'keys' ? 'key' : 'item')}, ${open} still missing` : '';
        if (!views.length && !choices.length) {
          stateSlot.hidden = false;
          fill(stateSlot, emptyFor(tab));
        }
      }
      renderDetail();
    });
  }

  function selectTab(tab) {
    if (ui.tab !== tab) {
      ui.tab = tab;
      ui.selected = null;
      ui.station = null;
      ui.pinned.clear();
      scroller.scrollTop = 0;
    }
    render();
    scroller.scrollTop = 0;
  }

  function selectScope(scope) {
    if (ui.scope === scope) return;
    ui.scope = scope;
    ui.pinned.clear();
    remember('items-scope', scope);
    scroller.scrollTop = 0;
    load();
  }

  app.on('items', () => {
    if (!loadToken) return; // nothing asked for yet
    if (el.hidden) ui.stale = true;
    else reloadSoon();
  });
  app.on('state', ({ state, previous }) => {
    if (!loadToken || !previous || previous.mode === state.mode) return;
    ui.selected = null;
    ui.pinned.clear();
    ui.pending.clear();
    load();
  });

  /* ---- back and forward --------------------------------------------------------------------- */

  function restore(state) {
    const scope = ui.scope;
    Object.assign(ui, {
      tab: state.tab, scope: state.scope, checks: { ...state.checks }, search: state.search,
      selected: state.selected, station: state.station,
    });
    ui.pinned.clear();
    search.value = ui.search;
    render();
    if (!ui.lists || ui.scope !== scope) load();
    else if (ui.stale) load({ quiet: true });
  }

  return {
    el,
    place: () => (ui.tab === 'items' ? 'Items' : `Items: ${TABS.find(t => t.id === ui.tab).label}`),
    isAt: route => !route.params.get('tab') || route.params.get('tab') === ui.tab,
    snapshot: () => ({
      tab: ui.tab, scope: ui.scope, checks: { ...ui.checks }, search: ui.search, selected: ui.selected, station: ui.station,
    }),
    restore,
    scrollers: () => ({ list: scroller, detail }),
    show(route) {
      const wanted = route.params.get('tab');
      if (TABS.some(t => t.id === wanted)) ui.tab = wanted;
      render();
      if (!ui.lists) load();
      else if (ui.stale) load({ quiet: true });
    },
  };
}
