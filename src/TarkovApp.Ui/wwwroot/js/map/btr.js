// The BTR's stops, seen from where your last screenshot was taken. Where the BTR itself is, no file of
// the game says: what can be told is which of its stops are near you, and which way.

const WAYS = ['ahead', 'ahead to the right', 'to your right', 'behind to the right', 'behind you', 'behind to the left', 'to your left', 'ahead to the left'];

/** Which way a place lies from where you looked. Yaw is measured from +z towards +x, as a clock turns. */
export function wayTo({ x, z, yaw }, place) {
  const bearing = (Math.atan2(place.x - x, place.z - z) * 180) / Math.PI;
  return WAYS[Math.round(((((bearing - yaw) % 360) + 360) % 360) / 45) % WAYS.length];
}

/** Metres along the ground, as precise as is of use. */
export function metresTo(position, place) {
  const metres = Math.hypot(place.x - position.x, place.z - position.z);
  return metres < 15 ? Math.round(metres) : Math.round(metres / 10) * 10;
}

/** "140 m, ahead to the left"; at the stop itself there is no way to go. */
export function fromYou(position, place) {
  const metres = metresTo(position, place);
  return metres < 15 ? 'you are at it' : `${metres} m, ${wayTo(position, place)}`;
}

/** The stops nearest to you, as [{ pin, metres }]; none without a position. */
export function nearStops(position, pins, count = 2) {
  if (!position) return [];
  return pins.filter(pin => pin.kind === 'btr')
    .map(pin => ({ pin, metres: metresTo(position, pin) }))
    .sort((a, b) => Math.hypot(a.pin.x - position.x, a.pin.z - position.z) - Math.hypot(b.pin.x - position.x, b.pin.z - position.z))
    .slice(0, count);
}
