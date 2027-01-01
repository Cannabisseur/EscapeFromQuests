// Element building without innerHTML: every string that reaches the page becomes a text node or an
// attribute value, so names and texts from data can never turn into markup.

const SVG_NS = 'http://www.w3.org/2000/svg';
const IMAGE_HOSTS = new Set(['assets.tarkov.dev', 'maps.tarkov.dev']);
const WIKI_HOST = 'escapefromtarkov.fandom.com';

function append(parent, children) {
  for (const child of children) {
    if (child === null || child === undefined || child === false || child === true) continue;
    if (Array.isArray(child)) append(parent, child);
    else if (child instanceof Node) parent.append(child);
    else parent.append(document.createTextNode(String(child)));
  }
}

const PROPERTIES = new Set(['value', 'checked', 'disabled', 'hidden', 'selected', 'tabIndex']);

export function h(tag, props, ...children) {
  const element = document.createElement(tag);
  for (const [key, value] of Object.entries(props ?? {})) {
    if (value === null || value === undefined) continue;
    if (key.startsWith('aria-')) element.setAttribute(key, String(value)); // "true", never ""
    else if (key === 'class') element.className = value;
    else if (key === 'dataset') Object.assign(element.dataset, value);
    else if (key === 'style') {
      // Through the CSSOM: a style attribute would be refused by the Content-Security-Policy.
      for (const [name, v] of Object.entries(value)) element.style.setProperty(name, v);
    } else if (key.startsWith('on') && typeof value === 'function') element.addEventListener(key.slice(2), value);
    else if (PROPERTIES.has(key)) element[key] = value;
    else if (value !== false) element.setAttribute(key, value === true ? '' : String(value));
  }
  append(element, children);
  return element;
}

export function s(tag, attributes, ...children) {
  const element = document.createElementNS(SVG_NS, tag);
  for (const [key, value] of Object.entries(attributes ?? {})) {
    if (value === null || value === undefined || value === false) continue;
    element.setAttribute(key, String(value));
  }
  append(element, children);
  return element;
}

export function fill(element, ...children) {
  element.replaceChildren();
  append(element, children);
  return element;
}

/** The address if it is an https image on a host the data uses, otherwise null. */
export function safeImageUrl(url) {
  try {
    const parsed = new URL(url);
    return parsed.protocol === 'https:' && IMAGE_HOSTS.has(parsed.hostname) ? parsed.href : null;
  } catch {
    return null;
  }
}

/** The same check for a tile address with {z}, {x} and {y} in it, which parsing would encode. */
export function safeTileTemplate(url) {
  return typeof url === 'string' && safeImageUrl(url.replace(/\{[xyz]\}/g, '0')) ? url : null;
}

export function safeWikiUrl(url) {
  try {
    const parsed = new URL(url);
    return parsed.protocol === 'https:' && parsed.hostname === WIKI_HOST ? parsed.href : null;
  } catch {
    return null;
  }
}

/**
 * An image from the data. When the address is missing, refused or fails to load (offline, gone),
 * the fallback element is shown instead.
 */
export function image(url, { alt = '', className, fallback, eager = false } = {}) {
  const safe = safeImageUrl(url);
  const substitute = () => {
    const stand = fallback?.() ?? h('span', { class: 'img-missing' });
    if (className) stand.classList.add(...className.split(' '));
    if (alt) {
      stand.setAttribute('role', 'img');
      stand.setAttribute('aria-label', alt);
      stand.setAttribute('title', alt);
    }
    return stand;
  };
  if (!safe) return substitute();
  const img = h('img', { class: className, alt, title: alt || null, loading: eager ? 'eager' : 'lazy', decoding: 'async', draggable: 'false' });
  img.addEventListener('error', () => img.replaceWith(substitute()), { once: true });
  img.src = safe;
  return img;
}
