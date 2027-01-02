// The pictures in the card of a pin: the player's own of the step or the nearest screenshot taken there, the
// place from above, and the items it takes. Pictures of guides are not ours to show; these are the player's
// own (they never leave the PC) and those of tarkov.dev.
import { h, safeImageUrl, safeTileTemplate } from '../dom.js';
import { safePictureUrl } from '../guide/pictures.js';
import { floorsOf, tilePixel } from '../projection.js';
import { itemIcon } from '../ui/items.js';

const NEAR = 30; // metres from which a screenshot still shows the place
const LEVEL = 6; // metres up or down
const SIDEWAYS = 50; // degrees the place may be off the middle of the screenshot
const ACROSS = 60; // metres the picture from above shows, more where the spot is an area
const WIDTH = 320; // pixels it is about wide on the screen
const RATIO = 1.6; // its width to its height

/** The own screenshot that shows a spot best: near it and looking its way, or taken right at it. */
export function shotOf(pin, shots) {
  return shots.map(shot => {
    const [dx, dz] = [pin.x - shot.x, pin.z - shot.z];
    const metres = Math.hypot(dx, dz);
    const off = Math.abs((((Math.atan2(dx, dz) * 180) / Math.PI - shot.yaw + 540) % 360) - 180);
    return { ...shot, metres, fits: metres <= NEAR && Math.abs((pin.y ?? shot.y) - shot.y) <= LEVEL && (metres < 4 || off <= SIDEWAYS) };
  }).filter(shot => shot.fits).sort((a, b) => a.metres - b.metres)[0] ?? null;
}

/**
 * The tiles of a picture from above around a spot, each { url, left, top, size } in parts of the picture's
 * width, and how many metres it is across. Null where the map has no such picture (drawings only).
 */
export function aboveOf(pin, detail) {
  const { rotation, transform, tileSize = 256, maxZoom } = detail.projection ?? {};
  const base = detail.floors[0];
  if (!transform || !safeTileTemplate(base?.tileUrl) || (pin.x ?? null) === null) return null;
  const reach = Math.max(0, ...(pin.outline ?? []).map(point => Math.hypot(point.x - pin.x, point.z - pin.z)));
  const across = Math.min(300, Math.max(ACROSS, Math.ceil(reach * 3.6 / 10) * 10));
  const unit = Math.abs(transform[0]);
  const zoom = Math.max(0, Math.min(maxZoom ?? 5, Math.ceil(Math.log2(WIDTH / across / unit))));
  const { px, py } = tilePixel(pin.x, pin.z, rotation, transform, zoom);
  const wide = across * unit * 2 ** zoom; // pixels of this zoom
  const high = wide / RATIO;
  const on = new Set(floorsOf(pin, detail.floors));
  const layers = [base, ...detail.floors.slice(1).filter(floor => on.has(floor.id) && safeTileTemplate(floor.tileUrl))];
  const tiles = [];
  for (const layer of layers) {
    for (let x = Math.floor((px - wide / 2) / tileSize); x <= (px + wide / 2) / tileSize; x += 1) {
      for (let y = Math.floor((py - high / 2) / tileSize); y <= (py + high / 2) / tileSize; y += 1) {
        if (x < 0 || y < 0 || x >= 2 ** zoom || y >= 2 ** zoom) continue;
        tiles.push({
          url: layer.tileUrl.replace('{z}', zoom).replace('{x}', x).replace('{y}', y),
          left: (x * tileSize - px) / wide + 0.5,
          top: (y * tileSize - py) / high + 0.5,
          size: tileSize / wide,
        });
      }
    }
  }
  return { across, tiles };
}

const percent = part => `${(part * 100).toFixed(2)}%`;
const figure = (content, caption) => h('figure', { class: 'card-picture' }, content, h('figcaption', null, caption));

function fromAbove(pin, detail) {
  const view = aboveOf(pin, detail);
  if (!view?.tiles.length) return null;
  let left = view.tiles.length;
  const box = h('div', { class: 'from-above' }, view.tiles.map(tile => {
    const img = h('img', { alt: '', draggable: 'false', style: { left: percent(tile.left), top: percent(tile.top), width: percent(tile.size + 0.002) } });
    img.addEventListener('error', () => { // no picture there, or offline
      img.remove();
      left -= 1;
      if (!left) shown.remove();
    }, { once: true });
    img.src = safeImageUrl(tile.url) ?? '';
    return img;
  }), h('span', { class: 'from-above-mark' }));
  const shown = figure(box, `From above, ${view.across} m across`);
  return shown;
}

function own(url, caption) {
  const img = h('img', { class: 'own-picture', alt: caption });
  const shown = figure(img, caption);
  img.addEventListener('error', () => shown.remove(), { once: true }); // deleted meanwhile
  img.src = url;
  return shown;
}

/** `pictures` are the ones the player put on this step, `shots` the screenshots of maps.shots, `items` what it takes. */
export function pinPictures(pin, detail, { pictures = [], shots = [], items = [] }) {
  const mine = pictures.find(p => safePictureUrl(p.url));
  const shot = mine || (pin.x ?? null) === null ? null : shotOf(pin, shots.filter(s => safePictureUrl(s.url)));
  const icons = items.filter(item => item.iconUrl).slice(0, 6);
  const shown = [
    mine ? own(mine.url, 'Your picture of this step') : null,
    shot ? own(shot.url, shot.metres < 4 ? 'Your screenshot, taken here' : `Your screenshot, from ${Math.round(shot.metres)} m away`) : null,
    fromAbove(pin, detail),
    icons.length ? h('div', { class: 'card-items' }, icons.map(item => itemIcon(item))) : null,
  ].filter(Boolean);
  return shown.length ? h('div', { class: 'card-pictures' }, shown) : null;
}
