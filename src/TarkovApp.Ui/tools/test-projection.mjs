// Checks wwwroot/js/projection.js against the known points
// section 3. Run: node src/TarkovApp.Ui/tools/test-projection.mjs
import assert from 'node:assert/strict';
import {
  rotate, unrotate, tilePixel, svgPoint, svgWorldCorners, screenHeading, floorsOf, isShownOn,
} from '../wwwroot/js/projection.js';

const near = (actual, expected, tolerance, what) =>
  assert.ok(Math.abs(actual - expected) <= tolerance, `${what}: ${actual} is not ${expected} +- ${tolerance}`);

let checks = 0;
const check = (name, fn) => {
  fn();
  checks += 1;
  console.log(`ok  ${name}`);
};

// Configs copied from tarkov-dev's maps.json (the ones the research checked).
const customs = {
  rotation: 180,
  bounds: [[705.64, -305.53], [-365.64, 235.54]],
  svgBounds: [[698, -307], [-372, 237]],
};
const factory = {
  rotation: 90,
  bounds: [[85.54, -83.54], [-71.54, 73.54]],
  svgBounds: [[77, -64.5], [-65.5, 67.4]],
};
const lab = { rotation: 270, transform: [0.575, 281.2, 0.575, 193.7] };

check('Customs "Dorms V-Ex" on the drawing (rotation 180)', () => {
  const p = svgPoint(181.1, 213.3, customs, 1062.4827, 535.17401);
  near(p.svgX, 513.3, 0.15, 'svgX');
  near(p.svgY, 514.1, 0.15, 'svgY');
});

check('Factory "Gate 0" on the drawing (rotation 90)', () => {
  const p = svgPoint(-63.7, 55.9, factory, 130.81831, 141.23242);
  near(p.svgX, 11.4, 0.15, 'svgX');
  near(p.svgY, 139.5, 0.15, 'svgY');
});

check('The Lab "Parking Gate" on tiles at zoom 1 (rotation 270)', () => {
  const p = tilePixel(-231.46, -457.77, lab.rotation, lab.transform, 1);
  near(p.px, 36, 0.5, 'px');
  near(p.py, 121, 0.5, 'py');
});

check('unrotate() undoes rotate()', () => {
  for (const degrees of [0, 90, 180, 270, 195.2]) {
    const r = rotate(12.5, -40, degrees);
    const back = unrotate(r.rx, r.ry, degrees);
    near(back.x, 12.5, 1e-9, 'x');
    near(back.z, -40, 1e-9, 'z');
  }
});

check('the fitted drawing corners map onto the viewBox corners', () => {
  for (const [config, w, h] of [[customs, 1062.4827, 535.17401], [factory, 130.81831, 141.23242]]) {
    const [topLeft, bottomRight] = svgWorldCorners(config, w, h);
    const a = svgPoint(topLeft.x, topLeft.z, config, w, h);
    const b = svgPoint(bottomRight.x, bottomRight.z, config, w, h);
    near(a.svgX, 0, 1e-6, 'left');
    near(a.svgY, 0, 1e-6, 'top');
    near(b.svgX, w, 1e-6, 'right');
    near(b.svgY, h, 1e-6, 'bottom');
  }
});

check('the heading matches the projection of a step forward', () => {
  for (const rotation of [0, 90, 180, 270]) {
    for (const yaw of [0, 30, 90, 135, 200, 345]) {
      // One step forward in the world: +z at yaw 0, turning towards +x.
      const forwardX = Math.sin((yaw * Math.PI) / 180);
      const forwardZ = Math.cos((yaw * Math.PI) / 180);
      const transform = [1, 0, 1, 0];
      const from = tilePixel(10, 20, rotation, transform, 0);
      const to = tilePixel(10 + forwardX, 20 + forwardZ, rotation, transform, 0);
      // Clockwise from screen-up, with screen y pointing down.
      const angle = (Math.atan2(to.px - from.px, -(to.py - from.py)) * 180) / Math.PI;
      const expected = screenHeading(yaw, rotation);
      near(((angle - expected + 540) % 360) - 180, 0, 1e-6, `rotation ${rotation}, yaw ${yaw}`);
    }
  }
});

check('floors: rectangles (corners in any order), heights and the ground floor', () => {
  const floors = [
    { id: 'ground', extents: [{ height: [-1000, 1000] }] },
    { id: 'second', extents: [{ height: [2.7, 6.5], bounds: [[[243, 190], [165, 125], 'dorms']] }] },
    { id: 'under', extents: [{ height: [-1000, 0.5], bounds: [[[635, -137], [620, -125], 'zb']] }] },
  ];
  assert.deepEqual(floorsOf({ x: 200, y: 3, z: 150 }, floors), ['second']);
  assert.deepEqual(floorsOf({ x: 200, y: 1, z: 150 }, floors), ['ground']);
  assert.deepEqual(floorsOf({ x: 0, y: 3, z: 0 }, floors), ['ground']);
  assert.deepEqual(floorsOf({ x: 630, y: -3, z: -130 }, floors), ['under']);
  assert.deepEqual(floorsOf({ x: 200, y: 1, z: 150, top: 3, bottom: 1 }, floors), ['second']);
  assert.deepEqual(floorsOf({ x: 200, y: null, z: 150 }, floors), ['ground']);
});

// The same cases MapFloors in TarkovApp.Data is meant to give.
check('a floor view hides what is wholly inside another floor\'s rooms', () => {
  const floors = [
    { id: 'base', extents: [{ height: [-1000, 1000] }] },
    { id: 'second', extents: [{ height: [2.7, 6.5], bounds: [[[243, 190], [165, 125], 'dorms']] }] },
    { id: 'third', extents: [{ height: [5.7, 1000], bounds: [[[243, 190], [165, 125], 'dorms']] }] },
  ];
  const inSecond = { x: 200, y: 3, z: 150 };
  assert.equal(isShownOn(floors, 'base', inSecond), false);
  assert.equal(isShownOn(floors, 'second', inSecond), true);
  assert.equal(isShownOn(floors, 'third', inSecond), false);
  assert.equal(isShownOn(floors, 'base', { x: 0, y: 3, z: 0 }), true);
  assert.equal(isShownOn(floors, 'second', { x: 0, y: 3, z: 0 }), false);
});

console.log(`${checks} checks passed`);
