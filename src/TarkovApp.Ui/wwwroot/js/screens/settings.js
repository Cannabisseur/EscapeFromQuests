// Settings: mode, what the app reads, where it reads from, and where the data came from.
import { recall, remember } from '../app.js';
import { fill, h } from '../dom.js';
import { formatDateTime } from '../format.js';
import { OFFER_KEY } from '../guide/spot-offer.js';
import { createUpdatesPart } from './updates.js';

export function createSettingsScreen(app) {
  const body = h('div', { class: 'settings-body' });
  const el = h('div', { class: 'screen settings-screen' }, body);
  const drafts = new Map(); // folder paths being typed
  app.holdsUnsaved(() => drafts.size > 0);

  // the licence texts, shown when asked for
  let licences = null;
  async function toggleLicences() {
    if (licences !== null) licences = null;
    else {
      try {
        const response = await fetch('licences.txt');
        licences = response.ok ? await response.text() : '';
      } catch {
        licences = '';
      }
      licences ||= 'The licence texts come with a released version of the app.';
    }
    render();
  }

  function about() {
    const info = app.state.about;
    return h('section', { 'aria-labelledby': 'set-about' },
      h('h2', { id: 'set-about' }, 'About'),
      info ? h('p', { class: 'about-name' }, `${info.name}, version ${info.version}`) : null,
      info ? h('p', null, info.description) : null,
      info ? h('p', { class: 'about-disclaimer' }, info.disclaimer) : null,
      h('ul', { class: 'credits' },
        h('li', null, 'Quest, item and map data: tarkov.dev.'),
        h('li', null, 'Map drawings: Shebuka and the tarkov-dev contributors, CC BY-NC-SA 4.0. Map images: tarkov.dev.'),
        h('li', null, 'Map display: Leaflet (BSD 2-Clause). Font: Oxanium (SIL Open Font License).')),
      h('p', { class: 'hint' }, 'The code of this app is under the MIT licence. That covers only the app\'s own code, not game data, item pictures or map drawings.'),
      h('button', {
        type: 'button', class: 'btn', 'aria-expanded': licences !== null, dataset: { focus: 'licences' },
        onclick: toggleLicences,
      }, licences === null ? 'Show licences' : 'Hide licences'),
      licences === null ? null : h('pre', { class: 'licences', tabindex: '0', 'aria-label': 'Licence texts' }, licences));
  }

  async function set(key, value, control) {
    if (control) control.disabled = true;
    try {
      app.setAppState(await app.call('settings.set', { key, value }));
      return true;
    } catch (error) {
      app.toast(`Not saved: ${error.message}`, { kind: 'error' });
      if (control) control.disabled = false;
      return false;
    }
  }

  const modeChoice = (value, label, state) => h('button', {
    type: 'button',
    'aria-pressed': state.mode === value,
    dataset: { focus: `mode-${value}` },
    onclick: () => { if (state.mode !== value) set('mode', value); },
  }, label);

  function switchRow(id, title, text, on, onclick) {
    return h('div', { class: 'setting-row' },
      h('div', { class: 'setting-text' },
        h('h3', { id: `${id}-title` }, title),
        h('p', { id: `${id}-text` }, text)),
      h('button', {
        type: 'button', class: 'switch', role: 'switch', 'aria-checked': on,
        'aria-labelledby': `${id}-title`, 'aria-describedby': `${id}-text`,
        dataset: { focus: id },
        onclick,
      }, h('span', { class: 'track', 'aria-hidden': 'true' }, h('span', { class: 'knob' })), h('span', null, on ? 'On' : 'Off')));
  }

  const readSwitch = (key, title, text, state) => switchRow(`setting-${key}`, title, text, Boolean(state[key]),
    event => set(key, !state[key], event.currentTarget));

  // Kept by the page: it only changes what the map screen shows.
  function followSwitch() {
    const on = recall('extracts-follow-raid', true);
    return switchRow('setting-extracts-follow-raid', 'Extracts follow your side in a raid',
      'In a PMC raid only PMC extracts are shown, in a Scav raid only Scav extracts. Your own choice is back when the raid ends.',
      on, () => { remember('extracts-follow-raid', !on); render(); });
  }

  function spotSwitch() {
    const on = recall(OFFER_KEY, true);
    return switchRow('setting-spot-offer', 'Offer to save my spot',
      'After a screenshot in a raid, a strip at the bottom offers to keep the spot for an open step. Saved spots can also be added from the step in the guide.',
      on, () => { remember(OFFER_KEY, !on); app.emit('spot-offer.setting', !on); render(); });
  }

  const updates = createUpdatesPart(app, { switchRow, set });

  function folderForm(key, label, note, state) {
    const id = `setting-${key}`;
    const saved = state[key] ?? '';
    const input = h('input', {
      id, class: 'field', type: 'text', spellcheck: 'false', autocomplete: 'off',
      value: drafts.has(key) ? drafts.get(key) : saved,
      dataset: { focus: id },
    });
    const save = h('button', { type: 'submit', class: 'btn', disabled: !drafts.has(key), dataset: { focus: `${id}-save` } }, 'Save');
    input.addEventListener('input', () => {
      if (input.value === saved) drafts.delete(key);
      else drafts.set(key, input.value);
      save.disabled = !drafts.has(key);
    });
    const browse = h('button', { type: 'button', class: 'btn', dataset: { focus: `${id}-browse` } }, 'Browse…');
    browse.addEventListener('click', async () => {
      browse.disabled = true;
      try {
        // untimed: the system's dialog stays open for as long as it takes
        const path = await app.call('settings.pickFolder', { key }, { untimed: true });
        if (path) {
          drafts.delete(key);
          if (await set(key, path)) app.toast('Folder saved.');
        }
      } catch (error) {
        app.toast(error.message, { kind: 'error' });
      }
      browse.disabled = false;
    });
    return h('form', {
      class: 'folder',
      onsubmit: async event => {
        event.preventDefault();
        if (!drafts.has(key)) return;
        const value = drafts.get(key).trim();
        drafts.delete(key);
        if (await set(key, value, save)) app.toast('Folder saved.');
        else drafts.set(key, value);
      },
    },
    h('label', { for: id }, label),
    h('div', { class: 'folder-row' }, input, browse, save),
    h('p', { class: 'hint' }, note));
  }

  function render() {
    const state = app.state.appState;
    if (!state) return;
    const focused = body.contains(document.activeElement) ? document.activeElement.dataset.focus : null;
    const caret = focused ? [document.activeElement.selectionStart, document.activeElement.selectionEnd] : null;

    fill(body,
      h('h1', { tabindex: '-1', dataset: { mainFocus: '' } }, 'Settings'),

      h('section', { 'aria-labelledby': 'set-mode' },
        h('h2', { id: 'set-mode' }, 'Game mode'),
        h('div', { class: 'segmented', role: 'group', 'aria-labelledby': 'set-mode' },
          modeChoice('pve', 'PvE', state),
          modeChoice('regular', 'PvP', state)),
        h('p', { class: 'hint' }, 'Quests, maps and data are kept separately for each mode.')),

      h('section', { 'aria-labelledby': 'set-read' },
        h('h2', { id: 'set-read' }, 'What the app reads'),
        readSwitch('readLogs', 'Read game logs',
          'Which quests you have started, finished or failed, your mode and your raids. The logs do not hold objective progress, level, stash or story chapters.', state),
        readSwitch('readScreenshots', 'Read positions from screenshots',
          'Your position and the way you face, from the file names of screenshots taken during a raid. Without it there is no "you are here" on the map.', state),
        readSwitch('readTaskScreens', 'Read quest progress from Tasks screenshots',
          'The percentage and the ticked objectives, from screenshots you take of the game\'s Tasks screen. Without it, progress is only what you tick yourself.', state),
        h('p', { class: 'note' }, 'All of it is read only and nothing leaves this PC. Battlestate\'s licence does not allow outside programs to read what the game stores; turning a switch off stops that reading.')),

      h('section', { 'aria-labelledby': 'set-maps' },
        h('h2', { id: 'set-maps' }, 'Maps'),
        followSwitch(),
        spotSwitch()),

      h('section', { 'aria-labelledby': 'set-wiki' },
        h('h2', { id: 'set-wiki' }, 'Wiki'),
        readSwitch('blockWikiAds', 'Hide ads on wiki pages',
          'Advertising hosts are not asked for anything, and the empty ad boxes and the promoted video take no space. A page that is open shows the change after a reload.', state)),

      h('section', { 'aria-labelledby': 'set-folders' },
        h('h2', { id: 'set-folders' }, 'Folders'),
        folderForm('gameFolder', 'Game folder', 'The folder the game is installed in. Its Logs folder is read.', state),
        folderForm('screenshotFolder', 'Screenshot folder', 'Usually Documents\\Escape from Tarkov\\Screenshots. The two screenshot switches above say what is read from it.', state)),

      h('section', { 'aria-labelledby': 'set-data' },
        h('h2', { id: 'set-data' }, 'Data'),
        h('dl', { class: 'facts' },
          h('dt', null, 'Quest and map data updated'), h('dd', null, formatDateTime(state.dataUpdated)),
          h('dt', null, 'Logs read up to'), h('dd', null, state.readLogs ? formatDateTime(state.logsReadUntil) : 'reading is off')),
        (state.warnings ?? []).length
          ? h('ul', { class: 'warnings' }, state.warnings.map(w => h('li', null, String(w))))
          : null),

      updates.render(),

      about());

    if (focused) {
      const target = body.querySelector(`[data-focus="${CSS.escape(focused)}"]`);
      target?.focus({ preventScroll: true });
      if (target?.setSelectionRange && caret?.[0] !== undefined && caret[0] !== null) target.setSelectionRange(caret[0], caret[1]);
    }
  }

  app.on('state', () => { if (!el.hidden) render(); });
  return {
    el,
    place: () => 'Settings',
    restore: render, // back where it was: no jump to the updates part
    scrollers: () => ({ page: el }),
    show(route) {
      render();
      if (route?.arg === 'updates') updates.el.scrollIntoView();
    },
  };
}
