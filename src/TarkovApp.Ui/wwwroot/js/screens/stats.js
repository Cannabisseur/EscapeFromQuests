// The STATS screen: the numbers of the profile file the player saves on tarkov.dev and imports here, what
// changed and how they went over time, and raids per map from the game logs. Only the file and the logs: the
// app never fetches a profile, and the screen says what neither of the two can tell.
import { fill, h, s } from '../dom.js';
import { formatDate, formatDateTime, plural } from '../format.js';
import { icon } from '../icons.js';
import { errorState, loadingState } from '../ui/states.js';

const MAX_FILE = 5 * 1024 * 1024;
const HOUR = 3_600_000;
const DAY = 24 * HOUR;
const STALE_AFTER = 7 * DAY;
const SKILL_MAX = 51;
const ACHIEVEMENTS_SHOWN = 12;
const MODE_LABEL = { pve: 'PvE', regular: 'PvP' };
const RARITY = { common: 'Common', rare: 'Rare', legendary: 'Legendary', seasonal: 'Seasonal' };

// ---- numbers in words (also what tools/test-stats.mjs checks) --------------------------------------------

const whole = new Intl.NumberFormat('en-GB', { maximumFractionDigits: 0 });
const oneDecimal = new Intl.NumberFormat('en-GB', { maximumFractionDigits: 1 });
const compact = new Intl.NumberFormat('en-GB', { notation: 'compact', maximumFractionDigits: 2 });

export const number = value => whole.format(value);

/** How long ago the numbers are from. */
export function age(takenAt, now = Date.now()) {
  const past = Math.max(0, now - Date.parse(takenAt));
  if (past < HOUR) return 'less than an hour ago';
  if (past < DAY) return `${Math.floor(past / HOUR)} h ago`;
  return `${plural(Math.floor(past / DAY), 'day')} ago`;
}

export const isStale = (takenAt, now = Date.now()) => now - Date.parse(takenAt) > STALE_AFTER;

// Both ways the survival rate is counted. A transit ends in neither survival nor death.
export const survival = side => (side.raids ? side.survived / side.raids : null);
export const survivalWithTransits = side => (side.raids ? (side.survived + side.transits) / side.raids : null);
export const killsPerDeath = side => (side.deaths ? side.kills / side.deaths : null);

export const percent = value => (value === null ? '–' : `${(value * 100).toFixed(1)}%`);

export function kdText(side) {
  if (side.deaths) return (side.kills / side.deaths).toFixed(2);
  return side.raids || side.kills ? 'no deaths' : '–';
}

export function duration(minutes) {
  if (!minutes) return '–';
  if (minutes < 60) return `${minutes} min`;
  const rest = minutes % 60;
  return rest ? `${number(Math.floor(minutes / 60))} h ${rest} min` : `${number(minutes / 60)} h`;
}

/** A wipe or a prestige between two imports: the later numbers do not continue the earlier ones. */
export const wasReset = (before, after) =>
  after.prestige > before.prestige || after.experience < before.experience
  || after.pmc.raids + after.scav.raids < before.pmc.raids + before.scav.raids;

const signed = value => `${value > 0 ? '+' : '−'}${oneDecimal.format(Math.abs(value))}`;

/** What is different in the newer of two imports: rows of [label, text]. */
export function changes(before, after) {
  const rows = [];
  const count = (label, from, to) => {
    const delta = Math.round((to - from) * 10) / 10;
    if (delta) rows.push([label, signed(delta)]);
  };
  const rate = (label, from, to, unit, scale) => {
    if (from === null || to === null || Math.abs(to - from) * scale < 0.05) return;
    const show = value => (unit === '%' ? percent(value) : value.toFixed(2));
    rows.push([label, `${show(from)} → ${show(to)}`]);
  };
  if (before.level !== null && after.level !== null) count('Level', before.level, after.level);
  count('Experience', before.experience, after.experience);
  count('Hours in game', before.hoursInGame, after.hoursInGame);
  count('PMC raids', before.pmc.raids, after.pmc.raids);
  count('PMC survived', before.pmc.survived, after.pmc.survived);
  count('PMC killed in action', before.pmc.killed, after.pmc.killed);
  count('PMC kills', before.pmc.kills, after.pmc.kills);
  count('Scav raids', before.scav.raids, after.scav.raids);
  count('Scav survived', before.scav.survived, after.scav.survived);
  rate('PMC survival, transits not counted', survival(before.pmc), survival(after.pmc), '%', 100);
  rate('PMC kills per death', killsPerDeath(before.pmc), killsPerDeath(after.pmc), '', 100);

  const had = new Set(before.achievements.map(a => a.id));
  const earned = after.achievements.filter(a => !had.has(a.id));
  if (earned.length) rows.push([`New achievements (${earned.length})`, earned.map(a => a.name).join(', ')]);

  const level = new Map(before.skills.map(skill => [skill.id, Math.floor(skill.level)]));
  const raised = after.skills
    .map(skill => ({ name: skill.name, up: Math.floor(skill.level) - (level.get(skill.id) ?? 0) }))
    .filter(skill => skill.up > 0)
    .sort((a, b) => b.up - a.up);
  if (raised.length) {
    const first = raised.slice(0, 6).map(skill => `${skill.name} +${skill.up}`).join(', ');
    rows.push(['Skill levels', raised.length > 6 ? `${first} and ${raised.length - 6} more` : first]);
  }
  return rows;
}

