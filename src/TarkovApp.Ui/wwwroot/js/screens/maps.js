// The map screen: map choice, floors, pins with filters, the objectives without an exact
// position, and where you are. Quests and pins link both ways.
import { fill, h } from '../dom.js';
import { ago, plural, typeKey } from '../format.js';
import { icon } from '../icons.js';
import { recall, remember } from '../app.js';
import { go } from '../router.js';
import { floorsOf } from '../projection.js';
import { createMapView, pinFace } from '../map/view.js';
import { createHoverCard } from '../map/hover.js';
import { fromYou, nearStops } from '../map/btr.js';
import { renderLists, upperFloors } from '../map/lists.js';
import { FILTERS, SIDE_WORDS, filtersNow, pointedAt, questShown, raidChanged, shownBy, switched } from '../map/filters.js';
import { pinCard, pinPopup } from '../map/popups.js';
import { spotPins, wantedSpot } from '../guide/map-spot.js';
import { WORK_WORDS, workOf } from '../map/work.js';
import { emptyState, errorState } from '../ui/states.js';

// The tabs from the first map of the game on; any other map follows. The tutorial gets no tab.
const TAB_ORDER = ['ground-zero', 'streets-of-tarkov', 'customs', 'factory', 'woods', 'interchange', 'shoreline', 'reserve',
  'lighthouse', 'the-lab', 'the-labyrinth', 'icebreaker', 'terminal', 'end-of-the-line'];
