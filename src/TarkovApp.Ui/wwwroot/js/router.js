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

export function go(screen, arg, params) {
  const target = href(screen, arg, params);
  // The same address again (same link pressed twice) still has to act.
  if (window.location.hash === target) window.dispatchEvent(new HashChangeEvent('hashchange'));
  else window.location.hash = target;
}