/** Round limits and steps around the values, for an axis. */
export function niceScale(values, { lowest = -Infinity, highest = Infinity, steps = 4 } = {}) {
  let min = Math.min(...values);
  let max = Math.max(...values);
  if (min === max) {
    const pad = Math.abs(min) * 0.1 || 1;
    min -= pad;
    max += pad;
  }
  const rough = (max - min) / steps;
  const magnitude = 10 ** Math.floor(Math.log10(rough));
  const step = [1, 2, 2.5, 5, 10].map(factor => factor * magnitude).find(size => size >= rough);
  const round = value => Math.round(value * 1e6) / 1e6; // steps like 0.01 do not add up exactly
  const from = round(Math.max(lowest, Math.floor(min / step + 1e-6) * step));
  const to = round(Math.min(highest, Math.ceil(max / step - 1e-6) * step));
  const ticks = [];
  for (let tick = from; tick <= to + step / 1000; tick += step) ticks.push(round(tick));
  return { from, to, ticks };
}

// ---- charts ------------------------------------------------------------------------------------------------

// sizes in pixels for 15 px text; all grow with the text
const HEIGHT = 210;
const PAD = { left: 52, right: 64, top: 14, bottom: 26 };
const textScale = () => (typeof getComputedStyle === 'function'
  ? parseFloat(getComputedStyle(document.documentElement).fontSize) / 15 || 1
  : 1);

/**
 * One chart: lines over the imports' dates. `series` is a list of { name, values } with a value or null per
 * import; `breaks` holds the indexes where a line does not go on from the import before.
 */
export function chartSvg({ times, series, breaks, width, scale, format, k = 1 }) {
  const first = times[0];
  const span = times.at(-1) - first;
  const height = HEIGHT * k;
  const left = PAD.left * k;
  const top = PAD.top * k;
  const bottom = height - PAD.bottom * k;
  const inner = Math.max(40, width - left - PAD.right * k);
  const x = index => left + (span ? ((times[index] - first) / span) * inner : inner / 2);
  const y = value => top + (1 - (value - scale.from) / (scale.to - scale.from)) * (bottom - top);
  const dots = times.length <= 40;

  const grid = scale.ticks.map(tick => s('g', null,
    s('line', { class: 'stats-grid', x1: left, x2: left + inner, y1: y(tick), y2: y(tick) }),
    s('text', { class: 'stats-axis', x: left - 8 * k, y: y(tick) + 4 * k, 'text-anchor': 'end' }, format.axis(tick))));

  const dated = [...new Set(times.length > 1 && span ? [0, times.length - 1] : [times.length - 1])];
  const labels = dated.map(index => s('text', {
    class: 'stats-axis',
    x: x(index),
    y: height - 8 * k,
    'text-anchor': dated.length === 1 ? 'middle' : index === 0 ? 'start' : 'end',
  }, formatDate(times[index])));

  const lines = series.map((line, number_) => {
    const runs = [];
    let run = [];
    line.values.forEach((value, index) => {
      if (value === null || breaks.has(index)) {
        if (run.length) runs.push(run);
        run = [];
      }
      if (value !== null) run.push(index);
    });
    if (run.length) runs.push(run);
    const last = line.values.reduce((found, value, index) => (value === null ? found : index), -1);
    return s('g', { class: `stats-series s${number_ + 1}` },
      runs.filter(points => points.length > 1).map(points => s('polyline', {
        class: 'stats-line',
        points: points.map(index => `${x(index).toFixed(1)},${y(line.values[index]).toFixed(1)}`).join(' '),
      })),
      line.values.map((value, index) => (value === null || !(dots || index === last || runs.some(r => r.length === 1 && r[0] === index))
        ? null
        : s('circle', { class: 'stats-dot', cx: x(index), cy: y(value), r: Math.round(4 * k) }))));
  });

  // the newest value of each line beside its end, pushed apart when the two nearly touch
  const ends = series.map((line, number_) => {
    const index = line.values.reduce((found, value, i) => (value === null ? found : i), -1);
    return index < 0 ? null : { number: number_, x: x(index) + 10 * k, y: y(line.values[index]) + 4 * k, text: format.value(line.values[index]) };
  }).filter(Boolean).sort((a, b) => a.y - b.y);
  for (let i = 1; i < ends.length; i++) ends[i].y = Math.max(ends[i].y, ends[i - 1].y + 15 * k);

  const svg = s('svg', { class: 'stats-plot', width, height, viewBox: `0 0 ${width} ${height}`, 'aria-hidden': 'true' },
    grid,
    s('line', { class: 'stats-base', x1: left, x2: left + inner, y1: bottom, y2: bottom }),
    labels,
    lines,
    ends.map(end => s('text', { class: 'stats-end', x: end.x, y: end.y }, end.text)));
  return { svg, x, top, bottom };
}

