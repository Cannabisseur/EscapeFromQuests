// The Leaflet map: the drawing, its floors, the pins and where you are. Text from the data only
// ever reaches Leaflet as DOM elements, never as strings that Leaflet would parse as HTML.
import * as L from '../../lib/leaflet/leaflet-src.esm.js';
import { h, s, safeImageUrl, safeTileTemplate } from '../dom.js';
import { icon } from '../icons.js';
import { isShownOn, rotate, screenHeading, svgWorldCorners, unrotate } from '../projection.js';
import { loadDrawing } from './drawing.js';
import { PIN_KEYS, pinAfter } from './keys.js';
import { SHAPES, workOf } from './work.js';

const COLOURS = { objective: '#e7c65a', story: '#d9bcff', key: '#ff9f45', extract: '#8de736', transit: '#54c1ff', btr: '#4fe0c0', boss: '#ff6f61' };
const ORDER = ['objective', 'story', 'key', 'boss', 'extract', 'transit', 'btr']; // what matters most first
const rank = pin => ORDER.indexOf(pin.kind);
const STEP = 24; // pixels a covered pin moves aside, and where it may go
// In steps, and in order of preference: positive is towards the middle of the map.
const NUDGES = [[0, 0], [1, 0], [0, 1], [1, 1], [2, 0], [0, 2], [-1, 0], [0, -1], [-1, 1], [1, -1], [-1, -1], [3, 0], [0, 3], [-2, 0], [0, -2], [-3, 0]];

// Where an extract's name may go, as [left, top] from its pin and the name's size: below, above,
// right, left, the four corners, then a row further below or above.
const NAME_SPOTS = [
  (pin, w) => [pin.x + pin.width / 2 - w / 2, pin.bottom + 4],
  (pin, w, h) => [pin.x + pin.width / 2 - w / 2, pin.top - h - 4],
  (pin, w, h) => [pin.right + 4, pin.y + pin.height / 2 - h / 2],
  (pin, w, h) => [pin.left - w - 4, pin.y + pin.height / 2 - h / 2],
  (pin) => [pin.right - 6, pin.bottom],
  (pin, w) => [pin.left - w + 6, pin.bottom],
  (pin, w, h) => [pin.right - 6, pin.top - h],
  (pin, w, h) => [pin.left - w + 6, pin.top - h],
  (pin, w, h) => [pin.x + pin.width / 2 - w / 2, pin.bottom + h + 6],
  (pin, w, h) => [pin.x + pin.width / 2 - w / 2, pin.top - 2 * h - 6],
];
const nameRank = pin => ({ pmc: 0, shared: 1, scav: 3 })[pin.faction] ?? 2; // whose names go first
const GAP = 3; // clear space kept around a name
// Where a place name may go when its spot is taken, still beside it: [across, down] in halves of
// its width and in heights of one line, the nearest first.
const PLACE_NUDGES = [[0, 0], [0, -0.5], [0, 0.5], [0, -1], [0, 1], [0.5, 0], [-0.5, 0], [1, 0], [-1, 0],
  [0.5, -1], [-0.5, -1], [0.5, 1], [-0.5, 1], [1, -1], [-1, -1], [1, 1], [-1, 1], [0, -1.5], [0, 1.5],
  [1, -1.5], [-1, -1.5], [1, 1.5], [-1, 1.5], [0, -2], [0, 2]];
// A name of several words may be written on two lines: split where the longer line is shortest.
function onTwoLines(name) {
  const words = name.split(' ');
  if (words.length < 2 || name.length < 9) return null;
  const splits = words.slice(1).map((_, i) => [words.slice(0, i + 1).join(' '), words.slice(i + 1).join(' ')]);
  const longest = pair => Math.max(pair[0].length, pair[1].length);
  return splits.sort((a, b) => longest(a) - longest(b))[0].join('\n');
}

