// Progress from Tasks screenshots: what waits for a yes, what applied itself (with undo), and the
// one-time offer to read earlier screenshots. Lives beside the screens, not in one of them.
import { fill, h } from '../dom.js';
import { icon } from '../icons.js';
import { formatDateTime } from '../format.js';

const count = (number, word) => `${number} ${word}${number === 1 ? '' : 's'}`;

/** What a set of reads would take in, or took in, in a few words. */
export function summary(reads) {
  const rows = reads.flatMap(read => read.rows);
  const quests = new Set(rows.filter(row => row.questId).map(row => row.questId)).size;
  const ticked = rows.flatMap(row => row.objectives).filter(line => line.done && line.objectiveId).length;
  const unnamed = rows.filter(row => !row.questId).length;
  const left = reads.reduce((sum, read) => sum + read.skipped.length, 0);
  return [
    count(quests, 'quest'),
    ticked ? `${count(ticked, 'objective')} ticked` : null,
    unnamed ? `${count(unnamed, 'name')} no quest has` : null,
    left ? `${count(left, 'line')} not used` : null,
  ].filter(Boolean).join(', ');
}

export function createTaskScreens(app, root = document.body) {
  const pending = new Map(); // reads that wait for a yes
  const done = new Map(); // applied by themselves, or with nothing to take
  const closed = new Set(); // summaries the user has put away
  let offer = null;
  let listed = []; // ids in the open dialog
  let busy = false;

  const notes = h('div', { class: 'task-notes', 'aria-live': 'polite' });
  const reads = h('div', { class: 'review-reads' });
  const footer = h('div', { class: 'review-footer' });
  const dialog = h('dialog', { class: 'task-review', 'aria-labelledby': 'task-review-title' },
    h('h2', { id: 'task-review-title', tabindex: '-1' }, 'Read from your Tasks screenshot'),
    reads,
    footer);
  root.append(notes, dialog);

  const known = id => pending.get(id) ?? done.get(id);
  const newestFirst = map => [...map.values()].sort((a, b) => String(b.takenAt).localeCompare(String(a.takenAt)));
  const button = (label, onclick, kind = '') => h('button', {
    type: 'button', class: `btn small${kind}`, 'aria-disabled': busy ? 'true' : null, onclick,
  }, label);

  async function act(work) {
    if (busy) return;
    busy = true;
    try {
      await work();
    } catch (error) {
      app.toast(`Not done: ${error.message}`, { kind: 'error' });
    }
    busy = false;
    render();
  }

  async function apply(id) {
    const read = await app.call('taskscreen.apply', { id });
    pending.delete(id);
    done.set(id, read);
  }

  const use = ids => act(async () => {
    for (const id of ids) await apply(id);
  });

  const discard = id => act(async () => {
    await app.call('taskscreen.discard', { id });
    pending.delete(id);
    done.delete(id);
  });

  const name = (row, choice) => act(async () => {
    await app.call('quests.name', { id: choice.id, name: row.name });
    app.toast(`Named "${row.name}".`);
    await refresh();
  });

  const answer = read => act(async () => {
    const result = await app.call('taskscreen.readExisting', { read });
    offer = null;
    if (read) app.toast(`Reading ${count(result.count, 'screenshot')}. This takes a moment.`);
  });

  function close(ids) {
    for (const id of ids) {
      closed.add(id);
      done.delete(id);
    }
    render();
  }

  function open(ids) {
    listed = ids;
    renderDialog();
    if (!dialog.open) dialog.showModal();
    dialog.querySelector('h2').focus();
  }

  dialog.addEventListener('close', () => {
    listed = [];
    notes.querySelector('button')?.focus();
  });

  function note(glyph, title, text, ...buttons) {
    return h('section', { class: 'task-note' },
      icon(glyph),
      h('div', null,
        h('h3', null, title),
        h('p', null, text),
        h('div', { class: 'task-note-actions' }, buttons)));
  }

  function renderNotes() {
    const waiting = newestFirst(pending);
    const applied = newestFirst(done).filter(read => read.state === 'applied');
    const empty = newestFirst(done).filter(read => read.state !== 'applied');
    fill(notes,
      offer
        ? note('question', 'Read earlier screenshots?',
          `${count(offer.count, 'screenshot')} from the last ${offer.days} days can be read for quest progress. Nothing changes without your yes.`,
          button('Read them', () => answer(true), ' primary'),
          button('No', () => answer(false)))
        : null,
      waiting.length
        ? note('info', waiting.length === 1 ? 'A Tasks screenshot was read' : `${waiting.length} Tasks screenshots were read`,
          `${summary(waiting)}. Nothing changes until you say yes.`,
          button('Show what was read', () => open(waiting.map(read => read.id)), ' primary'))
        : null,
      applied.length
        ? note('check', 'Progress updated from your Tasks screenshot', `${summary([applied[0]])}.`,
          button('Undo', () => discard(applied[0].id)),
          button('Details', () => open(applied.map(read => read.id))),
          button('Close', () => close(applied.map(read => read.id))))
        : null,
      empty.length
        ? note('warning', 'Nothing was taken from a Tasks screenshot', empty[0].skipped[0]?.reason ?? 'There was nothing to use in it.',
          button('Details', () => open(empty.map(read => read.id))),
          button('Close', () => close(empty.map(read => read.id))))
        : null);
  }

  function objectives(row) {
    if (!row.objectives.length) return null;
    return h('ul', { class: 'review-objectives' }, row.objectives.map(line => h('li', { class: line.done ? 'done' : '' },
      line.done ? icon('check') : h('span', { class: 'open-box', 'aria-hidden': 'true' }),
      h('span', { class: 'visually-hidden' }, line.done ? 'Done: ' : 'Not done: '),
      h('span', null, line.text))));
  }

  function naming(row) {
    if (row.questId) return null;
    const choices = row.nameFor ?? [];
    return h('div', { class: 'review-naming' },
      h('p', null, choices.length
        ? 'No quest has this name. Is it the name of an open quest the quest data does not have?'
        : 'No quest has this name, so it is not used.'),
      choices.map(choice => button(`Yes, the ${choice.trader} quest from ${formatDateTime(choice.since)}`, () => name(row, choice))));
  }

  const decisions = read => (read.state === 'pending'
    ? [button('Use this', () => use([read.id]), ' primary'), button('Discard', () => discard(read.id))]
    : read.state === 'applied' ? [button('Undo', () => discard(read.id))] : []);

  // With `alone` the buttons of the one read stand in the footer, which does not scroll away.
  function review(read, alone) {
    const state = read.state === 'pending' ? 'waits for your yes' : read.state === 'applied' ? 'used' : 'nothing used';
    return h('section', { class: 'review-read' },
      h('h3', null, `Screenshot of ${formatDateTime(read.takenAt)}`, h('span', { class: 'review-state' }, state)),
      read.rows.length
        ? h('table', null,
          h('thead', null, h('tr', null, h('th', { scope: 'col' }, 'Task'), h('th', { scope: 'col' }, 'Progress'))),
          h('tbody', null, read.rows.map(row => h('tr', null,
            h('td', null, h('span', { class: 'review-name' }, row.name), objectives(row), naming(row)),
            h('td', { class: 'review-percent' }, row.percent === null ? 'not measured' : `${row.percent}%`)))))
        : null,
      read.skipped.length
        ? h('div', { class: 'review-skipped' },
          h('h4', null, 'Not used'),
          h('ul', null, read.skipped.map(line => h('li', null,
            h('span', { class: 'review-name' }, line.text || 'Unreadable line'),
            h('span', null, line.reason)))))
        : null,
      alone ? null : h('div', { class: 'review-read-actions' }, decisions(read)));
  }

  function renderDialog() {
    const shown = listed.map(known).filter(Boolean);
    const waiting = shown.filter(read => read.state === 'pending');
    const alone = shown.length === 1;
    fill(reads, shown.map(read => review(read, alone)));
    fill(footer,
      alone ? decisions(shown[0]) : null,
      waiting.length > 1 ? button(`Use all ${waiting.length}`, () => use(waiting.map(read => read.id)), ' primary') : null,
      button('Close', () => dialog.close()));
    return shown.length;
  }

  function render() {
    renderNotes();
    if (dialog.open && !renderDialog()) dialog.close();
  }

  async function refresh() {
    try {
      const [waiting, recent] = await Promise.all([app.call('taskscreen.pending'), app.call('taskscreen.recent')]);
      pending.clear();
      for (const read of waiting) pending.set(read.id, read);
      for (const read of [...done.values()]) if (read.state === 'applied') done.delete(read.id);
      for (const read of recent) if (!closed.has(read.id)) done.set(read.id, read);
    } catch {
      /* the screens say when the app does not answer */
    }
    render();
  }

  async function askOffer() {
    try {
      offer = await app.call('taskscreen.existing');
    } catch {
      offer = null;
    }
    render();
  }

  app.on('taskscreen', read => {
    (read.state === 'pending' ? pending : done).set(read.id, read);
    render();
  });
  // a name given or a quest finished changes what a read can be used for
  app.on('quests', () => { if (pending.size || done.size) refresh(); });
  app.on('state', ({ state, previous }) => {
    if (!previous || previous.readTaskScreens === state.readTaskScreens) return;
    if (state.readTaskScreens) askOffer();
    else {
      offer = null;
      render();
    }
  });

  return { start: () => Promise.all([refresh(), askOffer()]) };
}
