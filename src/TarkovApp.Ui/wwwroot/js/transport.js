// Messages between the interface and the app (docs/CONTRACT.md). Inside the app they travel through
// WebView2 postMessage. In a plain browser there is no window.chrome.webview, and the mock answers.
// The mock is never a fallback inside the app.

const TIMEOUT_MS = 30000;

function webViewTransport(webview) {
  let nextId = 1;
  const pending = new Map();
  const listeners = new Map();

  webview.addEventListener('message', event => {
    let message = event.data;
    if (typeof message === 'string') {
      try {
        message = JSON.parse(message);
      } catch {
        return;
      }
    }
    if (!message || typeof message !== 'object') return;
    if (typeof message.event === 'string') {
      for (const listener of listeners.get(message.event) ?? []) listener(message.data);
      return;
    }
    const waiting = pending.get(message.id);
    if (!waiting) return;
    pending.delete(message.id);
    clearTimeout(waiting.timer);
    if (message.error) waiting.reject(new Error(message.error.message ?? 'The app reported an error.'));
    else waiting.resolve(message.result);
  });

  return {
    kind: 'app',
    // `untimed` is for what waits on the player, such as a dialog.
    request(method, params = {}, { untimed = false } = {}) {
      const id = nextId++;
      return new Promise((resolve, reject) => {
        const timer = untimed ? null : setTimeout(() => {
          pending.delete(id);
          reject(new Error('The app did not answer in time.'));
        }, TIMEOUT_MS);
        pending.set(id, { resolve, reject, timer });
        webview.postMessage({ id, method, params });
      });
    },
    on(event, listener) {
      if (!listeners.has(event)) listeners.set(event, new Set());
      listeners.get(event).add(listener);
      return () => listeners.get(event).delete(listener);
    },
  };
}

export async function createTransport() {
  const webview = window.chrome?.webview;
  if (webview) return webViewTransport(webview);
  const { createMockTransport } = await import('./mock-transport.js');
  return createMockTransport({ params: new URLSearchParams(window.location.search) });
}
