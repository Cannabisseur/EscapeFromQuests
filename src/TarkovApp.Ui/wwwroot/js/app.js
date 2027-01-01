// What every screen shares: the connection to the app, the app's state and a small event bus.

export function createApp(transport) {
  const state = { about: null, appState: null, update: null, position: null, suggestions: [], mapNames: new Map() };
  const listeners = new Map();

  const emit = (name, value) => {
    for (const listener of listeners.get(name) ?? []) listener(value);
  };

  // what the player has typed and not saved yet: asked before a restart
  const unsaved = new Set();

  const app = {
    state,
    holdsUnsaved: check => unsaved.add(check),
    hasUnsaved: () => [...unsaved].some(check => check()),
    setUpdate(next) {
      state.update = next;
      emit('update', next);
    },
    mock: transport.kind === 'mock',
    call: (method, params, options) => transport.request(method, params, options),
    on(name, listener) {
      if (!listeners.has(name)) listeners.set(name, new Set());
      listeners.get(name).add(listener);
      return () => listeners.get(name).delete(listener);
    },
    emit,
    setAppState(next) {
      const previous = state.appState;
      state.appState = next;
      if (!next.raid) state.position = null;
      emit('state', { state: next, previous });
    },
    /** Suggested completions the user has not set aside; the app remembers which. */
    visibleSuggestions: () => state.suggestions,
    async refreshSuggestions() {
      try {
        await handOverDismissals();
        state.suggestions = await app.call('quests.suggestions');
      } catch {
        state.suggestions = [];
      }
      emit('suggestions', app.visibleSuggestions());
    },
    async dismissSuggestion(id) {
      state.suggestions = state.suggestions.filter(item => item.id !== id); // gone at once
      emit('suggestions', app.visibleSuggestions());
      try {
        state.suggestions = await app.call('quests.dismissSuggestion', { id });
        emit('suggestions', app.visibleSuggestions());
      } catch (error) {
        app.toast(`Not saved: ${error.message}`, { kind: 'error' });
        await app.refreshSuggestions();
      }
    },
    async refreshMapNames() {
      try {
        const list = await app.call('maps.list');
        state.mapNames = new Map(list.map(entry => [entry.map, entry.name]));
        emit('map-names', state.mapNames);
      } catch {
        /* names are cosmetic here; the maps screen reports its own errors */
      }
    },
    toast: () => {}, // replaced by the frame
  };

  // "Not now" used to be remembered by the page: give those to the app once.
  async function handOverDismissals() {
    const old = recall('dismissed-suggestions', []);
    if (!old.length) return;
    const results = await Promise.allSettled(old.map(id => app.call('quests.dismissSuggestion', { id })));
    remember('dismissed-suggestions', old.filter((_, i) => results[i].status !== 'fulfilled'));
  }

  transport.on('state.changed', next => app.setAppState(next));
  transport.on('update.changed', next => app.setUpdate(next));
  transport.on('raid.changed', raid => {
    if (state.appState) app.setAppState({ ...state.appState, raid: raid ?? null });
    emit('raid', raid ?? null);
  });
  transport.on('position.changed', position => {
    state.position = position;
    emit('position', position);
  });
  transport.on('quests.changed', () => emit('quests'));
  transport.on('taskscreen.read', read => emit('taskscreen', read));
  transport.on('items.changed', () => emit('items'));
  transport.on('story.changed', () => emit('story'));
  transport.on('stats.changed', () => emit('stats'));
  for (const name of ['wiki.changed', 'wiki.refused', 'wiki.key', 'guide.changed', 'spot.offer']) transport.on(name, data => emit(name, data));

  return app;
}

/** Remembered choices (sorting, filters). Losing them is harmless, so every access is guarded. */
export function remember(key, value) {
  try {
    localStorage.setItem(`tc.${key}`, JSON.stringify(value));
  } catch {
    /* storage may be off */
  }
}

export function recall(key, fallback) {
  try {
    const stored = localStorage.getItem(`tc.${key}`);
    return stored === null ? fallback : JSON.parse(stored);
  } catch {
    return fallback;
  }
}
