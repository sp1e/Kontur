// The page side of the host protocol. Outbound edits made during a drag are coalesced to one
// message per animation frame per key, so a 1000 Hz mouse cannot flood the host.

const handlers = new Map();
const pending = new Map();
let frame = 0;

const webview = window.chrome && window.chrome.webview;

export const hosted = Boolean(webview);

export function on(type, fn) {
  if (!handlers.has(type)) handlers.set(type, []);
  handlers.get(type).push(fn);
}

function dispatch(msg) {
  const list = handlers.get(msg.type) || [];
  for (const fn of list) fn(msg);
}

export function send(msg) {
  if (webview) webview.postMessage(msg);
  else if (window.konturMock) window.konturMock(msg, dispatch);
}

/** Latest-wins send for continuous gestures. `key` identifies what is being dragged. */
export function sendLive(key, msg) {
  pending.set(key, msg);
  if (!frame) {
    frame = requestAnimationFrame(() => {
      frame = 0;
      for (const m of pending.values()) send(m);
      pending.clear();
    });
  }
}

/** Flush anything queued so a pointer-up lands after the last move. */
export function flush() {
  if (frame) cancelAnimationFrame(frame);
  frame = 0;
  for (const m of pending.values()) send(m);
  pending.clear();
}

export function sendFiles(files) {
  if (webview && files && files.length) webview.postMessageWithAdditionalObjects({ type: 'drop' }, files);
}

if (webview) {
  webview.addEventListener('message', e => dispatch(e.data));
}