function chart({ title, times, series, breaks, scale, format, none }) {
  const plot = h('div', { class: 'stats-plot-box' });
  const tip = h('div', { class: 'stats-tip', hidden: true });
  const known = series.some(line => line.values.some(value => value !== null));
  const figure = h('figure', { class: 'stats-chart' },
    h('figcaption', null, title),
    series.length > 1
      ? h('ul', { class: 'stats-legend' }, series.map((line, i) => h('li', null, h('span', { class: `stats-key s${i + 1}` }), line.name)))
      : null);
  if (!known) {
    figure.append(h('p', { class: 'stats-none' }, none));
    return { figure };
  }

  const say = index => series
    .map(line => `${line.name}: ${line.values[index] === null ? 'not known' : format.value(line.values[index])}`)
    .join(', ');
  let drawn = null;
  let at = times.length - 1;
  const cross = s('line', { class: 'stats-cross' });
  const point = index => {
    if (!drawn) return;
    at = Math.max(0, Math.min(times.length - 1, index));
    const left = drawn.x(at);
    for (const [key, value] of Object.entries({ x1: left, x2: left, y1: drawn.top, y2: drawn.bottom })) cross.setAttribute(key, value);
    drawn.svg.append(cross);
    fill(tip, h('strong', null, formatDateTime(times[at])), series.map((line, i) => h('span', { class: 'stats-tip-row' },
      h('span', { class: `stats-key s${i + 1}` }),
      `${line.values[at] === null ? 'not known' : format.value(line.values[at])} ${series.length > 1 ? line.name : ''}`)));
    tip.hidden = false;
    tip.style.setProperty('left', `${Math.round(left)}px`);
    tip.classList.toggle('before', left > drawn.width / 2);
  };
  const leave = () => {
    tip.hidden = true;
    cross.remove?.();
  };
  const nearest = event => {
    if (!drawn) return;
    const across = event.clientX - plot.getBoundingClientRect().left;
    let best = 0;
    times.forEach((_, i) => {
      if (Math.abs(drawn.x(i) - across) < Math.abs(drawn.x(best) - across)) best = i;
    });
    point(best);
  };
  const box = h('div', {
    class: 'stats-plot-hit',
    tabindex: '0',
    role: 'img',
    'aria-label': `${title}. ${plural(times.length, 'import')}. Newest, ${formatDate(times.at(-1))}: ${say(times.length - 1)}. `
      + 'The table below lists every import.',
    onpointermove: nearest,
    onpointerleave: leave,
    onfocus: () => point(at),
    onblur: leave,
    onkeydown: event => {
      const move = { ArrowLeft: -1, ArrowRight: 1, Home: -Infinity, End: Infinity }[event.key];
      if (move === undefined) return;
      event.preventDefault();
      point(at + move);
    },
  }, plot);
  const draw = width => {
    if (!width || width === drawn?.width) return;
    drawn = { ...chartSvg({ times, series, breaks, width, scale, format, k: textScale() }), width };
    fill(plot, drawn.svg);
    leave();
  };
  figure.append(box, tip);
  draw(560);
  return { figure, plot, draw };
}

