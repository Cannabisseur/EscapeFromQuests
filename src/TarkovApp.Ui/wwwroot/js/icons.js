// Small line icons drawn for this app (no game art), on a 24 x 24 grid.
import { s } from './dom.js';

// [path data, filled?]. Strokes are 2 units wide with square joints, to match the square look.
const ICONS = {
  quests: [['M6 3h12v18H6z'], ['M9 8h6M9 12h6M9 16h3']],
  maps: [['M12 21s-6-6.2-6-11a6 6 0 0 1 12 0c0 4.8-6 11-6 11z'], ['M12 8v4M10 10h4']],
  items: [['M3 8l9-5 9 5v8l-9 5-9-5z'], ['M3 8l9 5 9-5M12 13v8']],
  wiki: [['M12 6c-2-1.5-5-2-8-1.5v14c3-.5 6 0 8 1.5 2-1.5 5-2 8-1.5v-14c-3-.5-6 0-8 1.5z'], ['M12 6v14']],
  stats: [['M4 20h16'], ['M7 20v-7M12 20V5M17 20v-10']],
  settings: [['M12 8.5a3.5 3.5 0 1 0 0 7 3.5 3.5 0 0 0 0-7z'], ['M12 2v4M12 18v4M2 12h4M18 12h4M4.9 4.9l2.8 2.8M16.3 16.3l2.8 2.8M19.1 4.9l-2.8 2.8M7.7 16.3l-2.8 2.8']],
  story: [['M5 3h14v18H5z'], ['M12 7v6'], ['M11 16h2v2h-2z', true]],
  side: [['M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z'], ['M7.5 12.5l3 3 6-6.5']],
  operational: [['M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z'], ['M12 7v5l3.5 2']],
  search: [['M10.5 4a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13z'], ['M15.5 15.5L21 21']],
  close: [['M5 5l14 14M19 5L5 19']],
  check: [['M4 12.5l5 5L20 6.5']],
  up: [['M6 15l6-6 6 6']],
  down: [['M6 9l6 6 6-6']],
  back: [['M15 6l-6 6 6 6']],
  forward: [['M9 6l6 6-6 6']],
  list: [['M8 6h13M8 12h13M8 18h13'], ['M3 5h2v2H3zM3 11h2v2H3zM3 17h2v2H3z', true]],
  // quest types
  elimination: [['M12 5a7 7 0 1 0 0 14 7 7 0 0 0 0-14z'], ['M12 2v6M12 16v6M2 12h6M16 12h6']],
  find: [['M7 12V6a1.5 1.5 0 0 1 3 0v4V4a1.5 1.5 0 0 1 3 0v6V5a1.5 1.5 0 0 1 3 0v7V8a1.5 1.5 0 0 1 3 0v7a6 6 0 0 1-6 6c-3 0-4.5-1.5-6-4l-3-5c-.5-1.2 1.2-2.4 2.3-1z']],
  visit: [['M10.5 4a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13z'], ['M15.5 15.5L21 21']],
  plant: [['M12 3v12M7 10l5 5 5-5'], ['M4 20h16']],
  extract: [['M10 3h10v18H10'], ['M3 12h11M10 8l4 4-4 4']],
  handover: [['M4 8h13M13 4l4 4-4 4'], ['M20 16H7M11 12l-4 4 4 4']],
  build: [['M15 4a5 5 0 0 0-4.6 7L3 18.5 5.5 21l7.4-7.4A5 5 0 0 0 19.8 8l-3.3 3.3-3-.8-.8-3L16 4.2A5 5 0 0 0 15 4z']],
  skill: [['M4 20l5-6 4 3 7-9'], ['M14 8h6v6']],
  other: [['M12 3l9 9-9 9-9-9z']],
  mark: [['M12 11v10M8 21h8'], ['M12 6.5a2.2 2.2 0 1 0 0 4.4 2.2 2.2 0 0 0 0-4.4z', true], ['M7.5 13a6.3 6.3 0 0 1 0-9M16.5 13a6.3 6.3 0 0 0 0-9']],
  use: [['M12 3v9'], ['M7.5 6.3a8 8 0 1 0 9 0']],
  // map pins
  objective: [['M12 2l10 10-10 10L2 12z'], ['M12 8v5M12 16v.5']],
  transit: [['M4 8h14M14 4l4 4-4 4'], ['M20 16H6M10 12l-4 4 4 4']],
  btr: [['M3 15V10l3-3h11l4 4v4z'], ['M10 7V4h5v3M15 5h6'], ['M6 15a2 2 0 1 0 0 4 2 2 0 0 0 0-4zM12 15a2 2 0 1 0 0 4 2 2 0 0 0 0-4zM18 15a2 2 0 1 0 0 4 2 2 0 0 0 0-4z']],
  key: [['M8 10a4 4 0 1 0 0 8 4 4 0 0 0 0-8z'], ['M11 11l9-9M16 6l3 3M14 8l2 2']],
  boss: [['M12 3a8 8 0 0 0-5 14v4h10v-4a8 8 0 0 0-5-14z'], ['M8 11h2.5v2.5H8zM13.5 11H16v2.5h-2.5z', true], ['M10 21v-3M14 21v-3']],
  // interface
  layers: [['M12 4l9 5-9 5-9-5z'], ['M3 14l9 5 9-5']],
  position: [['M12 2l7 19-7-5-7 5z', true]],
  target: [['M12 6a6 6 0 1 0 0 12 6 6 0 0 0 0-12z'], ['M12 2v5M12 17v5M2 12h5M17 12h5']],
  external: [['M14 4h6v6M20 4l-9 9'], ['M18 14v6H4V6h6']],
  warning: [['M12 3l10 18H2z'], ['M12 10v5M12 18v.5']],
  info: [['M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z'], ['M12 11v6M12 7v.5']],
  lock: [['M5 11h14v10H5z'], ['M8 11V7a4 4 0 0 1 8 0v4']],
  plus: [['M12 5v14M5 12h14']],
  minus: [['M5 12h14']],
  refresh: [['M20 12a8 8 0 1 1-2.5-5.8'], ['M20 3v5h-5']],
  offline: [['M3 3l18 18'], ['M2 9c3-2.5 6.3-3.8 10-3.8 1 0 2 .1 3 .3M6 13c1.7-1.4 3.7-2.2 6-2.2M10 17a3 3 0 0 1 4 0'], ['M19 11c1-.6 2-1.3 3-2']],
  edit: [['M4 20h4L19 9l-4-4L4 16z'], ['M13 7l4 4']],
  question: [['M9 9a3 3 0 1 1 4.5 2.6c-1 .6-1.5 1.2-1.5 2.4v.5'], ['M11 17.5h2v2h-2z', true]],
  logfile: [['M5 3h9l5 5v13H5z'], ['M14 3v5h5M8 12h8M8 16h8']],
  eye: [['M2 12c2.8-4.7 6-7 10-7s7.2 2.3 10 7c-2.8 4.7-6 7-10 7s-7.2-2.3-10-7z'], ['M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z']],
  'eye-off': [['M2 12c2.8-4.7 6-7 10-7s7.2 2.3 10 7c-2.8 4.7-6 7-10 7s-7.2-2.3-10-7z'], ['M4 20L20 4']],
  camera: [['M3 7h4l2-3h6l2 3h4v13H3z'], ['M12 9.5a3.5 3.5 0 1 0 0 7 3.5 3.5 0 0 0 0-7z']],
  folder: [['M3 5h6l2 3h10v11H3z']],
  cross: [['M5 5l14 14M19 5L5 19']],
  hourglass: [['M6 3h12M6 21h12M7 3v3l5 6 5-6V3M7 21v-3l5-6 5 6v3']],
  menu: [['M4 7h16M4 12h16M4 17h16']],
  money: [['M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z'], ['M15 9h-4a1.7 1.7 0 0 0 0 3.4h2a1.7 1.7 0 0 1 0 3.4H9M12 6.5V9M12 15.8v1.7']],
  hideout: [['M3 11l9-8 9 8'], ['M5 10v11h14V10M9.5 21v-6h5v6']],
  choice: [['M12 21v-8L6 7M12 13l6-6'], ['M6 12V7h5M18 12V7h-5']],
  labels: [['M4 6h16M12 6v13']],
};

export function icon(name, { className = '', title } = {}) {
  const parts = ICONS[name] ?? ICONS.other;
  const svg = s('svg', {
    viewBox: '0 0 24 24',
    class: `icon ${className}`.trim(),
    'aria-hidden': title ? null : 'true',
    role: title ? 'img' : null,
    focusable: 'false',
  }, title ? s('title', {}, title) : null);
  for (const [d, filled] of parts) {
    svg.append(s('path', filled
      ? { d, fill: 'currentColor', stroke: 'none' }
      : { d, fill: 'none', stroke: 'currentColor', 'stroke-width': 2, 'stroke-linecap': 'square' }));
  }
  return svg;
}