const SIDES = { pmc: ['PMC'], scav: ['Scav'], shared: ['PMC', 'Scav'] };
const near = (a, b) => Math.abs(a.x - b.x) <= 20 && Math.abs(a.z - b.z) <= 20;
// Where a PMC and a Scav exit share a name, the name says who can use the one it stands at.
function exitName(pin, all, shown) {
  if (pin.kind !== 'extract') return pin.title;
  const namesake = p => p.kind === 'extract' && p.title === pin.title;
  if (new Set(all.filter(namesake).map(p => p.faction)).size < 2) return pin.title;
  const sides = new Set(shown.filter(p => namesake(p) && near(p, pin)).flatMap(p => SIDES[p.faction] ?? []));
  const written = ['PMC', 'Scav'].filter(side => sides.has(side)).join(' + ');
  return written ? `${pin.title} (${written})` : pin.title;
}

/** The shape and icon of a pin. The filter list shows the same, as the legend. */
export function pinFace(pin) {
  if (pin.kind === 'objective') {
    const work = workOf(pin);
    const d = SHAPES[work] ?? SHAPES.other;
    return h('span', { class: `pin pin-objective work-${work ?? 'any'}${pin.mine ? ' mine' : ''}` },
      s('svg', { class: 'pin-shape', viewBox: '0 0 28 28', 'aria-hidden': 'true' }, s('path', { class: 'rim', d }), s('path', { class: 'edge', d })),
      icon(!work || work === 'other' ? 'objective' : work));
  }
  const side = pin.kind === 'extract' ? pin.faction ?? 'unknown' : null;
  return h('span', { class: `pin pin-${pin.kind}${side ? ` faction-${side}` : ''}` }, icon(side === 'unknown' ? 'question' : pin.kind));
}

const latLng = point => L.latLng(point.z, point.x); // latitude is world z, longitude is world x
const boundsOf = corners => L.latLngBounds(corners.map(([x, z]) => L.latLng(z, x)));

/** Screen pixels from world metres: rotate, then the map's transform. */
function crsFor(rotation, transform) {
  const [a, b, c, d] = transform ?? [1, 0, 1, 0];
  return L.Util.extend({}, L.CRS.Simple, {
    projection: {
      project(position) {
        const { rx, ry } = rotate(position.lng, position.lat, rotation);
        return new L.Point(rx, ry);
      },
      unproject(point) {
        const { x, z } = unrotate(point.x, point.y, rotation);
        return new L.LatLng(z, x);
      },
    },
    transformation: new L.Transformation(a, b, -c, d),
  });
}

/**
 * Builds a map in `element`. `onDrawing` hears 'loading', 'ready', 'none' or 'failed';
 * `popupFor(pin)` returns the element shown when a pin is opened; `hidden()` says how much of
 * the right and bottom edges other panels lie over, and `panels()` lists those panels' boxes.
 * `hover` is told which pin the pointer or the keyboard is on.
 */