export function historyCharts(history) {
  const times = history.map(entry => Date.parse(entry.takenAt));
  const breaks = new Set(history.map((entry, i) => (i && wasReset(history[i - 1], entry) ? i : null)).filter(i => i !== null));
  const values = read => history.map(read);
  const present = series => series.flatMap(line => line.values.filter(value => value !== null));
  const make = (title, series, format, limits, none) => {
    const found = present(series);
    return chart({ title, times, series, breaks, format, none, scale: found.length ? niceScale(found, limits) : null });
  };
  return [
    make('PMC experience', [{ name: 'Experience', values: values(e => e.experience) }],
      { axis: v => compact.format(v), value: v => compact.format(v) }, { lowest: 0 }, 'No experience yet.'),
    make('PMC survival rate', [
      { name: 'transits not counted as survived', values: values(e => survival(e.pmc)) },
      { name: 'transits counted as survived', values: values(e => survivalWithTransits(e.pmc)) },
    ], { axis: v => `${oneDecimal.format(v * 100)}%`, value: percent }, { lowest: 0, highest: 1 }, 'No PMC raids yet, so no rate.'),
    make('PMC kills per death', [{ name: 'Kills per death', values: values(e => killsPerDeath(e.pmc)) }],
      { axis: v => String(Math.round(v * 100) / 100), value: v => v.toFixed(2) }, { lowest: 0 },
      'No deaths yet, so there is no ratio to draw.'),
  ];
}

// ---- the screen ----------------------------------------------------------------------------------------------

