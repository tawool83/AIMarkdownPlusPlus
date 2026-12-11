// 두 페이지(미리보기, 채팅)의 공통 틀: 준비 알림, 테마 적용, 오류 보고.
// Design Ref: workspace-chat §4.2 - app.* 메시지는 페이지가 자기 패널의 호스트와 주고받는다.
import { on, post } from './bridge.js';
import { translate, useLanguage } from './i18n.js';

function applyTheme(theme) {
  const dark = theme === 'dark';
  document.documentElement.dataset.theme = dark ? 'dark' : 'light';

  // 코드 하이라이팅 색. 다크여도 인쇄(PDF)에는 라이트를 쓴다. 이 스타일이 없는 페이지도 있다.
  const light = document.getElementById('hljs-light');
  const darkSheet = document.getElementById('hljs-dark');
  if (light) light.media = dark ? 'print' : 'all';
  if (darkSheet) darkSheet.media = dark ? 'screen' : 'not all';
}

/**
 * 페이지의 처리기를 모두 등록한 뒤에 부른다.
 * app.ready를 보내면 호스트가 app.init과 그동안 쌓아 둔 메시지를 보내기 시작한다.
 */
export function start() {
  window.addEventListener('error', (event) => {
    post('app.error', { message: event.message, source: event.filename || '', line: event.lineno || 0 });
  });

  window.addEventListener('unhandledrejection', (event) => {
    post('app.error', { message: String(event.reason), source: 'promise', line: 0 });
  });

  on('app.init', (payload) => {
    // 언어를 테마보다 먼저 정한다. HTML에 적어 둔 고정 글은 여기서 한 번 바꾼다.
    // 뒤에 만드는 글은 각 페이지가 i18n의 t()로 넣는다.
    useLanguage(payload.language);
    translate();
    applyTheme(payload.theme);
    document.documentElement.dataset.panel = payload.panel || '';
    post('app.initialized', {
      panel: payload.panel || '',
      theme: document.documentElement.dataset.theme,
    });
  });

  on('app.theme', (payload) => {
    applyTheme(payload.theme);
  });

  post('app.ready', {});
}
