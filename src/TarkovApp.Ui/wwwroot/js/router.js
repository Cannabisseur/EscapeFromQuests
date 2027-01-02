// Screens are addressed by the part after #, such as #/maps/customs?quest=…

export function parseHash(hash) {
  const [path, query = ''] = hash.replace(/^#\/?/, '').split('?');
  const [screen = '', arg = ''] = path.split('/');
  let decoded = arg;
  try {
    decoded = decodeURIComponent(arg);
  } catch {
    /* keep it as it is */
  }
  return { screen: screen || 'quests', arg: decoded, params: new URLSearchParams(query) };
}

export function href(screen, arg, params) {
  const query = params ? new URLSearchParams(Object.entries(params).filter(([, v]) => v)).toString() : '';
  return `#/${screen}${arg ? `/${encodeURIComponent(arg)}` : ''}${query ? `?${query}` : ''}`;
}

let keeper = null; // keeps where you have been (history.js), once the app is up

export const setKeeper = next => { keeper = next; };

/** Goes to a screen. `replace` is for a move the player did not ask for, which Back need not undo. */
export function go(screen, arg, params, options) {
  const target = href(screen, arg, params);
  if (keeper) keeper.go(parseHash(target), options);
  else window.location.hash = target;
}

/** A screen calls this before it moves by itself to another thing, so that Back returns here. */
export const leaving = () => keeper?.leaving();

/** A screen says which thing it shows now, for the page's address. */
export function moved(screen, arg) {
  const target = href(screen, arg);
  if (keeper) keeper.moved(parseHash(target));
  else window.history.replaceState(null, '', target);
}
