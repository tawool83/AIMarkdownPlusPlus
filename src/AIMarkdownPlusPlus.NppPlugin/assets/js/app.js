// 앱 틀: 탭 전환, 테마 적용, 오류 보고. Design Ref: §4.2, §4.3
// 본문 렌더링은 viewer.js(module-2), 채팅은 chat.js(2단계)가 맡는다.
import { on, post } from './bridge.js';
import './viewer.js';

const TABS = ['viewer', 'chat'];

const tabBar = document.getElementById('tab-bar');
const customCss = document.getElementById('custom-css');

let aiEnabled = false;
let activeTab = 'viewer';

function applyTheme(theme, css) {
  const dark = theme === 'dark';
  document.documentElement.dataset.theme = dark ? 'dark' : 'light';
  // 다크여도 인쇄(PDF)에는 라이트 하이라이팅을 쓴다.
  document.getElementById('hljs-light').media = dark ? 'print' : 'all';
  document.getElementById('hljs-dark').media = dark ? 'screen' : 'not all';
  customCss.textContent = typeof css === 'string' ? css : '';
}

function showTab(tab) {
  // AI가 꺼져 있으면 채팅 탭이 없으므로 항상 미리보기다.
  const previous = activeTab;
  activeTab = aiEnabled && TABS.includes(tab) ? tab : 'viewer';

  for (const name of TABS) {
    document.getElementById('tab-' + name).hidden = name !== activeTab;
  }
  // 숨겨져 있던 탭은 스크롤 위치를 다시 잡아야 한다 (viewer.js).
  if (previous !== activeTab) {
    window.dispatchEvent(new CustomEvent('aimdpp:tabshown', { detail: activeTab }));
  }
  for (const button of tabBar.querySelectorAll('.tab')) {
    button.classList.toggle('active', button.dataset.tab === activeTab);
  }
}

function applyConfig(config) {
  aiEnabled = config.aiEnabled === true;
  tabBar.hidden = !aiEnabled;
  showTab(config.activeTab);
}

tabBar.addEventListener('click', (event) => {
  const button = event.target.closest('.tab');
  if (!button || button.dataset.tab === activeTab) return;

  showTab(button.dataset.tab);
  post('app.tabChanged', { tab: activeTab });
});

window.addEventListener('error', (event) => {
  post('app.error', { message: event.message, source: event.filename || '', line: event.lineno || 0 });
});

window.addEventListener('unhandledrejection', (event) => {
  post('app.error', { message: String(event.reason), source: 'promise', line: 0 });
});

on('app.init', (payload) => {
  applyTheme(payload.theme, payload.customCss);
  applyConfig(payload);
  post('app.initialized', {
    theme: document.documentElement.dataset.theme,
    aiEnabled,
    activeTab,
  });
});

on('app.theme', (payload) => {
  applyTheme(payload.theme, payload.customCss);
});

on('app.config', (payload) => {
  applyConfig(payload);
});

post('app.ready', {});
