// What the player keeps on a step, or on the quest as a whole: saved spots, a note and pictures.
// `actions` are the quiet icon buttons that add them, `el` shows what is kept and the one panel open at a
// time: the screenshots for a spot or a picture, or the note being written.
import { fill, h } from '../dom.js';
import { ago } from '../format.js';
import { icon } from '../icons.js';
import { picture, showPicture } from './pictures.js';

// Steps where "where was this" means something.
const SPOTTED = new Set(['visit', 'plantItem', 'plantQuestItem', 'mark', 'findQuestItem', 'useItem', 'findItem', 'shoot', 'extract']);
const SHOWN = 8; // recent screenshots offered
const LONGEST_NOTE = 2000;

/** `questId()` is the quest shown; `drafts` keeps what is typed and not saved, across cards made anew. */
export function createStepTools(app, { questId, drafts }) {
  let target = null; // { objectiveId, type, done, source, spots, note, pictures }
  let panel = null; // 'spot', 'picture', 'note' or null
  let token = 0;

  const saved = h('ul', { class: 'guide-saved', 'aria-label': 'Your spots' });
  const note = h('p', { class: 'guide-note' });
  const pictures = h('ul', { class: 'guide-pictures', 'aria-label': 'Your pictures' });
  const opener = (name, iconName, label) => h('button', {
    type: 'button', class: 'qact', 'aria-expanded': false, 'aria-label': label, title: label,
    onclick: () => (panel === name ? close() : open(name)),
  }, icon(iconName));
  const openers = { spot: opener('spot', 'position', 'Save my spot'), note: opener('note', 'edit', 'Add note'), picture: opener('picture', 'camera', 'Add picture') };
  const box = h('div', { class: 'guide-panel', hidden: true });
  const el = h('div', { class: 'guide-tools' }, saved, note, pictures, box);
  const actions = h('span', { class: 'qrow-actions', role: 'group', 'aria-label': 'Your spot, note and pictures' }, Object.values(openers));

  const key = () => `${questId()}:${target.objectiveId ?? ''}`;
  const mapName = map => app.state.mapNames.get(map) ?? map;
  const place = spot => [mapName(spot.map), spot.floor].filter(Boolean).join(' · ');
  const hint = text => h('p', { class: 'hint' }, text);
  const what = () => (target.objectiveId === null ? 'quest' : 'step');

  function close() {
    token += 1;
    panel = null;
    box.hidden = true;
    fill(box);
    for (const button of Object.values(openers)) button.setAttribute('aria-expanded', 'false');
  }

  // Runs one change; true when it went through.
  async function change(button, method, params, options, failed) {
    if (button) button.disabled = true;
    try {
      await app.call(method, params, options);
      return true;
    } catch (error) {
      if (button) button.disabled = false;
      app.toast(`${failed}: ${error.message}`, { kind: 'error' });
      return false;
    }
  }

  function shotButton(shot, label, onclick) {
    const button = h('button', {
      type: 'button', class: 'guide-shot', dataset: { focus: `shot:${target.objectiveId}:${shot.id}` }, onclick: () => onclick(button),
    }, picture(shot.url, ''), h('span', null, label));
    return h('li', null, button);
  }

  // The recent screenshots, asked for each time the panel opens.
  async function shots(params, words, pick, extra) {
    const mine = ++token;
    fill(box, hint('Looking at the screenshots…'), extra);
    try {
      const recent = await app.call('guide.screenshots', params);
      if (mine !== token) return;
      fill(box,
        recent.length ? hint(words.ask) : hint(words.none),
        recent.length ? h('ul', { class: 'guide-shots' }, recent.slice(0, SHOWN).map(pick)) : null,
        extra);
    } catch (error) {
      if (mine === token) fill(box, hint(error.message), extra);
    }
  }

  function spotPanel() {
    const objectiveId = target.objectiveId;
    return shots({ questId: questId(), objectiveId }, {
      ask: 'Which screenshot shows the spot?',
      none: 'No raid screenshot for this step yet. Take one at the spot, in a raid on its map.',
    }, shot => shotButton(shot, `${ago(shot.takenAt)} · ${place(shot)}`, async button => {
      if (await change(button, 'spot.save', { questId: questId(), objectiveId, screenshot: shot.id }, undefined, 'Not saved')) close();
    }));
  }

  function picturePanel() {
    const ids = { questId: questId(), objectiveId: target.objectiveId };
    const add = async (button, screenshot) => {
      // the file dialog waits for the player, however long that takes
      const options = screenshot === null ? { untimed: true } : undefined;
      if (await change(button, 'guide.addPicture', { ...ids, screenshot }, options, 'Not added')) close();
      else if (button) button.disabled = false;
    };
    const file = h('button', { type: 'button', class: 'btn small', onclick: () => add(file, null) }, icon('folder'), h('span', null, 'Choose a file…'));
    return shots({}, { ask: 'A recent screenshot, or a file of yours:', none: 'No screenshots yet.' },
      shot => shotButton(shot, ago(shot.takenAt), button => add(button, shot.id)), file);
  }

  function notePanel() {
    token += 1;
    const text = h('textarea', { class: 'field', rows: '3', maxlength: String(LONGEST_NOTE), 'aria-label': `Your note on this ${what()}`, dataset: { focus: `note:${target.objectiveId}` } });
    text.value = drafts.get(key()) ?? target.note ?? '';
    const mine = key();
    text.addEventListener('input', () => {
      if (text.value === (target.note ?? '')) drafts.delete(mine);
      else drafts.set(mine, text.value);
    });
    const objectiveId = target.objectiveId;
    const save = h('button', {
      type: 'button', class: 'btn small primary',
      onclick: async () => {
        if (await change(save, 'guide.setNote', { questId: questId(), objectiveId, text: text.value }, undefined, 'Not saved')) {
          drafts.delete(mine);
          close();
        }
      },
    }, 'Save note');
    fill(box, text, h('div', { class: 'guide-tool-row' }, save,
      h('button', { type: 'button', class: 'btn small', onclick: () => { drafts.delete(mine); close(); } }, 'Cancel')));
  }

  function open(name, { focus = true } = {}) {
    close();
    panel = name;
    box.hidden = false;
    openers[name].setAttribute('aria-expanded', 'true');
    if (name === 'spot') spotPanel();
    else if (name === 'picture') picturePanel();
    else {
      notePanel();
      if (focus) box.querySelector('textarea').focus({ preventScroll: true });
    }
  }

  // Removing a file is for good, so it takes two presses.
  function removeButton(label, dataset, remove) {
    let sure = false;
    const words = h('span', null, 'Remove');
    const button = h('button', {
      type: 'button', class: 'btn small', 'aria-label': label, dataset,
      onclick: () => {
        if (sure) remove(button);
        sure = true;
        words.textContent = 'Really remove?';
        button.removeAttribute('aria-label');
      },
      onblur: () => { sure = false; words.textContent = 'Remove'; button.setAttribute('aria-label', label); },
    }, icon('cross'), words);
    return button;
  }

  return {
    el,
    actions,
    /** Whether a panel is open or a note of this step is typed and not saved: its block stays open then. */
    busy: objectiveId => panel !== null || drafts.has(`${questId()}:${objectiveId ?? ''}`),
    /** Closes the panel, for another quest. */
    reset: close,
    update(next) {
      target = next;
      const own = target.spots.filter(spot => spot.mine);
      fill(saved, own.map(spot => h('li', null, icon('position'), h('span', null, `Your spot: ${place(spot)}`),
        h('button', {
          type: 'button', class: 'btn small', dataset: { focus: `remove:${spot.id}` }, 'aria-label': `Remove your spot on ${mapName(spot.map)}`,
          onclick: event => change(event.currentTarget, 'spot.remove', { id: spot.id }, undefined, 'Not removed'),
        }, icon('cross'), h('span', null, 'Remove')))));
      saved.hidden = !own.length;

      note.textContent = target.note ?? '';
      note.hidden = !target.note;

      fill(pictures, target.pictures.map((kept, index) => {
        const name = `Your picture ${index + 1}`;
        return h('li', null,
          h('button', { type: 'button', class: 'guide-picture', 'aria-label': `${name}, larger`, dataset: { focus: `picture:${kept.id}` }, onclick: () => showPicture(kept.url, name) },
            picture(kept.url, name)),
          removeButton(`Remove ${name.toLowerCase()}`, { focus: `remove:${kept.id}` },
            button => change(button, 'guide.removePicture', { id: kept.id }, undefined, 'Not removed')));
      }));
      pictures.hidden = !target.pictures.length;

      // a step read from a screenshot has no places of its own: the player's are the only ones
      const spottable = (SPOTTED.has(target.type) || ((target.source === 'screenshot' || target.source === 'guides') && target.objectiveId !== null)) && !target.done;
      openers.spot.hidden = !spottable;
      if (!spottable && panel === 'spot') close();
      const whose = target.objectiveId === null ? ' on the quest' : '';
      const name = (button, word) => {
        button.title = word;
        button.setAttribute('aria-label', word);
      };
      name(openers.note, `${target.note ? 'Edit note' : 'Add note'}${whose}`);
      name(openers.picture, target.objectiveId === null ? 'Add picture to the quest' : 'Add picture');
      if (whose) actions.setAttribute('aria-label', 'Your note and pictures on the quest');
      for (const [name, button] of Object.entries(openers)) button.dataset.focus = `open:${name}:${target.objectiveId}`;
      // what was being typed when the card was made anew
      if (drafts.has(key()) && panel !== 'note') open('note', { focus: false });
    },
  };
}
