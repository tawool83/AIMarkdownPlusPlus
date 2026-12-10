// Design Ref: §4.1 - 호스트(C#)와 웹은 { type, payload } 메시지 하나로만 통신한다.

const handlers = new Map();
const webview = window.chrome && window.chrome.webview;

/** 호스트가 보내는 type의 처리기를 등록한다. type 하나에 처리기는 하나다. */
export function on(type, handler) {
  if (handlers.has(type)) {
    throw new Error('Handler already registered: ' + type);
  }
  handlers.set(type, handler);
}

/** 호스트로 메시지를 보낸다. */
export function post(type, payload) {
  if (!webview) return;
  webview.postMessage({ type: type, payload: payload === undefined ? {} : payload });
}

if (webview) {
  webview.addEventListener('message', (event) => {
    const message = event.data;
    if (!message || typeof message.type !== 'string') return;

    const handler = handlers.get(message.type);
    if (!handler) return;

    try {
      handler(message.payload || {});
    } catch (error) {
      post('app.error', { message: String(error), source: 'handler:' + message.type, line: 0 });
    }
  });
}