export function createMapView(element, detail, { onDrawing, popupFor, hover, hidden = () => ({ right: 0, bottom: 0 }), panels = () => [] }) {
  const projection = detail.projection;
  const rotation = projection.rotation ?? 0;
  const bounds = boundsOf(projection.bounds ?? [[-100, -100], [100, 100]]);
  // A few exits lie just off the drawing: the whole-map view takes the pins in too.
  const whole = L.latLngBounds(bounds.getSouthWest(), bounds.getNorthEast());
  for (const pin of detail.pins) whole.extend(latLng(pin));
  const low = projection.minZoom ?? 0;
  const high = projection.maxZoom ?? 5;

  const map = L.map(element, {
    crs: crsFor(rotation, projection.transform),
    attributionControl: false,
    zoomControl: false,
    minZoom: low - 2,
    maxZoom: high + 1,
    zoomSnap: 0, // the whole map as large as the space allows
    zoomDelta: 0.5,
    wheelPxPerZoomLevel: 90,
    maxBounds: whole.pad(0.6),
    maxBoundsViscosity: 0.8,
  });
  map.createPane('drawing').style.zIndex = '210';
  map.createPane('floor').style.zIndex = '220';
  map.createPane('places').style.zIndex = '450'; // over outlines, under the pins
  L.control.zoom({ position: 'topleft' }).addTo(map);
  // What is framed, a whole pin at its edge included, stays inside the map and clear of the
  // panels that lie over it.
  const framing = extra => {
    const { right, bottom } = hidden();
    return { animate: false, paddingTopLeft: [16, 16], paddingBottomRight: [right + 16, bottom + 24], ...extra };
  };
  map.fitBounds(whole, framing());

  const outlines = L.layerGroup().addTo(map);
  const pinLayer = L.layerGroup().addTo(map);
  const markers = new Map(); // pin id -> { pin, marker }
  let stop = null; // the one pin Tab goes to; the arrow keys lead from it to the others
  const placeLayer = L.layerGroup().addTo(map);
  let places = []; // { label, text }, the most important first
  let selection = { quest: null, pinIds: new Set() };
  let floorId = 'all';
  let base = null;
  let floorLayer = null;
  let drawing = null;
  let drawingBounds = null;
  let you = null;
  let destroyed = false;

  function tiles(template, pane, onBroken) {
    const url = safeTileTemplate(template);
    if (!url) return null;
    const layer = L.tileLayer(url, {
      pane,
      tileSize: projection.tileSize ?? 256,
      minNativeZoom: low,
      maxNativeZoom: high,
      minZoom: low - 2,
      maxZoom: high + 1,
      bounds,
      noWrap: true,
      keepBuffer: 4,
    });
    if (onBroken) {
      let loaded = 0;
      let failed = 0;
      layer.on('tileload', () => { loaded += 1; });
      layer.on('tileerror', () => { failed += 1; });
      layer.on('load', () => { if (!loaded && failed) onBroken(); });
    }
    return layer;
  }

  function broken() {
    if (destroyed) return;
    element.classList.add('no-drawing');
    onDrawing('failed');
  }

  async function draw() {
    if (projection.kind === 'none') {
      element.classList.add('no-drawing');
      onDrawing('none');
      return;
    }
    onDrawing('loading');
    try {
      if (projection.kind === 'svg') {
        const url = safeImageUrl(projection.url);
        if (!url) throw new Error('Not an address the app uses.');
        drawing = await loadDrawing(url);
        if (destroyed) return;
        drawingBounds = L.latLngBounds(svgWorldCorners(projection, drawing.width, drawing.height).map(latLng));
        const others = detail.floors.slice(1).map(floor => floor.svgLayer).filter(Boolean);
        const ground = detail.floors[0]?.svgLayer ?? null;
        base = L.imageOverlay(drawing.ground(ground, others), drawingBounds, { pane: 'drawing', interactive: false });
        base.on('error', broken);
        base.on('load', () => { if (!destroyed) onDrawing('ready'); });
      } else {
        base = tiles(projection.url, 'drawing', broken);
        if (!base) throw new Error('Not an address the app uses.');
        base.on('tileload', () => { if (!destroyed) onDrawing('ready'); });
      }
      base.addTo(map);
      applyFloor();
    } catch {
      broken();
    }
  }

  /** Dims the ground view and lays the chosen floor over it. False when there is no drawing of it. */
  function applyFloor() {
    floorLayer?.remove();
    floorLayer = null;
    const floor = detail.floors.find(f => f.id === floorId);
    const other = floor && floor !== detail.floors[0];
    base?.setOpacity(other ? 0.3 : 1);
    if (!other) return true;
    if (projection.kind === 'svg' && floor.svgLayer && drawing) {
      const url = drawing.floor(floor.svgLayer);
      if (url) floorLayer = L.imageOverlay(url, drawingBounds, { pane: 'floor', interactive: false });
    }
    floorLayer ??= floor.tileUrl ? tiles(floor.tileUrl, 'floor') : null;
    floorLayer?.addTo(map);
    return Boolean(floorLayer);
  }

  // A name without heights belongs to every floor; where only one end is missing, it is open.
  function placeOnFloor({ x, z, top, bottom }) {
    if (floorId === 'all' || ((top ?? null) === null && (bottom ?? null) === null)) return true;
    return isShownOn(detail.floors, floorId, { x, z, top: top ?? 1e9, bottom: bottom ?? -1e9 });
  }

  function decorate() {
    outlines.clearLayers();
    for (const { label, text } of places) text.hidden = !placeOnFloor(label);
    for (const { pin, marker } of markers.values()) {
      const node = marker.getElement();
      if (!node) continue;
      const onFloor = floorId === 'all' || isShownOn(detail.floors, floorId, pin);
      const selected = selection.pinIds.has(pin.id);
      const related = !selected && Boolean(selection.quest) && pin.questId === selection.quest;
      node.classList.toggle('off-floor', !onFloor);
      node.classList.toggle('selected', selected);
      node.classList.toggle('related', related);
      node.classList.toggle('muted', Boolean(selection.quest) && !selected && !related);
      // Quest places lie over exits where the two still touch.
      marker.setZIndexOffset((selected ? 2000 : related ? 1000 : onFloor ? 0 : -1000) + (ORDER.length - rank(pin)) * 40);
      if ((selected || related) && pin.outline?.length > 2) {
        L.polygon(pin.outline.map(latLng), { color: COLOURS[pin.kind], weight: 2, fillOpacity: 0.18, interactive: false }).addTo(outlines);
      }
    }
  }

  // Pins that would cover each other (a PMC and a scav exit of one name, two objectives in one
  // room) step aside towards the middle of the map, the most important staying where it is.
  function spread() {
    const taken = [];
    const free = (x, y) => !taken.some(p => Math.abs(p.x - x) < 20 && Math.abs(p.y - y) < 20);
    const middle = map.project(whole.getCenter(), map.getZoom());
    for (const { pin, marker } of [...markers.values()].sort((a, b) => rank(a.pin) - rank(b.pin))) {
      const face = marker.getElement()?.firstElementChild;
      if (!face) continue;
      const at = map.project(marker.getLatLng(), map.getZoom());
      const sx = at.x > middle.x ? -STEP : STEP;
      const sy = at.y > middle.y ? -STEP : STEP;
      const [nx, ny] = NUDGES.find(([dx, dy]) => free(at.x + dx * sx, at.y + dy * sy)) ?? [0, 0];
      taken.push({ x: at.x + nx * sx, y: at.y + ny * sy });
      face.style.setProperty('translate', `${nx * sx}px ${ny * sy}px`);
    }
  }
  map.on('zoomend', spread);

  // Names must stay readable: one that would cover another name, a pin or a panel moves a little, or
  // waits until you zoom in. Extract names go first (the pin's tooltip and popup name them too).
  let namesFrame = 0;
  function placeNames() {
    if (destroyed || !element.offsetWidth) return; // nothing can be measured behind another screen
    const named = [...markers.values()]
      .filter(({ marker }) => marker.getTooltip()?.getElement() && marker.getElement())
      .sort((a, b) => nameRank(a.pin) - nameRank(b.pin));
    // Put every name back first, so that all of them are measured in one layout.
    const tips = named.map(({ marker }) => marker.getTooltip().getElement());
    for (const tip of tips) Object.assign(tip.style, { translate: 'none', visibility: '' });
    for (const { label, text } of places) {
      text.textContent = label.text;
      Object.assign(text.style, { translate: '', visibility: '' });
    }
    const view = element.getBoundingClientRect();
    // A hidden exit name is still on its pin's card; a hidden place name is nowhere. So while PMC exits are
    // shown too, the names of Scav-only exits wait for the places.
    const pmcShown = named.some(({ pin }) => pin.faction === 'pmc');
    const sizes = named.map(({ marker, pin: exit }, i) => ({
      late: pmcShown && exit.faction === 'scav',
      tip: tips[i],
      own: tips[i].getBoundingClientRect(),
      pin: marker.getElement().firstElementChild.getBoundingClientRect(),
    }));
    const taken = [
      ...[...markers.values()].map(({ marker }) => marker.getElement()?.firstElementChild),
      you?.getElement()?.firstElementChild,
      element.querySelector('.leaflet-control-zoom'),
    ].filter(Boolean).map(node => node.getBoundingClientRect()).concat(panels());
    const inView = (x, y, w, h) => x >= view.left && y >= view.top && x + w <= view.right && y + h <= view.bottom;
    const covers = (x, y, w, h) => taken.some(r => x < r.right && x + w > r.left && y < r.bottom && y + h > r.top);
    const take = (x, y, w, h) => taken.push({ left: x - GAP, top: y - GAP, right: x + w + GAP, bottom: y + h + GAP });
    const placeExit = ({ tip, own, pin }) => {
      const { width: w, height: h } = own;
      const onScreen = inView(pin.x, pin.y, pin.width, pin.height);
      const spot = NAME_SPOTS.map(at => at(pin, w, h)).find(([x, y]) => (!onScreen || inView(x, y, w, h)) && !covers(x, y, w, h));
      if (!spot) {
        tip.style.visibility = 'hidden';
        return;
      }
      // Leaflet's own margin and transform stay; this moves the box from where they put it.
      tip.style.translate = `${Math.round(spot[0] - own.x)}px ${Math.round(spot[1] - own.y)}px`;
      take(spot[0], spot[1], w, h);
    };
    sizes.filter(s => !s.late).forEach(placeExit);
    // Place names get what room is left, the biggest first: on one line, or on two where only that fits.
    const onFloor = places.filter(({ text }) => !text.hidden);
    const measure = () => onFloor.map(({ text }) => text.getBoundingClientRect());
    const oneLine = measure();
    for (const { text, lines } of onFloor) if (lines) text.textContent = lines;
    const twoLines = measure();
    onFloor.forEach(({ label, text, lines }, i) => {
      const lineHeight = oneLine[i].height;
      const spotFor = ({ left, top, width: w, height: h }) => {
        const onScreen = inView(left + w / 2, top + h / 2, 0, 0); // then the whole name stays on it
        const spot = PLACE_NUDGES.map(([fx, fy]) => [fx * (w / 2 + GAP), fy * (lineHeight + GAP)])
          .find(([dx, dy]) => (!onScreen || inView(left + dx, top + dy, w, h))
            && !covers(left + dx - 2, top + dy, w + 4, h)); // a little room beside pin outlines
        return spot ? { dx: spot[0], dy: spot[1], x: left + spot[0], y: top + spot[1], w, h } : null;
      };
      const whole = spotFor(oneLine[i]);
      const broken = !whole && lines ? spotFor(twoLines[i]) : null;
      const spot = whole ?? broken;
      text.textContent = broken ? lines : label.text;
      if (!spot) {
        text.style.visibility = 'hidden';
        return;
      }
      if (spot.dx || spot.dy) text.style.translate = `calc(-50% + ${spot.dx}px) calc(-50% + ${spot.dy}px)`;
      take(spot.x, spot.y, spot.w, spot.h);
    });
    sizes.filter(s => s.late).forEach(placeExit);
  }
  // Once per frame, after the map and the panels around it have settled.
  const queueNames = () => {
    cancelAnimationFrame(namesFrame);
    namesFrame = requestAnimationFrame(placeNames);
  };
  map.on('moveend zoomend', queueNames);
  map.on('movestart zoomstart popupopen', () => hover?.close()); // the pin moves, or says more itself
  document.fonts?.ready.then(() => { if (!destroyed) queueNames(); });

  let handingBack = false;
  // By keyboard: a pin opened from the pin itself hands the focus to its popup, and Escape
  // closes the popup and gives the focus back. Leaflet on its own does neither from a pin.
  map.on('popupopen', ({ popup }) => {
    const pin = popup._source?.getElement();
    if (!pin || document.activeElement !== pin) return;
    const content = popup.getElement();
    (content.querySelector('.leaflet-popup-content button') ?? content.querySelector('.leaflet-popup-close-button'))?.focus();
  });
  element.addEventListener('keydown', event => {
    if (event.key !== 'Escape') return;
    const open = [...markers.values()].find(entry => entry.marker.isPopupOpen());
    if (!open) return;
    event.stopPropagation();
    event.preventDefault();
    map.closePopup();
    handingBack = true; // the keyboard has not moved to the pin anew: no popup of its own
    open.marker.getElement()?.focus();
    handingBack = false;
  });

  const pinPoints = () => [...markers.values()]
    .map(({ pin, marker }) => ({ id: pin.id, ...map.latLngToContainerPoint(marker.getLatLng()) }));
  function rove() {
    for (const [id, { marker }] of markers) {
      const node = marker.getElement();
      if (node) node.tabIndex = id === stop ? 0 : -1;
    }
  }
  // The stop stays where the keyboard was; without one, the most important selected pin takes it.
  function keepStop() {
    const selected = [...markers.values()].filter(({ pin }) => selection.pinIds.has(pin.id))
      .toSorted((a, b) => rank(a.pin) - rank(b.pin));
    if (selected.length && !selection.pinIds.has(stop)) stop = selected[0].pin.id;
    else if (!markers.has(stop)) stop = pinAfter(pinPoints(), null, 'Home');
    rove();
  }
  element.addEventListener('keydown', event => {
    if (!PIN_KEYS.includes(event.key) || event.altKey || event.ctrlKey || event.metaKey) return;
    const from = [...markers.values()].find(entry => entry.marker.getElement() === event.target);
    if (!from) return; // on the map itself, and in a popup, the keys keep their own meaning
    event.preventDefault();
    event.stopPropagation();
    const to = pinAfter(pinPoints(), from.pin.id, event.key);
    if (to === from.pin.id) return;
    map.closePopup();
    markers.get(to).marker.getElement()?.focus(); // Leaflet brings a focused pin into view
  });

  draw();

  return {
    /** `names` writes the exits' names; `said` is what to write under other pins, by id. */
    setPins(pins, { shown, names, said = new Map() }) {
      const open = [...markers.values()].find(entry => entry.marker.isPopupOpen())?.pin.id;
      hover?.close();
      pinLayer.clearLayers();
      markers.clear();
      const labelled = []; // one label for a PMC and a scav exit of one name and place
      const visible = pins.filter(shown);
      for (const pin of visible) {
        const face = pinFace(pin);
        const about = [pin.title, pin.subtitle].filter(Boolean).join(': ');
        const marker = L.marker(latLng(pin), {
          icon: L.divIcon({ html: face, className: 'pin-holder', iconSize: [28, 28] }),
          riseOnHover: true,
        });
        // No title: the browser's own tooltip would lie over the popup that opens on resting.
        face.addEventListener('pointerenter', () => { if (!marker.isPopupOpen()) hover?.enter(pin, face); });
        face.addEventListener('pointerleave', () => hover?.leave());
        marker.on('click', () => hover?.close());
        marker.bindPopup(() => popupFor(pin), { maxWidth: 340, minWidth: 230, autoPanPadding: [30, 30] });
        if (names && (pin.kind === 'extract' || pin.kind === 'transit') && !labelled.some(p => p.title === pin.title && near(p, pin))) {
          labelled.push(pin);
          marker.bindTooltip(h('span', null, exitName(pin, pins, visible)), { permanent: true, direction: 'bottom', offset: [0, 14], className: 'pin-label' });
        }
        if (said.has(pin.id)) marker.bindTooltip(h('span', null, said.get(pin.id)), { permanent: true, direction: 'bottom', offset: [0, 14], className: 'pin-label' });
        marker.addTo(pinLayer);
        markers.set(pin.id, { pin, marker });
        const node = marker.getElement();
        node.setAttribute('aria-label', about);
        node.addEventListener('focus', () => {
          stop = pin.id;
          rove();
          if (!handingBack && node.matches(':focus-visible') && !marker.isPopupOpen()) hover?.focus(pin, face);
        });
        node.addEventListener('blur', () => hover?.close());
      }
      spread();
      decorate();
      queueNames();
      keepStop();
      if (open) markers.get(open)?.marker.openPopup();
    },
    /** The place names to write; none when they are switched off. */
    setLabels(labels) {
      placeLayer.clearLayers();
      places = labels.toSorted((a, b) => (b.size ?? 100) - (a.size ?? 100)).map(label => {
        const style = { '--size': (label.size ?? 100) / 100, rotate: `${label.rotation ?? 0}deg` };
        const text = h('span', { class: 'place-name', style }, label.text);
        // a name written along a street stays on one line
        const lines = Math.abs(Math.sin(((label.rotation ?? 0) * Math.PI) / 180)) < 0.5 ? onTwoLines(label.text) : null;
        L.marker(latLng(label), {
          pane: 'places',
          icon: L.divIcon({ html: text, className: 'place-holder', iconSize: [0, 0] }),
          interactive: false,
          keyboard: false,
        }).addTo(placeLayer);
        return { label, text, lines };
      });
      decorate();
      queueNames();
    },
    /** The panels over the map have changed. */
    relayout: queueNames,
    select(next) {
      selection = next;
      decorate();
      keepStop();
    },
    /** Returns false when the floor has no drawing of its own. */
    setFloor(id) {
      floorId = id;
      const drawn = applyFloor();
      decorate();
      queueNames();
      return drawn;
    },
    /** Brings the pins into view and opens the most important of them. */
    focus(pinIds, { open = true } = {}) {
      const targets = [...markers.values()].filter(entry => pinIds.has(entry.pin.id));
      if (!targets.length) return false;
      const points = targets.map(entry => entry.marker.getLatLng());
      map.closePopup();
      if (points.length === 1) map.setView(points[0], Math.max(map.getZoom(), low + 1.5), { animate: false });
      else map.fitBounds(L.latLngBounds(points).pad(0.3), framing({ maxZoom: low + 2.5 }));
      if (open) targets.toSorted((a, b) => rank(a.pin) - rank(b.pin))[0].marker.openPopup();
      return true;
    },
    setPosition(position, { follow = false } = {}) {
      if (!position) {
        you?.remove();
        you = null;
        return;
      }
      if (!you) {
        const arrow = h('span', { class: 'you-arrow' }, icon('position'));
        you = L.marker(latLng(position), {
          icon: L.divIcon({ html: arrow, className: 'you-holder', iconSize: [36, 36] }),
          title: 'Where your last screenshot was taken',
          alt: 'You are here',
          zIndexOffset: 2000,
          keyboard: false,
        }).addTo(map);
      } else you.setLatLng(latLng(position));
      you.getElement().firstElementChild.style.transform = `rotate(${screenHeading(position.yaw, rotation)}deg)`;
      queueNames();
      if (!follow) return;
      // Move only when you get near an edge, so a view of the whole map stays put.
      const { x, y } = map.getSize();
      const { right, bottom } = hidden();
      map.panInside(latLng(position), { paddingTopLeft: [x * 0.2, y * 0.2], paddingBottomRight: [x * 0.2 + right, y * 0.2 + bottom] });
    },
    fit() {
      map.closePopup();
      map.fitBounds(whole, framing());
    },
    /** The map is showing again or has changed size. */
    invalidate() {
      map.invalidateSize({ animate: false });
      // Leaflet centred any name made while the map was hidden as if it had no width.
      for (const { marker } of markers.values()) marker.getTooltip()?.update();
      queueNames();
    },
    destroy() {
      destroyed = true;
      hover?.close();
      cancelAnimationFrame(namesFrame);
      map.remove();
    },
    leaflet: map,
  };
}
