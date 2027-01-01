// The keyboard on the map's pins: only one of them is a Tab stop, and from it the arrow keys lead to
// the others. Left and Right go through the pins across the screen, Up and Down from top to bottom,
// so either pair reaches every pin; Home and End go to the ends.

export const PIN_KEYS = ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home', 'End'];

const across = (a, b) => a.x - b.x || a.y - b.y || String(a.id).localeCompare(String(b.id));
const down = (a, b) => a.y - b.y || a.x - b.x || String(a.id).localeCompare(String(b.id));

/** The id of the pin a key leads to, from pins given as { id, x, y }. Null when there are none. */
export function pinAfter(points, from, key) {
  const order = [...points].sort(key === 'ArrowUp' || key === 'ArrowDown' ? down : across);
  if (!order.length) return null;
  if (key === 'Home') return order[0].id;
  if (key === 'End') return order.at(-1).id;
  const at = order.findIndex(point => point.id === from);
  const step = key === 'ArrowLeft' || key === 'ArrowUp' ? -1 : 1;
  return order[Math.min(order.length - 1, Math.max(0, at + step))].id;
}