export function createStatsScreen(app) {
  const ui = {
    data: null, error: null, loaded: false, visible: false, stale: false,
    ask: null, message: null, busy: false, allAchievements: false, allImports: false,
  };
  const page = h('div', { class: 'stats-page' });
  const el = h('div', { class: 'screen stats-screen' }, page);
  let token = 0;
  let charts = [];
  const sizes = typeof ResizeObserver === 'function'
    ? new ResizeObserver(entries => {
      // drawn a moment later: changing a size from inside the callback is reported as an error by the browser
      for (const { target, contentRect } of entries) {
        setTimeout(() => charts.find(c => c.plot === target)?.draw(Math.floor(contentRect.width)), 0);
      }
    })
    : null;

  const mode = () => app.state.appState?.mode ?? 'pve';

  async function load() {
    const mine = ++token;
    ui.stale = false;
    try {
      const data = await app.call('stats.get');
      if (mine !== token) return;
      // The logs move on all through a raid and the numbers stay the same: drawing them again would only
      // take the focus and the chart's pointer away.
      const same = ui.data && !ui.error && JSON.stringify(data) === JSON.stringify(ui.data);
      ui.data = data;
      ui.error = null;
      if (same) return;
    } catch (error) {
      if (mine !== token) return;
      if (ui.data) app.toast(`Could not refresh the numbers: ${error.message}`, { kind: 'error' });
      else ui.error = error.message;
    }
    render();
  }

  function reload() {
    if (!ui.loaded) return;
    if (ui.visible) load();
    else ui.stale = true;
  }

  // the answer to an import, and to the questions it asks
  function took(result, wanted) {
    token++; // an older stats.get must not overwrite this
    ui.data = result.stats;
    ui.error = null;
    ui.ask = result.ask;
    if (result.already) app.toast(`That file was already imported, for ${MODE_LABEL[result.already]}.`);
    else if (result.added) {
      app.toast(wanted && wanted !== mode()
        ? `Imported for ${MODE_LABEL[wanted]}. Switch the mode in Settings to see it.`
        : 'Imported.');
    }
  }

  async function run(method, params, wanted) {
    if (ui.busy) return;
    ui.busy = true;
    ui.message = null;
    render();
    try {
      took(await app.call(method, params, { untimed: true }), wanted); // it may wait on the file dialog
    } catch (error) {
      ui.message = error.message;
    }
    ui.busy = false;
    render();
    const focus = ui.ask ? '.stats-ask h2' : ui.message ? '.stats-message' : null;
    if (focus) page.querySelector?.(focus)?.focus();
  }

  const pickFile = () => run('stats.import', { path: null });
  const answer = (chosen, newCharacter) => run('stats.confirm', { mode: chosen, newCharacter }, chosen);

  async function dropped(file) {
    if (file.size > MAX_FILE) {
      ui.message = 'That file is too large to be a profile file.';
      render();
      return;
    }
    let content;
    try {
      content = await file.text();
    } catch {
      ui.message = 'That file could not be read.';
      render();
      return;
    }
    await run('stats.import', { path: null, content });
  }

  async function openPage() {
    ui.message = null;
    try {
      const { direct } = await app.call('stats.openProfile');
      app.toast(direct
        ? 'Your tarkov.dev page is opening in your browser. Press "Save profile" there, then import the file.'
        : 'tarkov.dev\'s player search is opening in your browser. Open your page, press "Save profile", then import the file.');
    } catch (error) {
      ui.message = error.message;
    }
    render();
  }

  async function remove(id) {
    try {
      const data = await app.call('stats.forget', { id });
      token++;
      ui.data = data;
      ui.message = null;
    } catch (error) {
      ui.message = error.message;
    }
    render();
  }

  // The first press asks, a second one removes, and leaving the button takes the question back. The button
  // changes where it is: drawing the page again would take the focus from it.
  function removeButton(entry) {
    const button = h('button', { type: 'button' });
    let sure = false;
    const ask = on => {
      sure = on;
      button.className = `btn small stats-remove${on ? ' sure' : ''}`;
      button.setAttribute('aria-label', `${on ? 'Really remove' : 'Remove'} the import of ${formatDateTime(entry.takenAt)}`);
      fill(button, on ? 'Really?' : 'Remove');
    };
    button.addEventListener('click', () => (sure ? remove(entry.id) : ask(true)));
    button.addEventListener('blur', () => ask(false));
    ask(false);
    return button;
  }

  const buttons = () => h('div', { class: 'stats-actions' },
    h('button', { class: 'btn', type: 'button', onclick: openPage }, icon('external'), 'Open my tarkov.dev page'),
    h('button', { class: 'btn primary', type: 'button', disabled: ui.busy, onclick: pickFile },
      icon('logfile'), ui.busy ? 'Reading…' : 'Import file'));

  function question() {
    const ask = ui.ask;
    const facts = [
      ask.level === null ? null : `level ${ask.level}`,
      `${oneDecimal.format(ask.hoursInGame)} h in game`,
      plural(ask.raids, 'raid'),
      `numbers as of ${formatDateTime(ask.takenAt)}`,
    ].filter(Boolean).join(', ');
    const choice = (label, chosen, newCharacter) => h('button', {
      class: 'btn', type: 'button', disabled: ui.busy, onclick: () => answer(chosen, newCharacter),
    }, label);
    const cancel = h('button', { class: 'btn', type: 'button', onclick: () => { ui.ask = null; render(); } }, 'Cancel');
    const lower = ask.reason === 'lower';
    const other = ask.mode === 'pve' ? 'regular' : 'pve';
    return h('section', { class: 'stats-ask', 'aria-labelledby': 'stats-ask-title' },
      h('h2', { id: 'stats-ask-title', tabindex: '-1' }, lower ? 'A new character?' : 'Which mode is this profile from?'),
      h('p', null, lower
        ? `These numbers are lower than those imported last for ${MODE_LABEL[ask.mode]}. That happens after a wipe.`
        : 'The file does not say whether it is your PvE or your PvP character.'),
      h('p', { class: 'stats-facts' }, `The file has ${facts}.`),
      h('div', { class: 'stats-actions' }, lower
        ? [choice(`Yes, a new ${MODE_LABEL[ask.mode]} character`, ask.mode, true),
          choice(`No, it is my ${MODE_LABEL[other]} one`, other, false), cancel]
        : [choice('PvE', 'pve', false), choice('PvP', 'regular', false), cancel]));
  }

  function emptyBlock() {
    return h('section', { class: 'stats-empty', 'aria-labelledby': 'stats-empty-title' },
      h('h2', { id: 'stats-empty-title' }, `No profile imported for ${MODE_LABEL[mode()]} yet`),
      h('p', null, 'Level, raids, survival, kills, skills and achievements are not in the game logs. They come from your '
        + 'profile file on tarkov.dev, in two steps:'),
      h('ol', { class: 'stats-steps' },
        h('li', null, h('strong', null, 'Save your profile. '),
          'Open your tarkov.dev page and press "Save profile" there. Your browser saves a file, normally in Downloads.'),
        h('li', null, h('strong', null, 'Import the file. '),
          'Press "Import file", or drop the file on this screen.')),
      buttons(),
      h('p', { class: 'stats-note' }, 'The app does not download your profile itself: tarkov.dev does not allow that. The file '
        + 'is read on this PC, and nothing from it is sent anywhere.'));
  }

  const tile = (label, value, extra, className) => h('div', { class: `stats-tile ${className ?? ''}` },
    h('span', { class: 'stats-label' }, label),
    h('strong', { class: 'stats-value' }, value),
    extra ?? null);

  function overview(current) {
    const level = current.level;
    const progress = current.levelProgress;
    const bar = level === null || progress === null ? null : [
      h('span', { class: 'stats-bar', 'aria-hidden': 'true' }, h('span', { style: { width: `${Math.round(progress * 100)}%` } })),
      h('span', { class: 'stats-extra' }, `${Math.round(progress * 100)}% to level ${level + 1}`),
    ];
    const pmc = current.pmc;
    return h('section', { class: 'stats-tiles', 'aria-label': 'Main numbers' },
      tile('Level', level === null ? '?' : String(level),
        bar ?? (level === null ? h('span', { class: 'stats-extra' }, 'The level table is not downloaded yet') : null), 'stats-level'),
      tile('Experience', number(current.experience)),
      tile('Hours in game', oneDecimal.format(current.hoursInGame)),
      tile('PMC raids', number(pmc.raids), h('span', { class: 'stats-extra' }, `${number(pmc.survived)} survived`)),
      tile('PMC survival', percent(survival(pmc)), [
        h('span', { class: 'stats-extra' }, 'transits not counted as survived'),
        h('span', { class: 'stats-extra' }, `${percent(survivalWithTransits(pmc))} with transits counted`),
      ]),
      tile('PMC kills per death', kdText(pmc),
        h('span', { class: 'stats-extra' }, `${plural(pmc.kills, 'kill')}, ${plural(pmc.deaths, 'death')}`)),
      current.side ? tile('Faction', current.side === 'usec' ? 'USEC' : 'BEAR') : null,
      current.prestige ? tile('Prestige', String(current.prestige)) : null);
  }

  function sides({ pmc, scav }) {
    const rows = [
      ['Raids', side => number(side.raids)],
      ['Survived', side => number(side.survived)],
      ['Survival rate, transits not counted as survived', side => percent(survival(side))],
      ['Survival rate, transits counted as survived', side => percent(survivalWithTransits(side))],
      ['Killed in action', side => number(side.killed)],
      ['Transits', side => number(side.transits)],
      ['Run-throughs', side => number(side.runs)],
      ['Missing in action or left', side => number(side.missing)],
      ['Kills', side => number(side.kills)],
      ['Deaths', side => number(side.deaths)],
      ['Kills per death', kdText],
      ['PMCs killed', side => number(side.pmcKills)],
      ['Longest survival streak', side => number(side.longestStreak)],
    ];
    return h('table', { class: 'stats-table stats-sides' },
      h('caption', { class: 'visually-hidden' }, 'PMC and Scav numbers side by side'),
      h('thead', null, h('tr', null, h('th', { scope: 'col' }, h('span', { class: 'visually-hidden' }, 'Number')),
        h('th', { scope: 'col' }, 'PMC'), h('th', { scope: 'col' }, 'Scav'))),
      h('tbody', null, rows.map(([label, read]) => h('tr', null,
        h('th', { scope: 'row' }, label), h('td', null, read(pmc)), h('td', null, read(scav))))));
  }

  function since(history) {
    const current = history.at(-1);
    const before = history.at(-2);
    let body;
    if (!before) {
      body = h('p', { class: 'stats-none' }, 'This is the only import so far. Import again after playing to see what changed.');
    } else if (wasReset(before, current)) {
      body = h('p', { class: 'stats-none' }, 'The character was reset since the import before, so there is nothing to compare.');
    } else {
      const rows = changes(before, current);
      body = rows.length
        ? h('dl', { class: 'stats-changes' }, rows.map(([label, text]) => h('div', null, h('dt', null, label), h('dd', null, text))))
        : h('p', { class: 'stats-none' }, 'Nothing changed since the import before.');
    }
    return panel('stats-since', before ? `Since the import of ${formatDate(before.takenAt)}` : 'Since the last import', body);
  }

  function panel(className, title, ...children) {
    return h('section', { class: `stats-panel ${className}`, 'aria-label': title }, h('h2', null, title), children);
  }

  function importsTable(history) {
    const newestFirst = [...history].reverse();
    return h('details', {
      class: 'stats-imports', open: ui.allImports,
      ontoggle: event => { ui.allImports = event.target.open; },
    },
    h('summary', null, `Every import (${history.length})`),
    h('div', { class: 'stats-scroll' }, h('table', { class: 'stats-table' },
      h('caption', { class: 'visually-hidden' }, 'Every imported profile, newest first'),
      h('thead', null, h('tr', null, ['Numbers as of', 'Level', 'Experience', 'Survival without / with transits', 'K/D', '']
        .map(name => h('th', { scope: 'col' }, name || h('span', { class: 'visually-hidden' }, 'Remove'))))),
      h('tbody', null, newestFirst.map(entry => h('tr', null,
        h('th', { scope: 'row' }, formatDateTime(entry.takenAt)),
        h('td', null, entry.level === null ? '?' : String(entry.level)),
        h('td', null, number(entry.experience)),
        h('td', null, `${percent(survival(entry.pmc))} / ${percent(survivalWithTransits(entry.pmc))}`),
        h('td', null, kdText(entry.pmc)),
        h('td', null, removeButton(entry))))))));
  }

  function skills(list) {
    if (!list.length) return panel('stats-skills', 'Skills', h('p', { class: 'stats-none' }, 'No skill has any progress yet.'));
    return panel('stats-skills', 'Skills', h('ul', null, list.map(skill => {
      const level = Math.floor(skill.level);
      const elite = level >= SKILL_MAX;
      return h('li', null,
        h('span', { class: 'stats-skill-name' }, skill.name),
        h('strong', null, elite ? 'Elite' : String(level)),
        h('span', { class: 'stats-bar', title: elite ? null : `${Math.round((skill.level - level) * 100)}% to level ${level + 1}` },
          h('span', { style: { width: `${elite ? 100 : Math.round((skill.level - level) * 100)}%` } })));
    })));
  }

  function achievements(list) {
    const shown = ui.allAchievements ? list : list.slice(0, ACHIEVEMENTS_SHOWN);
    return panel('stats-achievements', `Achievements (${list.length})`,
      list.length
        ? h('ul', null, shown.map(item => h('li', null,
          h('span', { class: 'stats-achievement-name' }, item.name),
          h('span', { class: `stats-rarity ${RARITY[item.rarity] ? item.rarity : ''}` }, RARITY[item.rarity] ?? ''),
          h('span', { class: 'stats-when' }, formatDate(item.at)))))
        : h('p', { class: 'stats-none' }, 'No achievements yet.'),
      list.length > ACHIEVEMENTS_SHOWN
        ? h('button', {
          class: 'btn small', type: 'button', 'aria-expanded': ui.allAchievements,
          onclick: () => { ui.allAchievements = !ui.allAchievements; render(); },
        }, ui.allAchievements ? 'Show the newest only' : `Show all ${list.length}`)
        : null);
  }

  function raids(data) {
    const unknown = data.raids.some(row => row.unknown);
    const total = row => row.pmc + row.scav + row.unknown;
    const sum = key => data.raids.reduce((all, row) => all + row[key], 0);
    const line = (label, row, className) => h('tr', { class: className ?? null },
      h('th', { scope: 'row' }, label),
      h('td', null, number(row.pmc)),
      h('td', null, number(row.scav)),
      unknown ? h('td', null, number(row.unknown)) : null,
      h('td', null, number(total(row))),
      h('td', null, duration(row.minutes)));
    return panel('stats-raids', 'Raids per map',
      h('p', { class: 'stats-note' }, 'From the game logs'
        + (data.raidsSince ? `, since ${formatDate(data.raidsSince)}` : '')
        + '. The logs do not say who survived. Time counts the raids whose end the logs show.'),
      app.state.appState?.readLogs === false
        ? h('p', { class: 'stats-warning' }, icon('warning'), 'Reading the game logs is off in Settings, so new raids are not counted.')
        : null,
      data.raids.length
        ? h('div', { class: 'stats-scroll' }, h('table', { class: 'stats-table' },
          h('caption', { class: 'visually-hidden' }, 'Raids and time spent per map'),
          h('thead', null, h('tr', null, ['Map', 'PMC', 'Scav', unknown ? 'Side unknown' : null, 'Total', 'Time in raid']
            .filter(Boolean).map(name => h('th', { scope: 'col' }, name)))),
          h('tbody', null, data.raids.map(row => line(row.name, row))),
          h('tfoot', null, line('All maps',
            { pmc: sum('pmc'), scav: sum('scav'), unknown: sum('unknown'), minutes: sum('minutes') }))))
        : h('p', { class: 'stats-none' }, `No ${MODE_LABEL[mode()]} raids in the logs yet.`));
  }

  function message() {
    return h('p', { class: 'stats-message', role: 'alert', tabindex: '-1' }, icon('warning'), h('span', null, ui.message));
  }

  function render() {
    sizes?.disconnect();
    charts = [];
    if (!ui.data) {
      fill(page, ui.error
        ? errorState('The numbers could not be loaded', ui.error, () => { ui.error = null; render(); load(); })
        : loadingState('Loading…'));
      return;
    }
    const data = ui.data;
    const current = data.current;
    const head = h('header', { class: 'stats-head' },
      h('div', null,
        h('h1', { tabindex: '-1', dataset: { mainFocus: '' } }, 'Stats'),
        h('p', { class: 'stats-asof' }, current
          ? `${MODE_LABEL[mode()]} character. Numbers as of ${formatDateTime(current.takenAt)} (${age(current.takenAt)}).`
          : `${MODE_LABEL[mode()]} character.`)),
      current ? buttons() : null);
    const notices = [
      current && isStale(current.takenAt)
        ? h('p', { class: 'stats-warning', role: 'status' }, icon('warning'),
          'These numbers are more than a week old. Save your profile on tarkov.dev again and import it to bring them up to date.')
        : null,
      ui.ask ? question() : null,
      ui.message ? message() : null,
    ];
    if (!current) {
      fill(page, head, notices, emptyBlock(), raids(data));
      return;
    }
    const drawn = historyCharts(data.history);
    charts = drawn.filter(c => c.plot);
    fill(page, head, notices,
      overview(current),
      // three columns on a large screen; on a smaller one the third moves under the second
      h('div', { class: 'stats-columns' },
        h('div', { class: 'stats-column stats-numbers' },
          panel('stats-pmc-scav', 'PMC and Scav', sides(current)),
          since(data.history),
          raids(data)),
        h('div', { class: 'stats-column stats-trend' },
          panel('stats-history', 'History', drawn.map(c => c.figure), importsTable(data.history))),
        h('div', { class: 'stats-column stats-earned' },
          skills(current.skills),
          achievements(current.achievements))));
    for (const c of charts) {
      c.draw(Math.floor(c.plot.clientWidth)); // the real width at once, so no narrow chart shows first
      sizes?.observe(c.plot);
    }
  }

  // ---- a file dropped on the screen ----

  let over = 0;
  const hasFiles = event => Array.from(event.dataTransfer?.types ?? []).includes('Files');
  const drag = {
    dragenter(event) {
      if (!hasFiles(event)) return;
      event.preventDefault();
      over++;
      el.classList.add('dropping');
    },
    dragover(event) {
      if (!hasFiles(event)) return;
      event.preventDefault();
      event.dataTransfer.dropEffect = 'copy';
    },
    dragleave(event) {
      if (!hasFiles(event)) return;
      over = Math.max(0, over - 1);
      if (!over) el.classList.remove('dropping');
    },
    drop(event) {
      if (!hasFiles(event)) return;
      event.preventDefault();
      over = 0;
      el.classList.remove('dropping');
      const file = event.dataTransfer.files?.[0];
      if (file) dropped(file);
    },
  };
  const listen = on => {
    for (const [type, handler] of Object.entries(drag)) window[on ? 'addEventListener' : 'removeEventListener'](type, handler);
  };

  app.on('stats', reload);
  app.on('raid', reload);
  app.on('state', ({ state, previous }) => {
    if (!previous) return;
    const switched = previous.mode !== state.mode;
    if (switched) {
      // the other character: nothing shown so far belongs to it
      token++;
      ui.data = null;
      ui.error = null;
      ui.ask = null;
      ui.message = null;
    }
    // what the page itself says about the mode and about reading the logs
    if (ui.visible && (switched || previous.readLogs !== state.readLogs)) render();
    if (['mode', 'logsReadUntil', 'dataUpdated', 'readLogs'].some(key => previous[key] !== state[key])) reload();
  });

  return {
    el,
    place: () => 'Stats',
    restore() { this.show(); },
    scrollers: () => ({ page: el }),
    show() {
      if (!ui.visible) listen(true);
      ui.visible = true;
      render(); // the ages move on
      if (!ui.loaded || ui.stale) {
        ui.loaded = true;
        load();
      }
    },
    hide() {
      ui.visible = false;
      over = 0;
      el.classList.remove('dropping');
      listen(false);
    },
  };
}
