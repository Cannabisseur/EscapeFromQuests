// Where you have been inside the app, for Back and Forward. A step is a place: a screen and the thing it shows.
// A change of a filter or of a search is not one. A screen's state is taken as you leave it and put back when you
// come again. The page itself keeps a single entry in the browser's history, so one press never goes back twice.

const LIMIT = 50;
const STEP = 30; // ms between two tries at the scroll and the keyboard
const HELD_FOR = 1500; // ms they are held while a screen draws itself again
const GIVEN_UP = 4000; // ms after which what cannot be reached is let be
const OWN_MOVES = ['wheel', 'pointerdown', 'keydown', 'touchstart']; // the player takes over
const ARROWS = { ArrowLeft: 'back', ArrowRight: 'forward' };
const KEYS = { BrowserBack: 'back', BrowserForward: 'forward' };
const SIDE_BUTTONS = { 3: 'back', 4: 'forward' };
const LINKS = '.history-bar, a[href^="#/"]'; // what only leads from place to place

// Input that only goes somewhere does not mean that the player has taken over what is on show.
const onlyGoing = event => event.key === 'Alt' || Boolean(KEYS[event.key] ?? SIDE_BUTTONS[event.button])
  || Boolean(event.altKey && ARROWS[event.key]) || Boolean(event.target?.closest?.(LINKS));

// The folded groups of a screen, told apart by their titles.
const groups = root => [...(root?.querySelectorAll('details') ?? [])];
const titleOf = group => group.querySelector('summary')?.textContent;

/**
 * `display(name)` puts that screen on show and returns it; `address(route)` writes the page's address;
 * `focused(screen)` names what has the keyboard; `keep(screen, entry)` puts scroll and keyboard back and
 * returns how to stop doing so. A screen gives show(route) and may give place(), isAt(route), snapshot(),
 * restore(state, route) and scrollers().
 */
export function createHistory({ display, address = () => {}, changed = () => {}, focused = () => null, keep = () => null, limit = LIMIT }) {
  let entries = [];
  let at = -1;
  let screen = null; // the one on show
  let name = null;
  let release = null; // ends the holding of scroll and keyboard

  const scrolls = () => Object.fromEntries(Object.entries(screen.scrollers?.() ?? {})
    .filter(([, element]) => element).map(([key, element]) => [key, element.scrollTop]));

  // What is on show, as it is now. A place still being put back is not all there yet, and keeps what it had.
  function take() {
    if (at < 0 || release?.holding?.()) return;
    entries[at] = {
      ...entries[at], label: screen.place?.(), state: screen.snapshot?.(), scrolls: scrolls(), focus: focused(screen),
      unfolded: groups(screen.el).filter(group => group.open).map(titleOf),
    };
  }

  function add(route) {
    entries = [...entries.slice(0, at + 1), { route }].slice(-limit);
    at = entries.length - 1;
  }

  function open(route) {
    release?.();
    release = null;
    address(route);
    screen = display(route.screen);
    name = route.screen;
  }

  function move(to) {
    if (to < 0 || to >= entries.length || to === at) return false;
    take();
    at = to;
    const entry = entries[at];
    open(entry.route);
    if (screen.restore) screen.restore(entry.state, entry.route);
    else screen.show(entry.route);
    release = keep(screen, entry);
    changed();
    return true;
  }

  return {
    /** Goes to a route. `replace` is for a move the player did not ask for. */
    go(route, { replace = false } = {}) {
      const there = route.screen === name && (screen.isAt?.(route) ?? true);
      if (at < 0) add(route);
      else if (replace || there) entries[at] = { ...entries[at], route };
      else {
        take();
        add(route);
      }
      open(route);
      screen.show(route);
      changed();
    },
    /** A screen calls this before it moves by itself to another thing, such as another quest. */
    leaving() {
      if (at < 0) return;
      take();
      release?.();
      release = null;
      add(entries[at].route);
      changed();
    },
    back: () => move(at - 1),
    forward: () => move(at + 1),
    jump: move,
    /** The screen on show says where it has got to by itself: the same step, another address. */
    moved(route) {
      if (at < 0) return;
      entries[at] = { ...entries[at], route };
      address(route);
    },
    /** Forgets all but where you are: the rest belongs to another mode's data. */
    clear() {
      if (at < 0) return;
      entries = [{ route: entries[at].route }];
      at = 0;
      changed();
    },
    before: () => entries[at - 1] ?? null,
    after: () => entries[at + 1] ?? null,
    /** Up to `count` places before the one Back leads to, the oldest first, with the number jump() wants. */
    earlier(count = 2) {
      const end = Math.max(0, at - 1);
      const start = Math.max(0, end - count);
      return entries.slice(start, end).map((entry, i) => ({ label: entry.label, index: start + i }));
    },
  };
}

