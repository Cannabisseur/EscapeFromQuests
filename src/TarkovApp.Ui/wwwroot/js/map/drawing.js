// The SVG drawing of a map, cut into one picture for the ground view and one per floor. Each is
// shown as an image, so nothing inside it can run or load anything; it is stripped first anyway.

const cache = new Map(); // address -> Promise of the parsed drawing

export function loadDrawing(url) {
  if (!cache.has(url)) {
    cache.set(url, read(url).catch(error => {
      cache.delete(url);
      throw error;
    }));
  }
  return cache.get(url);
}

function strip(root) {
  for (const element of [root, ...root.getElementsByTagName('*')]) {
    if (element.localName === 'script' || element.localName === 'foreignObject') {
      element.remove();
      continue;
    }
    for (const attribute of [...element.attributes]) {
      const outside = attribute.localName === 'href' && !/^(#|data:image\/)/i.test(attribute.value.trim());
      if (outside || attribute.name.toLowerCase().startsWith('on')) element.removeAttributeNode(attribute);
    }
  }
}

// A floor is a top-level group; groups marked data-keep-with-group belong to the group they name
// (the same rule as tarkov-dev and tools\MapCheck).
const belongsTo = (group, name) => group.getAttribute('id') === name || group.getAttribute('data-keep-with-group') === name;

/** A copy with only the floor groups that pass; null when none is left. */
function keeping(root, wanted) {
  const copy = root.cloneNode(true);
  let kept = 0;
  for (const group of [...copy.children]) {
    if (group.localName !== 'g' || !group.hasAttribute('id')) continue;
    if (wanted(group)) kept += 1;
    else group.remove();
  }
  return kept ? copy : null;
}

async function read(url) {
  const response = await fetch(url, { credentials: 'omit', referrerPolicy: 'no-referrer' });
  if (!response.ok) throw new Error(`The drawing server answered ${response.status}.`);
  const document_ = new DOMParser().parseFromString(await response.text(), 'image/svg+xml');
  const root = document_.documentElement;
  if (root.localName !== 'svg' || document_.getElementsByTagName('parsererror').length) {
    throw new Error('The drawing is not a readable SVG.');
  }
  strip(root);
  const box = (root.getAttribute('viewBox') ?? '').trim().split(/[\s,]+/).map(Number);
  if (box.length !== 4 || !(box[2] > 0) || !(box[3] > 0)) throw new Error('The drawing has no size.');
  const [, , width, height] = box;
  root.setAttribute('width', String(width)); // without these an image of it would be 300 wide
  root.setAttribute('height', String(height));

  const made = new Map();
  const picture = (key, build) => {
    if (!made.has(key)) {
      const node = build();
      made.set(key, node
        ? URL.createObjectURL(new Blob([new XMLSerializer().serializeToString(node)], { type: 'image/svg+xml' }))
        : null);
    }
    return made.get(key);
  };
  return {
    width,
    height,
    /** The ground view. Without a named ground group: everything but the other floors. */
    ground: (name, others) => picture(`ground:${name}:${others.join()}`, () => (name && keeping(root, group => belongsTo(group, name)))
      || keeping(root, group => !others.some(other => belongsTo(group, other)))
      || root),
    /** One floor's own groups, or null if the drawing has none for it. */
    floor: name => picture(`floor:${name}`, () => keeping(root, group => belongsTo(group, name))),
  };
}
