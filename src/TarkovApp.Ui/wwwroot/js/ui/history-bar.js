// The thin bar at the top: Back and Forward, where Back leads, and the places before that.
import { fill, h } from '../dom.js';
import { icon } from '../icons.js';

export function createHistoryBar(history) {
  const to = h('span', { class: 'history-to' });
  const back = h('button', { type: 'button', class: 'history-button focus-inset', onclick: () => history.back() }, icon('back'), to);
  const forward = h('button', {
    type: 'button', class: 'history-button history-forward focus-inset', onclick: () => history.forward(),
  }, icon('forward'));
  const trail = h('div', { class: 'history-trail' });
  const el = h('nav', { class: 'history-bar', 'aria-label': 'History' }, back, forward, trail);

  // a disabled button keeps the keyboard, so that the last step back does not drop it
  const name = (button, there, words, keys) => {
    button.setAttribute('aria-disabled', String(!there));
    button.setAttribute('aria-label', words);
    button.setAttribute('title', `${words} (${keys})`);
  };

  function render() {
    const before = history.before();
    const after = history.after();
    const words = before ? `Back to ${before.label}` : 'Back';
    to.textContent = words;
    name(back, before, words, 'Alt+Left');
    name(forward, after, after ? `Forward to ${after.label}` : 'Forward', 'Alt+Right');
    const earlier = history.earlier();
    fill(trail, earlier.length
      ? [h('span', { class: 'history-earlier' }, 'Earlier:'), earlier.map(place => h('button', {
        type: 'button', class: 'history-crumb focus-inset', title: `Go back to ${place.label}`,
        onclick: () => {
          history.jump(place.index);
          back.focus(); // this button is gone
        },
      }, place.label))]
      : null);
  }

  render();
  return { el, render };
}
