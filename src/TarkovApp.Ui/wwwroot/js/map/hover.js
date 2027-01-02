// The small popup of a pin the pointer rests on, or that has the keyboard focus. It sits beside the
// pin, never over it, and stays while the pointer is on the pin or on the popup itself.
import { fill, h } from '../dom.js';

const DELAY = 500; // how long the pointer rests before it opens
const GRACE = 300; // time to reach the popup after leaving the pin
const SPACE = 8; // between the pin and the popup
const EDGE = 4;

const clamp = (value, low, high) => Math.max(low, Math.min(value, high));

/** `host` is the positioned element the popup stays inside; `content(pin)` gives what it says. */
export function createHoverCard(host, content) {
  let card = null;
  let shown = null; // { pin, anchor } of the open popup
  let openTimer = 0;
  let closeTimer = 0;

  // Takes the open popup down. A pin the pointer has moved on to keeps its wait for its own.
  function hide() {
    clearTimeout(closeTimer);
    card?.remove();
    card = null;
    shown = null;
    document.removeEventListener('keydown', onKey, true);
  }

  function close() {
    clearTimeout(openTimer);
    hide();
  }

  // One Escape closes one thing: the popup first.
  function onKey(event) {
    if (event.key !== 'Escape') return;
    if (!card.offsetParent) { // left behind on another screen: not this key's business
      close();
      return;
    }
    event.stopPropagation();
    event.preventDefault();
    close();
  }

  // Right of the pin, left, below or above it, whichever hides the fewest of the pins around it, so
  // that the pointer can still reach them; along the other direction it is kept inside.
  function place() {
    const box = host.getBoundingClientRect();
    const pin = shown.anchor.getBoundingClientRect();
    const { width, height } = card.getBoundingClientRect();
    const x = clamp(pin.left + pin.width / 2 - width / 2, box.left + EDGE, box.right - EDGE - width);
    const y = clamp(pin.top + pin.height / 2 - height / 2, box.top + EDGE, box.bottom - EDGE - height);
    // (a row of the list stands beside the map: then the near edge of the map is where the popup goes)
    const spots = [[Math.max(pin.right + SPACE, box.left + EDGE), y], [Math.min(pin.left - SPACE, box.right - EDGE) - width, y], [x, pin.bottom + SPACE], [x, pin.top - SPACE - height]];
    const fits = ([left, top]) => left >= box.left + EDGE && top >= box.top + EDGE
      && left + width <= box.right - EDGE && top + height <= box.bottom - EDGE;
    const middle = box => [box.left + box.width / 2, box.top + box.height / 2];
    const [cx, cy] = middle(pin);
    const near = [...host.querySelectorAll('.pin-holder > .pin')].filter(node => node !== shown.anchor)
      .map(node => node.getBoundingClientRect())
      .filter(other => Math.hypot(middle(other)[0] - cx, middle(other)[1] - cy) < 90);
    const hides = ([left, top]) => near.filter(o => o.left < left + width && o.right > left && o.top < top + height && o.bottom > top).length;
    const [left, top] = spots.filter(fits).sort((a, b) => hides(a) - hides(b))[0] ?? [clamp(spots[0][0], box.left + EDGE, box.right - EDGE - width), y];
    card.style.left = `${Math.round(left - box.left)}px`;
    card.style.top = `${Math.round(top - box.top)}px`;
  }

  function draw() {
    fill(card, content(shown.pin));
    place();
  }

  function open(pin, anchor) {
    close();
    if (!anchor.isConnected) return;
    shown = { pin, anchor };
    card = h('div', { class: 'hover-card', role: 'tooltip' });
    card.addEventListener('pointerenter', () => {
      clearTimeout(closeTimer);
      clearTimeout(openTimer); // a pin passed over on the way here
    });
    card.addEventListener('pointerleave', leave);
    host.append(card);
    document.addEventListener('keydown', onKey, true);
    draw();
  }

  function leave() {
    clearTimeout(openTimer);
    clearTimeout(closeTimer);
    if (card) closeTimer = setTimeout(hide, GRACE);
  }

  return {
    enter(pin, anchor) {
      clearTimeout(openTimer);
      if (shown?.anchor === anchor) clearTimeout(closeTimer);
      else openTimer = setTimeout(() => open(pin, anchor), DELAY);
    },
    leave,
    focus: open,
    close,
    /** Closes the popup of an element that is no longer there, such as a row of a list drawn again. */
    tidy: () => { if (shown && !shown.anchor.isConnected) close(); },
    /** What the popup says has changed. */
    redraw: () => { if (card) draw(); },
  };
}
