// World coordinates to map coordinates, as tarkov.dev does it
// (re-stated from tarkov-dev's map page). No DOM and no Leaflet here, so it can be tested with Node.
//
// World: x and z are the ground plane, y is height. A map config gives
//   rotation  coordinateRotation in degrees
//   transform [a, b, c, d] used by tiles
//   bounds / svgBounds  two [x, z] corners

/** Rotates a ground position: rx = x cos t - z sin t, ry = x sin t + z cos t. */
export function rotate(x, z, degrees) {
  const t = (degrees * Math.PI) / 180;
  const cos = Math.cos(t);
  const sin = Math.sin(t);
  return { rx: x * cos - z * sin, ry: x * sin + z * cos };
}

/** The inverse of rotate(). */
export function unrotate(rx, ry, degrees) {
  const t = (degrees * Math.PI) / 180;
  const cos = Math.cos(t);
  const sin = Math.sin(t);
  return { x: rx * cos + ry * sin, z: -rx * sin + ry * cos };
}

/** Pixel position on a tile map at zoom n: px = 2^n (a rx + b), py = 2^n (-c ry + d). */
export function tilePixel(x, z, rotation, transform, zoom) {
  const [a, b, c, d] = transform;
  const { rx, ry } = rotate(x, z, rotation);
  const scale = 2 ** zoom;
  return { px: scale * (a * rx + b), py: scale * (-c * ry + d) };
}

/** The tile that contains a world position. */
export function tileOf(x, z, rotation, transform, zoom, tileSize = 256) {
  const { px, py } = tilePixel(x, z, rotation, transform, zoom);
  return { tx: Math.floor(px / tileSize), ty: Math.floor(py / tileSize) };
}

/** Rotates both corners of a bounds pair and returns the spanned rectangle. */
export function rotatedExtent(bounds, rotation) {
  const p = rotate(bounds[0][0], bounds[0][1], rotation);
  const q = rotate(bounds[1][0], bounds[1][1], rotation);
  return {
    minRx: Math.min(p.rx, q.rx),
    maxRx: Math.max(p.rx, q.rx),
    minRy: Math.min(p.ry, q.ry),
    maxRy: Math.max(p.ry, q.ry),
  };
}

/**
 * Where an SVG drawing sits: stretched over the rectangle spanned by svgBounds (else bounds),
 * aspect kept, centred. Returns the scale and the empty margins in rotated world units.
 */
export function svgFit(config, viewBoxWidth, viewBoxHeight) {
  const ext = rotatedExtent(config.svgBounds ?? config.bounds, config.rotation);
  const width = ext.maxRx - ext.minRx;
  const height = ext.maxRy - ext.minRy;
  const s = Math.min(width / viewBoxWidth, height / viewBoxHeight);
  return {
    ...ext,
    s,
    marginX: (width - viewBoxWidth * s) / 2,
    marginY: (height - viewBoxHeight * s) / 2,
  };
}

/** A world position in the drawing's own viewBox units. */
export function svgPoint(x, z, config, viewBoxWidth, viewBoxHeight) {
  const fit = svgFit(config, viewBoxWidth, viewBoxHeight);
  const { rx, ry } = rotate(x, z, config.rotation);
  return {
    svgX: (rx - fit.minRx - fit.marginX) / fit.s,
    svgY: (fit.maxRy - ry - fit.marginY) / fit.s,
  };
}

/**
 * The world corners of the rectangle the viewBox actually covers (after "keep aspect, centre").
 * Using these as the overlay bounds means the browser never has to letterbox the image.
 */
export function svgWorldCorners(config, viewBoxWidth, viewBoxHeight) {
  const fit = svgFit(config, viewBoxWidth, viewBoxHeight);
  const left = fit.minRx + fit.marginX;
  const right = fit.maxRx - fit.marginX;
  const bottom = fit.minRy + fit.marginY;
  const top = fit.maxRy - fit.marginY;
  return [unrotate(left, top, config.rotation), unrotate(right, bottom, config.rotation)];
}

/**
 * Screen angle of a heading, in degrees clockwise from screen-up.
 * Yaw is measured from +z towards +x; the map turns the world by
 * +rotation counter-clockwise, which lowers a clockwise bearing by the same amount.
 */
export function screenHeading(yaw, rotation) {
  return (((yaw - (rotation ?? 0)) % 360) + 360) % 360;
}

function insideAny(point, boxes) {
  if (!boxes || boxes.length === 0) return true;
  return boxes.some(([[x1, z1], [x2, z2]]) =>
    point.x >= Math.min(x1, x2) && point.x <= Math.max(x1, x2)
    && point.z >= Math.min(z1, z2) && point.z <= Math.max(z1, z2));
}

/**
 * The floors a marker belongs to. floors[0] is the ground floor. A marker belongs to another
 * floor when top >= lo and bottom < hi (its y when it has no top or bottom) and, if the extent
 * lists rectangles, its (x, z) lies in one of them. Otherwise it is on the ground floor.
 */
export function floorsOf(point, floors) {
  if (!floors || floors.length === 0) return [];
  const top = point.top ?? point.y;
  const bottom = point.bottom ?? point.y;
  const hits = floors.slice(1).filter(floor => (floor.extents ?? []).some(extent =>
    extent.height
    && top !== null && top !== undefined
    && top >= extent.height[0] && bottom < extent.height[1]
    && insideAny(point, extent.bounds)));
  return hits.length > 0 ? hits.map(floor => floor.id) : [floors[0].id];
}

// The floor rule below is the one TarkovApp.Data's MapFloors uses, ported there from tarkov-dev's
// map page (MIT, Copyright (c) 2019 Oskar Risberg; notice in wwwroot/THIRD-PARTY.txt).
const extentAt = (floor, point) => {
  const top = point.top ?? point.y;
  const bottom = point.bottom ?? point.y;
  return (floor.extents ?? []).find(extent => extent.height
    && top >= extent.height[0] && bottom < extent.height[1] && insideAny(point, extent.bounds));
};

/** Whether a pin belongs in the view of one floor: on it, and not wholly inside another floor's rooms. */
export function isShownOn(floors, shownId, point) {
  const shown = floors.find(floor => floor.id === shownId);
  if (!shown) return true;
  const top = point.top ?? point.y;
  const bottom = point.bottom ?? point.y;
  for (const other of floors.slice(1)) {
    if (other.id === shownId) continue;
    const extent = extentAt(other, point);
    if (extent?.bounds && bottom >= extent.height[0] && top <= extent.height[1]) return false;
  }
  return Boolean(extentAt(shown, point));
}

/** The lowest and highest height named by a floor's extents, or null. */
export function floorHeights(floor) {
  let low = Infinity;
  let high = -Infinity;
  for (const extent of floor?.extents ?? []) {
    if (!extent.height) continue;
    low = Math.min(low, extent.height[0]);
    high = Math.max(high, extent.height[1]);
  }
  return low <= high ? [low, high] : null;
}