/** A selector that finds again what has the keyboard inside `root`, or null. */
export function focusName(root) {
  const active = document.activeElement;
  if (!active || !root.contains(active)) return null;
  for (const key of ['focus', 'id', 'tab']) {
    if (active.dataset[key]) return `[data-${key}="${CSS.escape(active.dataset[key])}"]`;
  }
  return active.type === 'search' ? 'input[type="search"]' : null;
}

// Gives the keyboard back, unless it is somewhere already, such as on the Back button.
function refocus(root, selector) {
  const active = document.activeElement;
  if (active && active !== document.body && active.isConnected && !active.closest('[hidden]')) return true;
  const element = root.querySelector(selector);
  element?.focus({ preventScroll: true });
  return Boolean(element);
}

/**
 * Puts the unfolded groups, the scroll and the keyboard back, again and again while the screen draws itself,
 * until the player does something. Returns how to stop, with holding() true until then.
 */
export function keepPlace(screen, { scrolls = {}, focus = null, unfolded = [] }, {
  target = window, wait = setTimeout, now = () => Date.now(), focusOn = refocus,
} = {}) {
  const started = now();
  let over = false;
  const end = () => {
    over = true;
    for (const type of OWN_MOVES) target.removeEventListener(type, own, true);
  };
  const own = event => { if (!onlyGoing(event)) end(); };
  for (const type of OWN_MOVES) target.addEventListener(type, own, true);
  end.holding = () => !over;
  const step = () => {
    if (over) return;
    if (unfolded.length) {
      for (const group of groups(screen.el)) if (unfolded.includes(titleOf(group))) group.open = true;
    }
    const parts = screen.scrollers?.() ?? {};
    let there = true;
    for (const [key, top] of Object.entries(scrolls)) {
      const element = parts[key];
      if (element) element.scrollTop = top;
      if (!element || Math.abs(element.scrollTop - top) > 1) there = false;
    }
    if (focus && !focusOn(screen.el, focus)) there = false;
    const passed = now() - started;
    if (passed >= GIVEN_UP || (there && passed >= HELD_FOR)) end();
    else wait(step, STEP);
  };
  step();
  return end;
}

/** Alt+Left and Alt+Right, a keyboard's Back and Forward keys, and the two side buttons of a mouse. */
export function bindHistoryInput(target, history, { blocked = () => false } = {}) {
  const act = (event, way) => {
    event.preventDefault();
    event.stopImmediatePropagation(); // an arrow key here does not move a tab or a pin as well
    if (!event.repeat && !blocked()) history[way](); // a key held down is one step
  };
  target.addEventListener('keydown', event => {
    const alone = event.altKey && !event.ctrlKey && !event.metaKey && !event.shiftKey;
    const way = KEYS[event.key] ?? (alone ? ARROWS[event.key] : undefined);
    if (way) act(event, way);
  }, true);
  // the browser would act on the side buttons itself
  for (const type of ['mousedown', 'auxclick']) {
    target.addEventListener(type, event => { if (SIDE_BUTTONS[event.button]) event.preventDefault(); }, true);
  }
  target.addEventListener('mouseup', event => { if (SIDE_BUTTONS[event.button]) act(event, SIDE_BUTTONS[event.button]); }, true);
}
