// 채팅 페이지: 작업 폴더의 상태 표시와 입력창.
// Design Ref: workspace-chat §4.4, §5.1 - 로직은 호스트(C#)에 두고 여기서는 화면 조작만 한다.
// 대화(보내기, 답변 표시)는 C 단계에서 추가한다.
import { on, post } from './bridge.js';

const workspace = document.getElementById('workspace');
const notice = document.getElementById('notice');
const noticeText = document.getElementById('notice-text');
const empty = document.getElementById('empty');

function element(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function button(text, type) {
  const node = element('button', 'link-button', text);
  node.type = 'button';
  node.addEventListener('click', () => post(type, {}));
  return node;
}

function countText(payload) {
  if (payload.scanning) return '파일을 세는 중...';
  if (payload.documentCount === null || payload.documentCount === undefined) return '파일 수를 알 수 없음';
  if (payload.truncated) return '파일 20,000개 이상';
  return '문서 ' + payload.documentCount + '개 · 전체 파일 ' + payload.fileCount + '개';
}

function renderWorkspace(payload) {
  const state = payload.state;
  workspace.textContent = '';
  workspace.dataset.state = state;

  if (state === 'ok') {
    const title = element('div', 'workspace-title');
    title.append(element('span', 'folder-icon'), element('span', 'workspace-name', payload.name));
    const actions = element('span', 'workspace-actions');
    actions.append(button('폴더 창에서 보기', 'chat.revealWorkspace'), button('변경', 'chat.pickWorkspace'));
    title.append(actions);

    const path = element('div', 'workspace-path', payload.path);
    path.title = payload.path;
    workspace.append(title, path, element('div', 'workspace-count', countText(payload)));
    empty.textContent = '작업 폴더가 준비됐습니다.';
    return;
  }

  if (state === 'missing') {
    const message = element('div', 'workspace-problem', '폴더를 찾을 수 없습니다: ' + payload.path);
    message.title = payload.path;
    workspace.append(message, button('다시 지정', 'chat.pickWorkspace'));
    empty.textContent = '';
    return;
  }

  workspace.append(
    element('div', 'workspace-intro', '작업 폴더를 지정하면 그 폴더의 문서를 상대로 대화할 수 있습니다.'),
    button('작업 폴더 지정', 'chat.pickWorkspace'));
  empty.textContent = '';
}

on('chat.workspace', (payload) => {
  renderWorkspace(payload);
  post('chat.rendered', {
    state: workspace.dataset.state,
    scanning: payload.scanning === true,
    documentCount: typeof payload.documentCount === 'number' ? payload.documentCount : null,
  });
});

on('chat.notice', (payload) => {
  noticeText.textContent = payload.text || '';
  notice.dataset.kind = payload.kind === 'error' ? 'error' : 'info';
  notice.hidden = !payload.text;
});

document.getElementById('notice-close').addEventListener('click', () => {
  notice.hidden = true;
});
