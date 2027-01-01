// The pictures of the player's own: which addresses may be shown, and the large view of one.
import { h } from '../dom.js';
import { icon } from '../icons.js';

const HOST = 'https://pictures.tarkov-companion.example/'; // served by the app, from this PC only

/** The address if the app could have given it (a data: image in the mock), otherwise null. */
export const safePictureUrl = url => (typeof url === 'string' && (url.startsWith(HOST) || url.startsWith('data:image/')) ? url : null);

export const picture = (url, alt) => (safePictureUrl(url) ? h('img', { src: url, alt, loading: 'lazy' }) : icon('camera'));

let viewer = null;

/** One picture, as large as the window allows; Escape or a click closes it. */
export function showPicture(url, alt) {
  if (!safePictureUrl(url)) return;
  if (!viewer) {
    viewer = h('dialog', { class: 'guide-viewer', 'aria-label': 'Picture' });
    viewer.addEventListener('click', () => viewer.close());
    document.body.append(viewer);
  }
  viewer.replaceChildren(h('img', { src: url, alt }), h('button', { type: 'button', class: 'btn small' }, 'Close'));
  viewer.showModal();
}
