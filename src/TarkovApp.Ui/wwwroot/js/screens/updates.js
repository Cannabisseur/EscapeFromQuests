// Updates (docs/CONTRACT.md "Updates"): the part of Settings that says what there is and installs it,
// and the quiet notice in the bottom bar when a version waits. Release notes are untrusted: text only.
import { fill, h } from '../dom.js';
import { formatDateTime } from '../format.js';
import { href } from '../router.js';

export function updateNotice(app) {
  const link = h('a', { class: 'update-notice', href: href('settings', 'updates'), hidden: true }, 'Update ready');
  app.on('update', update => {
    link.hidden = update?.state !== 'ready';
    if (update?.newVersion) link.title = `Version ${update.newVersion} is ready to install`;
  });
  return link;
}

export function createUpdatesPart(app, { switchRow, set }) {
  const el = h('section', { 'aria-labelledby': 'set-updates', hidden: true });

  async function check() {
    try {
      app.setUpdate(await app.call('update.check'));
    } catch (error) {
      app.toast(error.message, { kind: 'error' });
    }
  }

  async function install(button) {
    // the restart would lose what was typed and not saved
    if (app.hasUnsaved()) {
      app.toast('Save or clear what you typed first: installing restarts the app.', { kind: 'error' });
      return;
    }
    button.disabled = true;
    try {
      await app.call('update.install');
      app.toast('Closing to install the update…');
    } catch (error) {
      app.toast(error.message, { kind: 'error' });
      button.disabled = false;
    }
  }

  const button = (focus, label, onclick, extra = {}) => h('button', {
    type: 'button', class: 'btn', dataset: { focus }, onclick: event => onclick(event.currentTarget), ...extra,
  }, label);

  function says(update) {
    switch (update.state) {
      case 'checking': return 'Looking for a new version…';
      case 'downloading': return `Downloading version ${update.newVersion}: ${update.progress ?? 0}%`;
      case 'ready': return `Version ${update.newVersion} is ready to install.`;
      case 'failed': return update.message;
      default: return update.checkedAt ? 'You have the newest version.' : 'Not looked for yet.';
    }
  }

  function content(update, state) {
    if (update.state === 'off') {
      return [h('p', { class: 'update-state' }, 'Updates are off: this copy does not update itself.')];
    }
    const ready = update.state === 'ready';
    const raid = Boolean(state.raid);
    return [
      h('p', { class: 'update-state', role: 'status' }, says(update)),
      update.state === 'downloading'
        ? h('progress', { class: 'update-progress', max: '100', value: update.progress ?? 0, 'aria-label': 'Download' })
        : null,
      update.message && update.state !== 'failed' ? h('p', { class: 'hint' }, update.message) : null,
      (ready || update.state === 'downloading') && update.notes ? h('div', { class: 'update-notes', tabindex: '0' }, update.notes) : null,
      h('div', { class: 'update-actions' },
        ready ? button('update-install', 'Restart and install', install, { class: 'btn primary', disabled: raid }) : null,
        update.state === 'idle' || update.state === 'failed' ? button('update-check', 'Check now', check) : null,
        ready && raid ? h('span', null, 'Not during a raid.') : null),
      ready && !state.readLogs
        ? h('p', { class: 'hint' }, 'With "Read game logs" off the app cannot tell whether you are in a raid: install between raids.')
        : null,
      update.checkedAt ? h('p', { class: 'hint' }, `Last looked: ${formatDateTime(update.checkedAt)}`) : null,
      switchRow('setting-autoUpdate', 'Look for updates automatically',
        'At start and every few hours, never during a raid. A new version is downloaded in the background and installed only when you say so.',
        state.autoUpdate, event => set('autoUpdate', !state.autoUpdate, event.currentTarget)),
    ];
  }

  function render() {
    const update = app.state.update;
    const state = app.state.appState;
    el.hidden = !update || !state;
    if (el.hidden) return el;
    const focused = el.contains(document.activeElement) ? document.activeElement.dataset.focus : null;
    fill(el, h('h2', { id: 'set-updates' }, 'Updates'), content(update, state));
    if (focused) el.querySelector(`[data-focus="${focused}"]`)?.focus({ preventScroll: true });
    return el;
  }

  app.on('update', () => { if (el.isConnected) render(); });
  return { el, render };
}
