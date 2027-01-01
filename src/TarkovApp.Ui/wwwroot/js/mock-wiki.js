// The wiki.* methods for a plain browser. There is no second web view there: nothing is loaded from
// the wiki, the screen shows a placeholder where the page would be, and only the events are imitated.
//
//   ?wiki=offline   pages do not arrive
//   ?wiki=http      the wiki answers with an error page
//   ?wiki=refused   a link that leaves the wiki gets pressed on the page
//   ?wiki=follow    a link to another quest's page gets pressed on the page
const WIKI = 'https://escapefromtarkov.fandom.com/';
const ERRORS = {
  offline: 'The wiki could not be reached. Check the internet connection.',
  http: 'The wiki answered with an error (HTTP 503). The page is left as it came.',
};

export function createMockWiki({ emit, params, questsAt, linkedPage, delay = 250 }) {
  const scenario = params.get('wiki');
  const history = [];
  let at = -1;
  let state = null;
  let pressed = false;

  const report = () => emit('wiki.changed', {
    ...state,
    canGoBack: at > 0,
    canGoForward: at < history.length - 1,
  });

  // `own` is false when the page was reached from the page itself (a link, back, forward)
  function load(url, own) {
    state = { url, title: state?.title ?? '', loading: true, error: null, questIds: own ? [] : questsAt(url) };
    setTimeout(report, 0);
    setTimeout(() => {
      if (state.url !== url) return;
      const name = decodeURIComponent(url.split('/wiki/')[1] ?? 'Wiki').replaceAll('_', ' ');
      state = { ...state, title: scenario in ERRORS ? '' : `${name} (mock)`, loading: false, error: ERRORS[scenario] ?? null };
      report();
      if (pressed || !state) return;
      if (scenario === 'refused') {
        pressed = true;
        emit('wiki.refused');
      } else if (scenario === 'follow') {
        const next = linkedPage(url);
        pressed = true;
        if (next) setTimeout(() => open(next, false), delay * 4);
      }
    }, delay);
  }

  function open(url, own) {
    history.splice(at + 1);
    history.push(url);
    at = history.length - 1;
    load(url, own);
  }

  const area = ({ x, y, width, height }) => {
    for (const [name, value] of Object.entries({ x, y, width, height })) {
      if (!Number.isFinite(value)) throw new Error(`"${name}" must be a number.`);
    }
  };

  const methods = {
    'wiki.show': args => {
      if (typeof args.url !== 'string' || !args.url.startsWith(WIKI)) throw new Error('That is not a page of the wiki.');
      area(args);
      if (args.url !== state?.url) open(args.url, true);
      else setTimeout(report, 0);
      return null;
    },
    'wiki.move': args => {
      area(args);
      return null;
    },
    'wiki.hide': () => null,
    'wiki.go': ({ action }) => {
      if (!['back', 'forward', 'reload'].includes(action)) throw new Error('The wiki view can only go back, go forward or reload.');
      if (action === 'back' && at > 0) load(history[at -= 1], false);
      else if (action === 'forward' && at < history.length - 1) load(history[at += 1], false);
      else if (action === 'reload' && state) load(state.url, true);
      return null;
    },
  };

  // what the screen asked of the view, to look at from the browser's console
  const calls = (globalThis.wikiCalls = []);
  return Object.fromEntries(Object.entries(methods).map(([name, method]) => [name, args => {
    calls.push([name, args]);
    return method(args);
  }]));
}
