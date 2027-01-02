// The small maps of a guide's steps: the app's own map without any of its controls, centred on a
// step's spot. A map is built only while its card is near the screen, and dropped again after.
import * as L from '../../lib/leaflet/leaflet-src.esm.js';
import { fill, h } from '../dom.js';
import { icon } from '../icons.js';
import { createMapView } from '../map/view.js';
import { floorsOf } from '../projection.js';

const ACROSS = 140; // metres of ground a small map is wide

/** `scroller` is what the cards scroll in; `open(spot, objectiveId)` shows the full map. */
export function createMiniMaps(app, scroller, open) {
  const details = new Map(); // map name -> Promise of maps.get, asked once
  const watched = new WeakMap(); // element -> the map in it
  const observer = typeof IntersectionObserver === 'function'
    ? new IntersectionObserver(entries => {
      for (const entry of entries) watched.get(entry.target)?.near(entry.isIntersecting);
    }, { root: scroller, rootMargin: '300px 0px' })
    : null;

  function detailFor(map) {
    if (!details.has(map)) {
      details.set(map, app.call('maps.get', { map }).catch(error => {
        details.delete(map);
        throw error;
      }));
    }
    return details.get(map);
  }

  /**
   * The small map of one step: `step` is the guide's GuideStep, which has at least one spot. `named` puts
   * the map's name under it, which a quest on one map has already said.
   */
  function create(step, { named = true } = {}) {
    const spots = step.spots;
    let at = 0;
    let isNear = false;
    let view = null;
    let shownMap = null;
    let token = 0;

    const canvas = h('div', { class: 'guide-canvas' });
    canvas.inert = true; // the card's button takes the click; the drawing itself is a picture here
    const message = h('p', { class: 'guide-map-note', hidden: true });
    const button = h('button', { type: 'button', class: 'guide-map-open focus-inset', dataset: { focus: `map:${step.objectiveId}` }, onclick: () => open(spots[at], step.objectiveId) });
    const caption = h('span', { class: 'guide-map-caption' });
    const count = h('span', { class: 'count', 'aria-live': 'polite' });
    const arrow = (iconName, label, by) => h('button', {
      type: 'button', class: 'step focus-inset', 'aria-label': label, dataset: { focus: `spot:${step.objectiveId}:${by}` },
      onclick: () => { at = (at + by + spots.length) % spots.length; show(); },
    }, icon(iconName));
    const el = h('div', { class: 'guide-map' },
      h('div', { class: 'guide-map-frame' }, canvas, message, button),
      h('div', { class: 'guide-map-foot' },
        caption,
        spots.length > 1
          ? h('span', { class: 'guide-map-stepper', role: 'group', 'aria-label': 'Spots of this step' },
            arrow('back', 'Previous spot', -1), count, arrow('forward', 'Next spot', 1))
          : null));

    const pin = (spot, index) => ({
      id: `guide:${index}`,
      kind: 'objective',
      x: spot.x,
      y: spot.y,
      z: spot.z,
      top: null,
      bottom: null,
      outline: null,
      title: step.text,
      subtitle: null,
      questId: null,
      objectiveId: step.objectiveId,
      objectiveType: step.type,
      faction: null,
      mine: spot.mine,
    });

    const say = text => {
      message.textContent = text ?? '';
      message.hidden = !text;
    };

    function drop() {
      token += 1;
      view?.destroy();
      view = null;
      shownMap = null;
      fill(canvas);
    }

    // Puts the spot in the middle, on its floor, the other spots of this map around it.
    function centre(detail) {
      const spot = spots[at];
      // the shown spot first, so that it is not the one that steps aside for another
      const here = spots.map((s, i) => [s, i]).filter(([s]) => s.map === spot.map)
        .sort(([, a], [, b]) => (b === at) - (a === at));
      view.setPins(here.map(([s, i]) => pin(s, i)), { shown: () => true, names: false });
      view.select({ quest: null, pinIds: new Set([`guide:${at}`]) });
      view.setFloor(floorsOf(spot, detail.floors)[0] ?? 'all');
      const width = canvas.clientWidth || 280;
      const scale = Math.abs(detail.projection.transform?.[0] ?? 1) || 1;
      const low = detail.projection.minZoom ?? 0;
      const high = detail.projection.maxZoom ?? 5;
      const zoom = Math.min(high + 1, Math.max(low - 1, Math.log2(width / (ACROSS * scale))));
      view.leaflet.setView(L.latLng(spot.z, spot.x), zoom, { animate: false });
    }

    async function show() {
      const spot = spots[at];
      const name = app.state.mapNames.get(spot.map) ?? spot.map;
      button.setAttribute('aria-label', `Open the ${name} map at this spot`);
      button.title = `Open the ${name} map here`;
      // without the map's name the ground floor goes unsaid too
      const where = [named ? name : null, named || spot.floor !== 'Ground' ? spot.floor : null].filter(Boolean).join(' · ');
      fill(caption, where ? h('span', null, where) : null, spot.mine ? h('span', { class: 'guide-mine' }, 'your spot') : null);
      count.textContent = `${at + 1} of ${spots.length}`;
      if (!isNear) return;
      const mine = ++token;
      let detail;
      try {
        detail = await detailFor(spot.map);
      } catch {
        if (mine === token) say('The map could not be loaded.');
        return;
      }
      if (mine !== token || !isNear) return;
      if (detail.projection.kind === 'none') {
        view?.destroy();
        view = null;
        shownMap = null;
        fill(canvas);
        say(`No drawing of ${detail.name} yet.`);
        return;
      }
      say(null);
      if (view && shownMap === spot.map) {
        centre(detail);
        return;
      }
      view?.destroy();
      const inner = h('div', { class: 'map-canvas' });
      fill(canvas, inner);
      view = createMapView(inner, detail, {
        popupFor: () => h('span'),
        onDrawing: state => say(state === 'failed' ? 'The map drawing could not be loaded.' : null),
      });
      shownMap = spot.map;
      const map = view.leaflet;
      for (const handler of [map.dragging, map.scrollWheelZoom, map.doubleClickZoom, map.boxZoom, map.keyboard, map.touchZoom]) {
        handler?.disable();
      }
      view.setLabels(detail.labels ?? []);
      centre(detail);
    }

    const mini = {
      el,
      near(next) {
        if (next === isNear) return;
        isNear = next;
        if (next) show();
        else drop();
      },
      destroy() {
        observer?.unobserve(el);
        isNear = false;
        drop();
      },
    };
    watched.set(el, mini);
    show(); // the caption and labels; the map itself when it comes near
    if (observer) observer.observe(el);
    else mini.near(true);
    return mini;
  }

  return { create };
}