const tabPlace = map => (TAB_ORDER.indexOf(map) + 1 || TAB_ORDER.length + 1);
const BELOW_GROUND = /under|bunker|basement|tunnel|garage|technical|\(-\d/i;
const LICENCES = { 'CC BY-NC-SA 4.0': 'https://creativecommons.org/licenses/by-nc-sa/4.0/' };

/** Floor buttons from the top down: upper floors, the ground, then what is under it. */
function floorOrder(floors) {
  const [ground, ...others] = floors;
  const below = others.filter(f => BELOW_GROUND.test(f.name));
  const above = others.filter(f => !BELOW_GROUND.test(f.name));
  return [...above.reverse(), ground, ...below.reverse()].filter(Boolean);
}

const noSelection = () => ({ quest: null, pinIds: new Set(), focus: null });

export function createMapsScreen(app) {
  const ui = {
    loaded: false,
    list: null,
    listError: null,
    map: null,
    detail: null,
    bring: null, // what to take along there: the maps.bring answer, or { error }
    shots: [], // the own screenshots taken on this map, for the card of a pin
    story: null, // the chapters of the main story, for what comes next in them
    storyOpen: recall('map-story-open', true),
    bringOpen: recall('map-bring-open', true),
    error: null,
    view: null,
    drawing: 'loading',
    floor: 'all',
    floorDrawn: true,
    playerFloor: null,
    filters: { ...Object.fromEntries(FILTERS.map(f => [f.id, true])), ...recall('map-filters', {}) }, // your own choice
    raidFilters: recall('map-filters-raid', null), // extracts switched by hand during a raid
    drawnFilters: '', // what the pins were last drawn with
    hiddenQuests: new Set(recall('map-hidden-quests', [])), // on every map, until you show them again
    noteClosed: null, // the raid whose extracts note was closed
    extractNames: recall('map-extract-names', true),
    placeNames: recall('map-place-names', true),
    follow: recall('map-follow', true),
    selection: noSelection(), // quest: highlighted on the map; focus: the quest the notes speak of
    quests: new Map(),
    anyOpen: false,
    pending: null, // a quest asked for by the address, waiting for the map
    extra: null, // a guide's spot that is no pin of the map
  };

  /* ---- static parts ------------------------------------------------------------------------ */

  const tabs = h('nav', { class: 'map-tabs', 'aria-label': 'Maps' });
  const filterBox = h('div', { class: 'pin-filters', role: 'group', 'aria-label': 'Pins shown' });
  const lists = h('div', { class: 'side-lists' });
  const side = h('aside', { class: 'map-side', 'aria-label': 'Pins and objectives' }, filterBox, lists);
  const tools = h('div', { class: 'map-tools' });
  const notes = h('div', { class: 'map-notes', 'aria-live': 'polite' });
  const status = h('div', { class: 'map-status', role: 'status' });
  const credit = h('p', { class: 'map-credit' });
  const slot = h('div', { class: 'map-slot' });
  const cover = h('div', { class: 'map-cover' });
  const area = h('div', { class: 'map-area' }, tools, notes, status, slot, credit, cover);
  const el = h('div', { class: 'screen maps-screen' },
    h('h1', { class: 'visually-hidden' }, 'Maps'), tabs, h('div', { class: 'map-body' }, side, area));

  new ResizeObserver(() => { if (!el.hidden) ui.view?.invalidate(); }).observe(area);
  const hover = createHoverCard(area, cardFor);
  const guidePictures = new Map(); // quest id -> step -> the player's pictures of it, or null while asked for
  const details = new Map(); // quest id -> the quests.get answer, or null while it is asked for

  /* ---- data -------------------------------------------------------------------------------- */

  async function loadList() {
    try {
      const list = await app.call('maps.list');
      ui.list = list.filter(m => m.map !== 'ground-zero-tutorial').sort((a, b) => tabPlace(a.map) - tabPlace(b.map));
      ui.listError = null;
    } catch (error) {
      ui.listError = error.message;
    }
  }

  // Only for the quest names in the list; pin titles still work without it.
  function loadQuestNames() {
    app.call('quests.list').then(rows => {
      ui.quests = new Map(rows.map(row => [row.id, row]));
      renderSide();
      renderNotes();
    }, () => {});
  }

  const questName = id => ui.quests.get(id)?.name || null;
  const isMap = name => Boolean(ui.list?.some(m => m.map === name));

  function defaultMap() {
    const raid = app.state.appState?.raid?.map;
    if (isMap(raid)) return raid;
    const last = recall('last-map', null);
    if (isMap(last)) return last;
    return [...(ui.list ?? [])].sort((a, b) => b.activeObjectives - a.activeObjectives)[0]?.map ?? null;
  }

  function destroyView() {
    ui.view?.destroy();
    ui.view = null;
    fill(slot);
  }

  let token = 0;
  async function open(name) {
    const mine = ++token;
    destroyView();
    Object.assign(ui, {
      map: name, detail: null, bring: null, error: null, drawing: 'loading', floor: 'all', floorDrawn: true,
      playerFloor: null, selection: noSelection(), anyOpen: false, extra: null,
    });
    lists.scrollTop = 0;
    renderAll();
    ui.shots = [];
    loadShots();
    loadBring();
    try {
      const detail = await app.call('maps.get', { map: name });
      if (mine !== token) return;
      ui.detail = detail;
      remember('last-map', name);
    } catch (error) {
      if (mine !== token) return;
      ui.error = error.message;
      renderAll();
      return;
    }
    renderAll();
    if (el.hidden) return;
    build();
    if (blank()) applyPending();
  }

  function loadStory() {
    app.call('story.list').then(chapters => { ui.story = chapters; renderSide(); }, () => {}); // the STORY tab says what is wrong
  }

  async function storyDone(id, stepId) {
    try {
      await app.call('story.setStep', { id, stepId, done: true }); // story.changed brings the next one
      app.toast('Ticked. To undo it, open the chapter under Quests, Story.');
    } catch (error) {
      app.toast(`Not saved: ${error.message}`, { kind: 'error' });
    }
  }

  // Beside the map, in its own time: the pins do not wait for it.
  let bringToken = 0;
  async function loadShots() {
    const map = ui.map;
    const shots = await app.call('maps.shots', { map }).catch(() => []); // the card does without
    if (map === ui.map) ui.shots = shots;
  }

  async function loadBring() {
    const mine = ++bringToken;
    const answer = await app.call('maps.bring', { map: ui.map }).catch(error => ({ error: error.message }));
    if (mine !== bringToken) return;
    ui.bring = answer;
    renderSide();
  }

  // A map with no drawing and no extent has nothing to draw; only its lists are shown.
  const blank = () => ui.detail?.projection.kind === 'none' && !ui.detail.projection.bounds;

  // Leaflet measures its element, so the map is only built while the screen is visible.
  function build() {
    if (ui.view || !ui.detail || blank()) return;
    const canvas = h('div', { class: 'map-canvas', role: 'region', 'aria-label': `${ui.detail.name} map. Arrow keys move it, plus and minus zoom; from a pin, arrow keys go to the other pins.` });
    slot.replaceChildren(canvas);
    ui.view = createMapView(canvas, ui.detail, {
      popupFor,
      hover,
      hidden: () => ({ right: tools.offsetWidth ? tools.offsetWidth + 10 : 0, bottom: status.offsetHeight + roomForStops() }),
      panels: () => [...tools.children, ...notes.children, status, credit].map(node => node.getBoundingClientRect()).filter(box => box.width),
      onDrawing: state => {
        ui.drawing = state;
        renderNotes();
      },
    });
    ui.view.leaflet.on('dragstart', () => {
      if (!app.state.appState?.raid || !ui.follow) return;
      ui.follow = false; // looking around by hand: stop pulling the map back
      renderTools();
    });
    drawPins();
    showPosition({ pan: false });
    applyPending();
    renderAll();
  }

  async function refresh() {
    const name = ui.map;
    if (!name || !ui.detail) return;
    try {
      const detail = await app.call('maps.get', { map: name });
      if (name !== ui.map) return;
      ui.detail = detail;
      drawPins();
      renderAll();
    } catch (error) {
      app.toast(`Could not refresh the map: ${error.message}`, { kind: 'error' });
    }
  }

  /* ---- pins, floors, position -------------------------------------------------------------- */

  const raidNow = () => app.state.appState?.raid ?? null;
  const followsRaid = () => recall('extracts-follow-raid', true);
  const filtersInForce = () => filtersNow(ui.filters, raidNow(), followsRaid(), ui.raidFilters);

  // A switch by hand. During a raid an extract filter holds for that raid; `keep` remembers the rest.
  function switchFilter(id, on, { keep = true } = {}) {
    const next = switched({ own: ui.filters, byHand: ui.raidFilters }, id, on, raidNow(), followsRaid());
    const forRaid = next.byHand !== ui.raidFilters;
    ui.filters = next.own;
    ui.raidFilters = next.byHand;
    if (forRaid) remember('map-filters-raid', ui.raidFilters);
    else if (keep) remember('map-filters', ui.filters);
  }

  // A raid began or ended, or the setting changed.
  function followRaid() {
    if (JSON.stringify(filtersInForce()) === ui.drawnFilters) return;
    drawPins();
    renderFilters();
  }

  // Before a screenshot the line about the BTR's stops is not there yet; its place is kept free.
  const roomForStops = () => (!positionHere() && ui.detail.pins.some(pin => pin.kind === 'btr') ? 30 : 0);
  const positionHere = () => (app.state.position?.map === ui.map ? app.state.position : null);

  function drawPins() {
    const on = filtersInForce();
    ui.drawnFilters = JSON.stringify(on);
    const byKind = shownBy(on);
    const byQuest = questShown(ui.hiddenQuests, ui.selection.pinIds);
    ui.view?.setPins(ui.extra ? [...ui.detail.pins, ui.extra] : ui.detail.pins, {
      shown: pin => byKind(pin) && byQuest(pin),
      names: ui.extractNames,
      said: new Map(nearStops(positionHere(), ui.detail.pins).map(({ pin, metres }) => [pin.id, `BTR: ${pin.title}, ${metres} m`])),
    });
    ui.view?.setLabels(ui.placeNames ? ui.detail.labels ?? [] : []);
    ui.view?.select(ui.selection);
  }

  // Your choice of the quests to see here. What was pointed at is let go, or it would stay in sight.
  function hideQuests(ids, hide) {
    for (const id of ids) {
      if (hide) ui.hiddenQuests.add(id);
      else ui.hiddenQuests.delete(id);
    }
    remember('map-hidden-quests', [...ui.hiddenQuests]);
    if (hide && ids.includes(ui.selection.focus)) {
      ui.selection = noSelection();
      ui.extra = null;
    }
    drawPins();
    renderSide();
    renderNotes();
  }

  function setFloor(id) {
    ui.floor = id;
    ui.floorDrawn = ui.view ? ui.view.setFloor(id) : true;
    renderTools();
    renderNotes();
  }

  function popupFor(pin) {
    return pinPopup(pin, ui.detail, id => go('quests', '', { quest: id }),
      id => app.call('spot.remove', { id }).catch(error => app.toast(`Not removed: ${error.message}`, { kind: 'error' })));
  }

  function questDetail(id) {
    if (!details.has(id)) {
      details.set(id, null);
      app.call('quests.get', { id }).then(answer => {
        details.set(id, answer);
        hover.redraw();
      }, () => details.delete(id));
    }
    return details.get(id);
  }

  function picturesOf(pin) {
    if (!guidePictures.has(pin.questId)) {
      guidePictures.set(pin.questId, null);
      app.call('guide.get', { id: pin.questId }).then(guide => {
        guidePictures.set(pin.questId, new Map(guide.steps.map(step => [step.objectiveId, step.pictures])));
        if (guide.steps.some(step => step.pictures.length)) hover.redraw();
      }, () => guidePictures.delete(pin.questId));
    }
    return guidePictures.get(pin.questId)?.get(pin.objectiveId) ?? [];
  }

  // What the popup of a resting pointer says.
  function cardFor(pin) {
    return pinCard(pin, ui.detail, { questDetail, traderOf: id => ui.quests.get(id)?.trader.name, fromYou: stop => (positionHere() ? fromYou(positionHere(), stop) : null), picturesOf, shots: ui.shots });
  }

  /** Shows these pins: their kinds switched on, their floor chosen, the map moved to them. */
  function focusPins(pins, quest) {
    for (const pin of pins) {
      if (!shownBy(filtersInForce())(pin)) switchFilter(FILTERS.find(f => f.has(pin)).id, true, { keep: false });
    }
    const ground = ui.detail.floors[0]?.id;
    const floors = new Set(pins.map(pin => floorsOf(pin, ui.detail.floors)[0]));
    const [only] = floors;
    ui.selection = { quest: quest ?? null, pinIds: new Set(pins.map(pin => pin.id)), focus: quest ?? null };
    drawPins();
    setFloor(floors.size === 1 && only !== ground ? only : 'all');
    ui.view?.focus(ui.selection.pinIds);
    renderFilters();
    renderSide();
    renderNotes();
  }

  function clearSelection() {
    ui.selection = noSelection();
    ui.extra = null;
    drawPins(); // a hidden quest that was pointed at goes again
    ui.view?.fit();
    setFloor('all');
    renderSide();
    renderNotes();
  }

  // From a list: what is pointed at already is let go by the same click.
  function togglePins(pins, quest) {
    if (pointedAt(ui.selection, pins)) clearSelection();
    else focusPins(pins, quest);
  }

  async function toggleObjective(quest, objective) {
    const asked = `${quest}/${objective}`;
    if (ui.selection.asked === asked) {
      clearSelection();
      return;
    }
    await showQuest(quest, objective);
    if (ui.selection.focus === quest) ui.selection.asked = asked; // gone with the next selection
  }

  // The pins of a quest, or of one of its objectives. A shared pin (an exit, a door, a boss area)
  // names only one quest, so the quest's own list of pins is asked for as well.
  async function pinsOf(questId, objectiveId) {
    let ids = [];
    try {
      const quest = await app.call('quests.get', { id: questId });
      ids = quest.objectives.filter(o => !objectiveId || o.id === objectiveId).flatMap(o => o.pinIds);
    } catch {
      /* the pins still name their quest */
    }
    if (!ui.detail) return [];
    const listed = new Set(ids);
    const theirs = p => p.questId === questId;
    const pins = ui.detail.pins.filter(p => listed.has(p.id) || (!objectiveId && theirs(p)));
    return pins.length ? pins : ui.detail.pins.filter(theirs);
  }

  async function showQuest(questId, objectiveId, spot = null) {
    const map = ui.map;
    let pins = await pinsOf(questId, objectiveId);
    const at = spot ? await spotPins(app, pins, { questId, objectiveId, spot }, ui.detail?.pins) : null;
    if (map !== ui.map) return;
    ui.extra = at?.extra ?? null;
    pins = at?.pins ?? pins;
    if (pins.length && ui.view) {
      focusPins(pins, questId);
      return;
    }
    // Nothing to point at: the list marks the quest and the note says so.
    ui.selection = { ...noSelection(), focus: questId };
    ui.view?.select(ui.selection);
    renderSide();
    renderNotes();
    lists.querySelector('.quest-group.current')?.scrollIntoView({ block: 'nearest' });
  }

  // A single pin asked for by the address, such as the place where a story chapter starts.
  function showPin(id) {
    const pin = ui.detail.pins.find(p => p.id === id);
    if (pin && ui.view) focusPins([pin], null);
    else app.toast('That pin is not on this map now.');
  }

  // A quest, an objective or a pin asked for by the address: #/maps/customs?quest=…&objective=…, ?pin=…
  function applyPending() {
    const wanted = ui.pending;
    if (!wanted || !ui.detail || (!ui.view && !blank())) return;
    ui.pending = null;
    if (wanted.restore) putBack(wanted.restore);
    else if (wanted.pin) showPin(wanted.pin);
    else showQuest(wanted.quest, wanted.objective, wanted.spot);
  }

  /* ---- back and forward --------------------------------------------------------------------- */

  function snapshot() {
    const map = ui.view?.leaflet;
    return {
      map: ui.map, floor: ui.floor, extra: ui.extra, anyOpen: ui.anyOpen, filters: { ...ui.filters },
      selection: { ...ui.selection, pinIds: [...ui.selection.pinIds] },
      view: map ? { center: map.getCenter(), zoom: map.getZoom() } : null,
    };
  }

  // The map as it was left, once it is drawn: pins, what was pointed at, floor and view.
  function putBack(state) {
    Object.assign(ui, {
      extra: state.extra, anyOpen: state.anyOpen, filters: { ...state.filters },
      selection: { ...state.selection, pinIds: new Set(state.selection.pinIds) },
    });
    drawPins();
    setFloor(state.floor);
    if (state.view) ui.view?.leaflet.setView(state.view.center, state.view.zoom, { animate: false });
    renderAll();
  }

  function restore(state) {
    // as with a map picked from the tabs: looking elsewhere than the raid stops the following
    const raid = raidNow();
    if (raid && state.map !== raid.map) ui.follow = false;
    ui.pending = { restore: state };
    if (!ui.loaded) {
      ui.loaded = true;
      ui.map = state.map;
      start();
    } else if (state.map && state.map !== ui.map) {
      open(state.map);
    } else {
      comeBack();
    }
  }

  // The same map again: it may not be built yet, and the raid may have changed while away.
  function comeBack() {
    if (!ui.view && ui.detail && !blank()) {
      build();
      return;
    }
    ui.view?.invalidate();
    followRaid();
    applyPending();
    showPosition({ pan: false });
    renderAll();
  }

  function showPosition({ pan }) {
    if (!ui.view || !ui.detail) return;
    const position = app.state.position;
    if (!position || position.map !== ui.map) {
      ui.view.setPosition(null);
      ui.playerFloor = null;
      return;
    }
    const floor = floorsOf(position, ui.detail.floors).find(id => id !== ui.detail.floors[0]?.id) ?? 'all';
    if (ui.follow && floor !== (ui.playerFloor ?? 'all')) setFloor(floor);
    ui.playerFloor = floor;
    ui.view.setPosition(position, { follow: pan && ui.follow });
  }

  /* ---- drawing the page -------------------------------------------------------------------- */

  // Rebuilding a part must not throw away the keyboard position or the list's scroll.
  function keepFocus(change) {
    const focused = el.contains(document.activeElement) ? document.activeElement : null;
    const key = focused?.dataset.focus;
    const top = lists.scrollTop;
    change();
    lists.scrollTop = top;
    if (key && !focused.isConnected) el.querySelector(`[data-focus="${CSS.escape(key)}"]`)?.focus({ preventScroll: true });
  }

  function renderTabs() {
    keepFocus(() => {
      fill(tabs, (ui.list ?? []).map(entry => h('button', {
        type: 'button', class: 'map-tab', 'aria-current': entry.map === ui.map ? 'page' : null,
        dataset: { focus: `tab:${entry.map}` },
        onclick: () => {
          const raid = app.state.appState?.raid;
          if (raid && entry.map !== raid.map) ui.follow = false;
          go('maps', entry.map);
        },
      },
      h('span', null, entry.name),
      entry.activeObjectives
        ? h('span', { class: 'tab-count', title: `${plural(entry.activeObjectives, 'active objective')} here` }, entry.activeObjectives)
        : null,
      entry.drawable ? null : h('span', { class: 'tab-note' }, 'no drawing'))));
    });
  }

  function renderFilters() {
    keepFocus(() => {
      const pins = ui.detail?.pins ?? [];
      const legend = pin => h('span', { class: 'legend', 'aria-hidden': 'true' }, pinFace(pin));
      // Kinds of exit that have no filter of their own, explained where the map has them.
      const explain = (faction, text) => (pins.some(p => p.kind === 'extract' && (p.faction ?? null) === faction)
        ? h('p', { class: 'legend-row' }, legend({ kind: 'extract', faction }), h('span', null, text))
        : null);
      fill(filterBox, FILTERS.map(filter => {
        // The app repeats an exit for each quest that names it; it is still one exit.
        const count = new Set(pins.filter(filter.has).map(p => (p.kind === 'extract' ? `${p.title}/${p.faction}/${p.x}/${p.z}` : p.id))).size;
        if (!count) return null;
        const input = h('input', { type: 'checkbox', checked: Boolean(filtersInForce()[filter.id]), dataset: { focus: `filter:${filter.id}` } });
        input.addEventListener('change', () => {
          switchFilter(filter.id, input.checked);
          drawPins();
          renderNotes();
          renderStatus();
        });
        return h('label', { class: 'check' }, input, legend(filter.sample), h('span', null, filter.label), h('span', { class: 'count' }, count));
      }), explain('shared', 'Shared: PMC and Scav'), explain(null, 'Extract, side not known'), workLegend(pins, legend),
      pins.some(p => p.mine)
        ? h('p', { class: 'legend-row' }, legend({ kind: 'objective', mine: true }), h('span', null, 'Your saved spot'))
        : null);
    });
  }

  // The shapes of the quest pins this map has.
  function workLegend(pins, legend) {
    const works = new Set(pins.filter(p => p.kind === 'objective').map(workOf));
    const rows = Object.entries(WORK_WORDS).filter(([work]) => works.has(work)).map(([work, words]) => h('li', { class: 'legend-row' },
      legend({ kind: 'objective', objectiveType: work }), h('span', null, words)));
    return rows.length ? h('ul', { class: 'legend-work', 'aria-label': 'Quest pin shapes' }, rows) : null;
  }

  function renderSide() {
    keepFocus(() => {
      if (!ui.detail) {
        fill(lists);
        return;
      }
      renderLists(lists, {
        detail: ui.detail,
        story: ui.story,
        storyOpen: ui.storyOpen,
        bring: ui.bring,
        bringOpen: ui.bringOpen,
        questName,
        mapName: map => app.state.mapNames.get(map) ?? map,
        selection: ui.selection,
        anyOpen: ui.anyOpen,
        hidden: ui.hiddenQuests,
        actions: {
          hide: hideQuests,
          peek: (pin, row) => hover.enter(pin, row),
          unpeek: () => hover.leave(),
          focus: togglePins,
          showObjective: toggleObjective,
          open: id => go('quests', '', { quest: id }),
          storyDone,
          storyToggled: isOpen => { ui.storyOpen = isOpen; remember('map-story-open', isOpen); },
          openStory: () => go('quests', '', { tab: 'story' }),
          openMap: (map, pin) => {
            if (raidNow() && map !== raidNow().map) ui.follow = false;
            go('maps', map, pin ? { pin } : null);
          },
          bringToggled: isOpen => { ui.bringOpen = isOpen; remember('map-bring-open', isOpen); },
          anyToggled: isOpen => { ui.anyOpen = isOpen; },
          typeIcon: typeKey,
        },
      });
    });
    hover.tidy();
  }

  function renderTools() {
    keepFocus(() => {
      if (!ui.detail || blank()) {
        fill(tools);
        return;
      }
      const floors = ui.detail.floors;
      const floorButton = (id, label) => h('button', {
        type: 'button', class: 'focus-inset', 'aria-pressed': ui.floor === id,
        dataset: { focus: `floor:${id}` },
        onclick: () => setFloor(id),
      }, label);
      const toggle = (key, label, apply) => {
        const input = h('input', { type: 'checkbox', checked: Boolean(ui[key]), dataset: { focus: `toggle:${key}` } });
        input.addEventListener('change', () => {
          ui[key] = input.checked;
          remember(`map-${key}`, ui[key]);
          apply();
        });
        return h('label', { class: 'check' }, input, h('span', null, label));
      };
      // A tick as well as the colour says whether the names are on.
      const nameButton = (key, label) => h('button', {
        type: 'button', class: 'btn small name-toggle', 'aria-pressed': ui[key], dataset: { focus: `toggle:${key}` },
        onclick: () => {
          ui[key] = !ui[key];
          remember(key === 'extractNames' ? 'map-extract-names' : 'map-place-names', ui[key]);
          renderTools();
          drawPins();
        },
      }, h('span', { class: 'toggle-mark', 'aria-hidden': 'true' }, ui[key] ? icon('check') : null), label);
      fill(tools,
        floors.length > 1
          ? h('div', { class: 'floor-picker', role: 'group', 'aria-label': 'Floor' },
            h('span', { class: 'tool-title', 'aria-hidden': 'true' }, icon('layers'), 'Floor'),
            floorButton('all', 'All floors'),
            floorOrder(floors).map(floor => floorButton(floor.id, floor.name)))
          : null,
        h('div', { class: 'tool-box' },
          h('button', { type: 'button', class: 'btn small', dataset: { focus: 'fit' }, onclick: () => ui.view?.fit() }, icon('target'), 'Whole map'),
          nameButton('extractNames', 'Extract names'),
          ui.detail.labels?.length ? nameButton('placeNames', 'Place names') : null,
          toggle('follow', 'Follow me', () => showPosition({ pan: true }))));
    });
  }

  const note = (iconName, text, ...actions) => h('div', { class: 'note-box' }, icon(iconName), h('p', null, text), actions);
  const noteButton = (focus, label, onclick) => h('button', { type: 'button', class: 'btn small', dataset: { focus }, onclick }, label);

  function renderNotes() {
    keepFocus(() => {
      const detail = ui.detail;
      if (!detail) {
        fill(notes);
        return;
      }
      const out = [];
      if (ui.drawing === 'none' && !blank()) out.push(note('info', `There is no drawing of ${detail.name} yet. Pins are shown on a plain grid.`));
      if (ui.drawing === 'failed') {
        out.push(note('offline', 'The map drawing could not be loaded. Pins are shown on a plain grid.',
          noteButton('retry-drawing', 'Try again', () => { destroyView(); ui.drawing = 'loading'; build(); })));
      }
      if (ui.drawing === 'loading' && !blank()) out.push(note('refresh', 'Loading the drawing…'));
      if (!ui.floorDrawn) out.push(note('info', 'This floor has no drawing. Pins on other floors are dimmed.'));

      const quest = ui.selection.focus;
      if (quest) {
        const label = questName(quest)
          ?? detail.pins.find(p => p.questId === quest && p.kind === 'objective')?.title
          ?? detail.unplaced.find(u => u.questId === quest)?.questName
          ?? 'This quest';
        const pinned = ui.selection.pinIds.size > 0 || detail.pins.some(p => p.questId === quest);
        out.push(note(pinned ? 'maps' : 'question', pinned ? `Showing: ${label}` : `${label} has no pinned position on this map.`,
          noteButton('focus-open', 'Open quest', () => go('quests', '', { quest })),
          noteButton('focus-clear', 'Show all', clearSelection)));
      } else if (ui.selection.pinIds.size) {
        const pins = detail.pins.filter(p => ui.selection.pinIds.has(p.id));
        out.push(note('maps', `Showing: ${pins.length === 1 ? pins[0].title : plural(pins.length, 'place')}`,
          noteButton('focus-clear', 'Show all', clearSelection)));
      }
      const raid = raidNow();
      if (raid && raid.map !== ui.map && isMap(raid.map)) {
        out.push(note('position', `You are in a raid on ${app.state.mapNames.get(raid.map) ?? raid.map}.`,
          noteButton('go-raid', 'Show it', () => { ui.follow = true; go('maps', raid.map); })));
      }
      const side = raidChanged(ui.filters, raid, followsRaid(), ui.raidFilters);
      if (side && ui.noteClosed !== raid.startedAt && detail.pins.some(p => p.kind === 'extract')) {
        out.push(note('extract', `${SIDE_WORDS[side]} raid: only ${SIDE_WORDS[side]} extracts are shown.`,
          noteButton('extracts-both', 'Show both', () => {
            switchFilter('extract-pmc', true);
            switchFilter('extract-scav', true);
            followRaid();
            renderNotes();
          }),
          noteButton('extracts-ok', 'OK', () => { ui.noteClosed = raid.startedAt; renderNotes(); })));
      }
      fill(notes, out);
    });
    ui.view?.relayout();
  }

  function renderStatus() {
    keepFocus(() => {
      if (!ui.detail || blank()) {
        fill(status);
        return;
      }
      const position = positionHere();
      const stops = filtersInForce().btr ? nearStops(position, ui.detail.pins) : [];
      status.classList.toggle('two', stops.length > 0);
      if (position) {
        const floor = upperFloors(position, ui.detail.floors)[0];
        fill(status, icon('position'), h('span', null, `You were here${floor ? `, ${floor}` : ''} (screenshot ${ago(position.takenAt)})`),
          stops.length
            ? h('div', { class: 'near-stops' }, icon('btr'), h('span', null, 'BTR stops near you:'),
              stops.map(({ pin }) => h('button', { type: 'button', class: 'link', title: 'Show this stop', dataset: { focus: pin.id }, onclick: () => togglePins([pin], null) },
                `${pin.title} (${fromYou(position, pin)})`)))
            : null);
      } else if (app.state.appState?.readScreenshots === false) {
        fill(status, icon('camera'), h('span', null, 'Positions from screenshots are off.'),
          h('button', { type: 'button', class: 'link', dataset: { focus: 'to-settings' }, onclick: () => go('settings') }, 'Settings'));
      } else {
        fill(status, icon('camera'), h('span', null, 'No position yet. Take a screenshot in a raid to see where you are.'));
      }
    });
    ui.view?.relayout();
  }

  function renderCredit() {
    const projection = ui.detail?.projection;
    if (!projection?.author) {
      fill(credit);
      return;
    }
    const link = LICENCES[projection.licence];
    fill(credit,
      `${projection.kind === 'svg' ? 'Drawing' : 'Map'}: ${projection.author}`,
      projection.licence
        ? [', ', link ? h('a', { href: link, target: '_blank', rel: 'noopener noreferrer' }, projection.licence) : projection.licence]
        : null);
  }

  function renderCover() {
    let content = null;
    if (ui.listError && !ui.list) content = errorState('Could not load the maps', ui.listError, start);
    else if (ui.error) content = errorState('Could not load this map', ui.error, () => open(ui.map));
    else if (ui.list && !ui.list.length) content = emptyState({ iconName: 'maps', title: 'No maps yet', text: 'Map data has not been downloaded. Check your connection and start the app again.' });
    else if (blank()) content = emptyState({ iconName: 'maps', title: `No drawing of ${ui.detail.name} yet`, text: 'There is nothing to put pins on. Its objectives are listed beside this.' });
    else if (!ui.detail) content = h('div', { class: 'state', role: 'status' }, h('div', { class: 'loading-bar' }), h('p', null, 'Loading the map…'));
    cover.hidden = !content;
    fill(cover, content);
  }

  function renderAll() {
    renderTabs();
    renderFilters();
    renderSide();
    renderTools();
    renderNotes();
    renderStatus();
    renderCredit();
    renderCover();
  }

  /* ---- start and events -------------------------------------------------------------------- */

  async function start() {
    ui.listError = null;
    renderAll();
    await loadList();
    loadQuestNames();
    loadStory();
    const name = ui.map ?? defaultMap();
    if (name) await open(name);
    else renderAll();
  }

  app.on('guide.changed', ({ questId }) => guidePictures.delete(questId));
  app.on('quests', async () => {
    if (!ui.loaded) return;
    details.clear();
    await loadList();
    renderTabs();
    loadQuestNames();
    loadStory(); // a new wipe drops its ticks
    await refresh();
  });
  app.on('items', () => { if (ui.loaded && ui.map) loadBring(); }); // comes with every change of a quest, too
  app.on('story', () => {
    if (!ui.loaded) return;
    loadStory();
    refresh();
  }); // a begun chapter takes its start pins with it
  app.on('state', ({ state, previous }) => {
    if (!ui.loaded) return;
    if (previous && previous.mode !== state.mode) {
      details.clear();
      guidePictures.clear();
      start();
      return;
    }
    if (!el.hidden) followRaid();
    renderNotes();
    renderStatus();
  });
  app.on('raid', raid => {
    if (!ui.loaded || el.hidden) return;
    if (raid && raid.map !== ui.map && ui.follow && isMap(raid.map)) {
      go('maps', raid.map, undefined, { replace: true });
      return;
    }
    showPosition({ pan: false });
    renderNotes();
    renderStatus();
  });
  app.on('position', position => {
    if (!ui.loaded || el.hidden) return;
    if (position.map === ui.map) loadShots(); // a new screenshot of this map
    if (position.map !== ui.map && ui.follow && isMap(position.map)) {
      go('maps', position.map, undefined, { replace: true });
      return;
    }
    if (ui.detail?.pins.some(pin => pin.kind === 'btr')) drawPins(); // other stops may be the near ones now
    showPosition({ pan: true });
    renderStatus();
  });
  setInterval(() => { if (ui.loaded && !el.hidden && app.state.position) renderStatus(); }, 15000);

  return {
    el,
    place: () => (ui.map ? `Maps: ${app.state.mapNames.get(ui.map) ?? ui.detail?.name ?? ui.map}` : 'Maps'),
    isAt: route => !route.params.get('quest') && !route.params.get('pin') && (!route.arg || route.arg === ui.map),
    snapshot,
    restore,
    scrollers: () => ({ list: lists }),
    show(route) {
      const name = route.arg || null;
      const quest = route.params.get('quest');
      const pin = route.params.get('pin');
      // An address without a quest or pin drops one that never got its map.
      ui.pending = quest ? { quest, objective: route.params.get('objective'), spot: wantedSpot(route.params) } : pin ? { pin } : null;
      if (!ui.loaded) {
        ui.loaded = true;
        ui.map = name;
        start();
      } else if (name && name !== ui.map) {
        open(name);
      } else {
        comeBack();
      }
    },
  };
}
