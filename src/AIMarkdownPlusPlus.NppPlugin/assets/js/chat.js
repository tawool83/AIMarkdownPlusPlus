// 채팅 페이지: 작업 폴더의 상태, 대화 목록, 입력창.
// Design Ref: workspace-chat §4.4, §5.1, §14.10, §14.11 - 로직은 호스트(C#)에 두고 여기서는 화면 조작만 한다.
// 웹은 네트워크에 나가지 않는다. 질문은 호스트로 보내고, 답은 호스트가 그린 HTML로 흘려보내 준다.
// 답 안의 이미지는 불러오지 않는다(AI가 만든 주소로 내용이 새는 것을 막는다). 링크는 호스트가 기본 브라우저로 연다.
import { on, post } from './bridge.js';
import { codeButton, enhanceCodeBlocks, flash, toFragment } from './content.js';
import { t } from './i18n.js';

const RESULT_MS = 1500;

const workspace = document.getElementById('workspace');
const notice = document.getElementById('notice');
const noticeText = document.getElementById('notice-text');
const empty = document.getElementById('empty');
const messages = document.getElementById('messages');
const turns = document.getElementById('turns');
const setup = document.getElementById('setup');
const setupText = document.getElementById('setup-text');
const input = document.getElementById('input');
const send = document.getElementById('send');
const hint = document.getElementById('send-hint');
const newChat = document.getElementById('new-chat');
const history = document.getElementById('history');
const conversationList = document.getElementById('conversation-list');
const deleteChat = document.getElementById('delete-chat');
const attachDocument = document.getElementById('attach-document');
const attachSelection = document.getElementById('attach-selection');

// 이 작업 폴더의 대화 목록과 지금 대화. 호스트가 보내 준다.
let conversations = { items: [], currentId: null };

// 호스트가 마지막으로 알려 준 상태. 호스트가 기준이고 여기는 사본이다.
let chat = { ready: null, reason: null, provider: null, model: null, busy: false };
let lastWorkspace = { scanning: false, documentCount: null };
// 보내기를 누른 뒤 호스트의 답(chat.state)을 기다리는 중. 두 번 보내지 않게 한다.
let waitingForHost = false;
// 답마다 도구 호출 목록. 말풍선은 다시 그려도 이것은 남는다. Design Ref: workspace-chat §15.4
const toolsByTurn = new Map();
// 펼쳐 둔 도구 목록. 다시 그려도 펼친 채로 둔다.
const openTools = new Set();
const TOOL_ICONS = { list_files: '📂', search_text: '🔎', read_file: '📄' };
let workspaceHint = '';

const REASONS = {
  'no-provider': 'AI 공급자를 설정해 주세요.',
  'no-key': 'API 키를 입력해 주세요.',
  'bad-key': '저장된 API 키를 이 PC에서 풀 수 없습니다. 설정에서 키를 다시 입력해 주세요.',
  'no-model': '모델을 설정해 주세요. 설정의 [연결 확인]으로 목록에서 고를 수 있습니다.',
  'bad-endpoint': 'OpenAI 호환 엔드포인트 주소가 올바르지 않습니다. 설정에서 확인해 주세요.',
};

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

// ── 작업 폴더 ────────────────────────────────────────────────────────────

function countText(payload) {
  if (payload.scanning) return t('파일을 세는 중...');
  if (payload.documentCount === null || payload.documentCount === undefined) return t('파일 수를 알 수 없음');
  if (payload.truncated) return t('파일 20,000개 이상');
  return t('문서 {0}개 · 전체 파일 {1}개', payload.documentCount, payload.fileCount);
}

function renderWorkspace(payload) {
  const state = payload.state;
  workspace.textContent = '';
  workspace.dataset.state = state;

  if (state === 'ok') {
    const title = element('div', 'workspace-title');
    title.append(element('span', 'folder-icon'), element('span', 'workspace-name', payload.name));
    const actions = element('span', 'workspace-actions');
    actions.append(button(t('폴더 창에서 보기'), 'chat.revealWorkspace'), button(t('변경'), 'chat.pickWorkspace'));
    title.append(actions);

    const path = element('div', 'workspace-path', payload.path);
    path.title = payload.path;
    workspace.append(title, path, element('div', 'workspace-count', countText(payload)));
    workspaceHint = t('작업 폴더가 준비됐습니다.');
    return;
  }

  if (state === 'missing') {
    const message = element('div', 'workspace-problem', t('폴더를 찾을 수 없습니다: {0}', payload.path));
    message.title = payload.path;
    workspace.append(message, button(t('다시 지정'), 'chat.pickWorkspace'));
    workspaceHint = '';
    return;
  }

  workspace.append(
    element('div', 'workspace-intro', t('작업 폴더를 지정하면 그 폴더의 문서를 상대로 대화할 수 있습니다.')),
    button(t('작업 폴더 지정'), 'chat.pickWorkspace'));
  workspaceHint = '';
}

// ── 대화 ─────────────────────────────────────────────────────────────────

/** 맨 아래를 보고 있을 때만 새 글을 따라 내려간다. 위로 올려 읽는 중이면 그대로 둔다. */
function keepAtBottom(change) {
  const atBottom = messages.scrollHeight - messages.scrollTop - messages.clientHeight < 24;
  change();
  if (atBottom) messages.scrollTop = messages.scrollHeight;
}

function statusOf(turn, thinking) {
  switch (turn.state) {
    case 'streaming':
      if (turn.html || turn.text) return '';
      return thinking ? t('생각하는 중...') : t('답변을 기다리는 중...');
    case 'max-tokens':
      return t('답변이 길어 중간에 끊겼습니다.');
    case 'refused':
      return t('모델이 이 요청에 답하지 않았습니다.');
    case 'cancelled':
      return t('중단됨');
    case 'error':
      return turn.error || t('요청을 처리하지 못했습니다.');
    default:
      return turn.toolLimit || '';
  }
}

function canRetry(state) {
  return state === 'error' || state === 'cancelled' || state === 'refused';
}

/**
 * 답의 이미지는 불러오지 않는다. 대체 문구만 남긴다.
 * 문서 내용이 섞인 주소를 AI가 만들게 되면(문서에 심어 둔 지시 등) 이미지 요청으로 밖에 새기 때문이다.
 */
function blockImages(root) {
  for (const img of root.querySelectorAll('img')) {
    const src = img.getAttribute('src') || '';
    if (/^data:/i.test(src)) continue;
    img.removeAttribute('src');
    img.removeAttribute('srcset');
    img.dataset.blocked = '';
    img.title = t('채팅에서는 이미지를 불러오지 않습니다') + (src ? ': ' + src : '');
    if (!img.getAttribute('alt')) img.alt = t('이미지 (표시 안 함)');
  }
}

/** 코드 블록의 버튼 셋. 웹은 순번만 보내고, 넣을 글은 호스트가 가진 목록에서 꺼낸다. Design Ref: §14.9 */
function codeActions(turnId) {
  return (toolbar, block) => {
    const index = Number(block.code.dataset.code);
    if (!Number.isInteger(index)) return;
    for (const [mode, label] of [['copy', '복사'], ['insert', '삽입'], ['replace', '교체']]) {
      const action = codeButton(t(label), () => post('chat.code', { id: turnId, block: index, mode }));
      action.dataset.mode = mode;
      action.dataset.block = String(index);
      action.title = mode === 'insert' ? t('에디터의 커서 위치에 넣습니다')
        : mode === 'replace' ? t('에디터에서 선택한 영역을 바꿉니다') : '';
      toolbar.appendChild(action);
    }
  };
}

/** 답의 HTML을 붙인다. 받는 중에는 코드 버튼을 달지 않는다(끝난 답의 코드만 넣을 수 있다). */
function renderAnswer(container, turn) {
  const fragment = toFragment(turn.html || '');
  blockImages(fragment);
  const actions = turn.state === 'streaming' ? null : codeActions(turn.id);
  const code = enhanceCodeBlocks(fragment, actions);
  container.replaceChildren(fragment);
  container.dataset.codeBlocks = String(code.total);
  container.dataset.highlighted = String(code.highlighted);
}

/** 답이 부른 도구들. 접혀 있고, 근거(파일:줄)를 누르면 Notepad++에서 연다. 경로는 호스트가 가진 기록에서 꺼낸다. */
function renderTools(turnId) {
  const calls = (toolsByTurn.get(turnId) || []).filter(Boolean);
  if (calls.length === 0) return null;

  const box = element('details', 'turn-tools');
  box.open = openTools.has(turnId);
  box.addEventListener('toggle', () => {
    if (box.open) openTools.add(turnId); else openTools.delete(turnId);
  });
  const errors = calls.filter((call) => call.error).length;
  box.append(element('summary', null,
    t('도구 {0}번', calls.length) + (errors > 0 ? t(' · 실패 {0}', errors) : '')));

  const list = element('ol', 'tool-list');
  (toolsByTurn.get(turnId) || []).forEach((call, index) => {
    if (!call) return;
    const item = element('li', 'tool-call' + (call.error ? ' problem' : ''));
    item.append(element('span', 'tool-name', (TOOL_ICONS[call.name] || '🔧') + ' ' + call.name));
    item.append(element('span', 'tool-summary', ' ' + (call.summary || '')));
    if ((call.refs || []).length > 0) {
      const refs = element('div', 'tool-refs');
      call.refs.forEach((ref, refIndex) => {
        const link = element('button', 'tool-ref', ref.label);
        link.type = 'button';
        link.title = t('Notepad++에서 열기');
        link.dataset.index = String(index);
        link.dataset.ref = String(refIndex);
        refs.append(link);
      });
      item.append(refs);
    }
    list.append(item);
  });
  box.append(list);
  return box;
}

// 값은 사전의 열쇠다. 화면에 넣을 때 t()를 거친다.
const CHANGE_STATES = { pending: '', applied: '적용함', rejected: '거절함', failed: '적용 못 함', reverted: '되돌림' };

/** 다시 적용할 수 있는 상태. */
function canApply(state) {
  return state === 'pending' || state === 'failed' || state === 'reverted';
}

/** 비교 글 한 줄에 색을 입힌다. 글은 textContent로만 넣는다. */
function diffLine(line) {
  const kind = line.startsWith('@@') ? 'hunk' : line.startsWith('+') ? 'add' : line.startsWith('-') ? 'del' : 'same';
  return element('span', 'diff-' + kind, line + '\n');
}

function proposalButton(text, action, callIndex, fileIndex) {
  const control = element('button', 'proposal-button', text);
  control.type = 'button';
  control.dataset.proposalAction = action;
  control.dataset.index = String(callIndex);
  control.dataset.file = String(fileIndex);
  return control;
}

/**
 * 답이 낸 변경안. 파일마다 [적용] [거절] [비교]와 접힌 미리 보기. 쓰는 것은 호스트가 버튼을 받은 뒤에만 한다.
 * Design Ref: workspace-chat §15.6
 */
function renderProposals(turnId) {
  const calls = toolsByTurn.get(turnId) || [];
  const box = element('div', 'proposals');
  calls.forEach((call, callIndex) => {
    if (!call || !call.proposal) return;
    const proposal = call.proposal;
    const open = proposal.files.some((file) => canApply(file.state));
    const undecided = proposal.files.some((file) => file.state === 'pending' || file.state === 'failed');
    const applied = proposal.files.some((file) => file.state === 'applied');
    const card = element('div', 'proposal');

    const head = element('div', 'proposal-head');
    head.append(element('span', 'proposal-title', t('📝 변경안 · 파일 {0}개', proposal.files.length)));
    if (open) {
      head.append(proposalButton(t('모두 적용'), 'apply', callIndex, -1));
      if (undecided) head.append(proposalButton(t('모두 거절'), 'reject', callIndex, -1));
    }
    if (applied) head.append(proposalButton(t('되돌리기'), 'revert', callIndex, -1));
    head.append(proposalButton(t('비교'), 'diff', callIndex, -1));
    card.append(head);
    if (proposal.summary) card.append(element('div', 'proposal-summary', proposal.summary));

    const list = element('ul', 'proposal-files');
    proposal.files.forEach((file, fileIndex) => {
      const item = element('li', 'proposal-file');
      item.dataset.state = file.state;
      const row = element('div', 'proposal-row');
      row.append(element('span', 'proposal-path', file.path));
      if (file.created) row.append(element('span', 'proposal-new', t('새 파일')));
      row.append(element('span', 'proposal-count', '+' + file.added + ' −' + file.removed));
      if (CHANGE_STATES[file.state]) row.append(element('span', 'proposal-state', t(CHANGE_STATES[file.state])));
      if (canApply(file.state)) {
        row.append(proposalButton(t(file.state === 'pending' ? '적용' : '다시 적용'), 'apply', callIndex, fileIndex));
      }
      if (file.state === 'pending' || file.state === 'failed') {
        row.append(proposalButton(t('거절'), 'reject', callIndex, fileIndex));
      }
      row.append(proposalButton(t('비교'), 'diff', callIndex, fileIndex));
      item.append(row);
      // 실패한 까닭, 되돌리지 못한 까닭("적용함 · ...")을 보인다.
      if ((file.state === 'failed' || (file.state === 'applied' && file.message.indexOf(' · ') > 0)) && file.message) {
        item.append(element('div', 'proposal-message', file.message));
      }

      const preview = element('details', 'proposal-preview');
      preview.append(element('summary', null, t('미리 보기')));
      const pre = element('pre', 'diff');
      for (const line of (file.preview || '').split('\n')) pre.append(diffLine(line));
      if (file.truncated) pre.append(element('span', 'diff-more', t('… 나머지는 [비교]로 봅니다.\n')));
      preview.append(pre);
      item.append(preview);
      list.append(item);
    });
    card.append(list);
    box.append(card);
  });
  return box.children.length > 0 ? box : null;
}

/** 말풍선 하나를 그린다. 질문은 글자 그대로, 답은 호스트가 그린 HTML(원시 HTML은 꺼져 있다)로 보여준다. */
function renderTurn(node, turn, thinking, isLast) {
  node.className = 'turn ' + (turn.role === 'user' ? 'user' : 'assistant');
  node.dataset.id = turn.id;
  node.dataset.state = turn.state;
  node.textContent = '';

  if (turn.role === 'user') {
    if (turn.text) node.append(element('div', 'turn-text', turn.text));
    // 붙인 내용은 보이지 않고 이름과 줄 수만 보인다.
    for (const attachment of turn.attachments || []) {
      if (attachment.kind === 'changes') {
        // 변경안을 적용·거절한 결과를 이 질문과 함께 AI에게 알렸다.
        node.append(element('div', 'turn-attachment', t('🔁 변경안 결과를 함께 보냄')));
        continue;
      }
      const label = (attachment.kind === 'selection' ? t('선택 영역 · ') : '') +
        t('{0} ({1}줄)', attachment.name, attachment.lines);
      node.append(element('div', 'turn-attachment', '📎 ' + label));
    }
  } else {
    const tools = renderTools(turn.id);
    if (tools) node.append(tools);
  }
  if (turn.role !== 'user' && turn.html) {
    const body = element('div', 'turn-text markdown');
    renderAnswer(body, turn);
    node.append(body);
  }
  if (turn.role !== 'user') {
    const proposals = renderProposals(turn.id);
    if (proposals) node.append(proposals);
  }

  const status = statusOf(turn, thinking);
  if (status) {
    const line = element('div', 'turn-status', status);
    if (turn.state === 'error') line.classList.add('problem');
    node.append(line);
  }
  if (turn.role !== 'user' && isLast !== false) {
    if (canRetry(turn.state)) {
      const retry = button(t('다시 시도'), 'chat.retry');
      retry.classList.add('retry');
      node.append(retry);
    } else if (turn.state === 'max-tokens') {
      const more = button(t('이어서'), 'chat.continue');
      more.classList.add('retry');
      node.append(more);
    } else if (turn.toolLimit) {
      // 도구 호출 상한에 닿아 멈췄다. 계속할지 사용자가 정한다. Design Ref: workspace-chat §15.7
      const more = button(t('계속'), 'chat.continueTools');
      more.classList.add('retry');
      node.append(more);
    }
  }
}

function findTurn(id) {
  for (const node of turns.children) {
    if (node.dataset.id === id) return node;
  }
  return null;
}

function addTurn(turn, isLast) {
  // 다시 시도와 이어서는 마지막 답에서만 한다.
  for (const old of turns.querySelectorAll('.retry')) old.remove();

  const node = element('div');
  renderTurn(node, turn, false, isLast);
  turns.append(node);
}

function refreshEmpty() {
  empty.hidden = turns.children.length > 0;
  empty.textContent = chat.ready ? (workspaceHint ? workspaceHint + ' ' : '') + t('무엇이든 물어보세요.') : workspaceHint;
  refreshHistory();
}

function shortTime(iso) {
  const time = new Date(iso);
  if (Number.isNaN(time.getTime())) return '';
  const pad = (n) => String(n).padStart(2, '0');
  return (time.getMonth() + 1) + '/' + time.getDate() + ' ' + pad(time.getHours()) + ':' + pad(time.getMinutes());
}

/** 대화 목록. 지금 대화가 아직 기록에 없으면(새 대화) 맨 위에 "새 대화"로 보인다. */
function refreshHistory() {
  const items = conversations.items || [];
  const hasTurns = turns.children.length > 0;
  const saved = items.some((item) => item.id === conversations.currentId);

  conversationList.textContent = '';
  if (!saved) {
    const option = element('option', null, t('새 대화'));
    option.value = conversations.currentId || '';
    conversationList.append(option);
  }
  for (const item of items) {
    const option = element('option', null, item.title + '  ·  ' + shortTime(item.updatedAt));
    option.value = item.id;
    conversationList.append(option);
  }
  conversationList.value = conversations.currentId || '';

  history.hidden = items.length === 0 && !hasTurns;
  newChat.disabled = !hasTurns;
  deleteChat.disabled = !saved;
}

// ── 자주 쓰는 작업 (Design Ref: workspace-chat §15.7, FR-29) ──────────────
const quickTasks = document.getElementById('quick-tasks');
const QUICK_TASKS = [
  ['중복 내용 찾기', '작업 폴더의 문서들에서 내용이 겹치거나 중복된 부분을 찾아 파일과 줄로 알려 줘. 고치지는 말고 목록과 어떻게 합치면 좋을지만.'],
  ['오타와 맞춤법', '작업 폴더의 문서에서 오타와 맞춤법 오류를 찾아 고치는 변경안을 만들어 줘. 뜻이 바뀌는 수정은 하지 마.'],
  ['형식 통일', '작업 폴더의 Markdown 문서들의 형식(제목 단계, 목록 기호, 빈 줄)을 하나로 맞추는 변경안을 만들어 줘. 먼저 어떤 규칙으로 맞출지 알려 줘.'],
  ['요약 문서 만들기', '작업 폴더의 문서들을 읽고 핵심을 정리한 요약 문서를 새 파일 요약.md로 만드는 변경안을 만들어 줘.'],
];
for (const [label, task] of QUICK_TASKS) {
  const chip = element('button', 'quick-task', t(label));
  chip.type = 'button';
  // 이름과 입력창에 넣을 글은 쓸 때 번역한다. 언어는 시작할 때 정해지므로 한 번만 꺼내도 된다.
  const prompt = t(task);
  chip.title = prompt;
  chip.addEventListener('click', () => {
    input.value = prompt;
    input.focus();
    input.setSelectionRange(prompt.length, prompt.length);
    refreshComposer();
  });
  quickTasks.append(chip);
}

function refreshQuickTasks() {
  quickTasks.hidden = !(chat.ready === true && workspace.dataset.state === 'ok');
  for (const chip of quickTasks.children) chip.disabled = chat.busy === true;
}

function refreshComposer() {
  const ready = chat.ready === true;
  refreshQuickTasks();

  setup.hidden = ready || chat.ready === null;
  setupText.textContent = t(REASONS[chat.reason] || 'AI 공급자를 설정해 주세요.');

  input.disabled = !ready;
  attachDocument.disabled = !ready;
  attachSelection.disabled = !ready;
  send.textContent = chat.busy ? t('중단') : t('보내기');
  send.disabled = chat.busy ? false : (!ready || waitingForHost || input.value.trim() === '');
  hint.textContent = ready ? [chat.provider, chat.model].filter(Boolean).join(' · ') : '';
  refreshEmpty();
}

/** 지금 화면의 상태를 호스트에 알린다. 진단과 smoke test에 쓴다. 대화 내용은 싣지 않는다. */
function report() {
  const last = turns.lastElementChild;
  const lastText = last ? last.querySelector('.turn-text') : null;
  const lastAnswer = last ? last.querySelector('.turn-text.markdown') : null;
  post('chat.rendered', {
    state: workspace.dataset.state || null,
    scanning: lastWorkspace.scanning === true,
    documentCount: typeof lastWorkspace.documentCount === 'number' ? lastWorkspace.documentCount : null,
    ready: chat.ready,
    busy: chat.busy === true,
    turns: turns.children.length,
    conversations: (conversations.items || []).length,
    attachments: turns.querySelectorAll('.turn-attachment').length,
    tools: last ? last.querySelectorAll('.tool-call').length : 0,
    toolRefs: last ? last.querySelectorAll('.tool-ref').length : 0,
    proposalFiles: last ? last.querySelectorAll('.proposal-file').length : 0,
    appliedFiles: last ? last.querySelectorAll('.proposal-file[data-state="applied"]').length : 0,
    quickTasks: quickTasks.hidden ? 0 : quickTasks.children.length,
    lastState: last ? last.dataset.state : null,
    lastChars: lastText ? lastText.textContent.length : 0,
    lastCodeBlocks: lastAnswer ? Number(lastAnswer.dataset.codeBlocks || 0) : 0,
    lastHighlighted: lastAnswer ? Number(lastAnswer.dataset.highlighted || 0) : 0,
    // 답 안의 <script>가 요소가 되지 않고 글자로 남았는지 smoke test가 본다.
    lastScripts: last ? last.querySelectorAll('script').length : 0,
  });
}

function submit() {
  if (chat.busy) {
    post('chat.cancel', {});
    return;
  }

  const text = input.value.trim();
  if (!chat.ready || waitingForHost || text === '') return;

  // 입력창은 호스트가 질문을 받아들인 뒤(chat.turn)에 비운다. 거절되면 글이 남는다.
  waitingForHost = true;
  refreshComposer();
  post('chat.send', {
    text: text,
    attachDocument: isOn(attachDocument),
    attachSelection: isOn(attachSelection),
  });
}

on('chat.workspace', (payload) => {
  renderWorkspace(payload);
  refreshQuickTasks();
  lastWorkspace = payload;
  refreshEmpty();
  report();
});

on('chat.notice', (payload) => {
  noticeText.textContent = payload.text || '';
  notice.dataset.kind = payload.kind === 'error' ? 'error' : 'info';
  notice.hidden = !payload.text;
});

on('chat.state', (payload) => {
  chat = payload;
  waitingForHost = false;
  refreshComposer();
  report();
});

on('chat.conversations', (payload) => {
  conversations = { items: payload.items || [], currentId: payload.currentId || null };
  refreshHistory();
});

on('chat.conversation', (payload) => {
  conversations.currentId = payload.id || conversations.currentId;
  turns.textContent = '';
  toolsByTurn.clear();
  openTools.clear();
  const list = payload.turns || [];
  for (const turn of list) {
    if (turn.tools && turn.tools.length > 0) toolsByTurn.set(turn.id, turn.tools.slice());
  }
  list.forEach((turn, index) => addTurn(turn, index === list.length - 1));
  messages.scrollTop = messages.scrollHeight;
  refreshEmpty();
  report();
});

function isOn(toggle) {
  return toggle.getAttribute('aria-pressed') === 'true';
}

function setToggle(toggle, on) {
  toggle.setAttribute('aria-pressed', on ? 'true' : 'false');
}

on('chat.turn', (payload) => {
  keepAtBottom(() => addTurn(payload));
  if (payload.role === 'user') {
    input.value = '';
    // 첨부는 그 질문 한 번에만 쓴다.
    setToggle(attachDocument, false);
    setToggle(attachSelection, false);
    // 방금 보낸 질문은 항상 보이게 한다.
    messages.scrollTop = messages.scrollHeight;
  }
  refreshEmpty();
});

// 도구 호출 하나가 끝났다. 받는 중인 답의 도구 목록만 다시 그린다.
on('chat.tool', (payload) => {
  const calls = toolsByTurn.get(payload.id) || [];
  calls[Number(payload.index)] = payload;
  toolsByTurn.set(payload.id, calls);
  const node = findTurn(payload.id);
  if (!node) return;
  keepAtBottom(() => {
    const fresh = renderTools(payload.id);
    const old = node.querySelector('.turn-tools');
    if (old) old.replaceWith(fresh); else node.prepend(fresh);

    // 변경안 카드는 답의 글 아래에 둔다.
    const proposals = renderProposals(payload.id);
    const oldProposals = node.querySelector('.proposals');
    if (oldProposals) {
      if (proposals) oldProposals.replaceWith(proposals); else oldProposals.remove();
    } else if (proposals) {
      const body = node.querySelector('.turn-text');
      if (body) body.after(proposals); else fresh.after(proposals);
    }
  });
  report();
});

on('chat.delta', (payload) => {
  const node = findTurn(payload.id);
  if (!node) return;
  keepAtBottom(() => renderTurn(
    node, { id: payload.id, role: 'assistant', html: payload.html, state: 'streaming' }, payload.thinking === true));
});

on('chat.done', (payload) => {
  const node = findTurn(payload.id);
  if (!node) return;
  keepAtBottom(() => renderTurn(
    node, { id: payload.id, role: 'assistant', html: payload.html, state: payload.state, error: payload.error, toolLimit: payload.toolLimit }, false));
  report();
});

on('chat.codeResult', (payload) => {
  const node = findTurn(payload.id);
  if (!node) return;
  const target = node.querySelector(
    '.code-copy[data-block="' + Number(payload.block) + '"][data-mode="' + String(payload.mode).replace(/[^a-z]/g, '') + '"]');
  if (!target) return;
  const done = t({ copy: '복사됨', insert: '삽입됨', replace: '교체됨' }[payload.mode] || '완료');
  flash(target, payload.ok ? done : (payload.message || t('실패')), payload.ok === true, RESULT_MS * (payload.ok ? 1 : 2));
});

// 답 안의 링크: 패널은 다른 주소로 이동하지 않는다. 호스트가 기본 브라우저로 연다(http, https, mailto만).
turns.addEventListener('click', (event) => {
  const change = event.target.closest('[data-proposal-action]');
  if (change) {
    const turn = change.closest('.turn');
    post('chat.proposal', {
      id: turn.dataset.id,
      index: Number(change.dataset.index),
      file: Number(change.dataset.file),
      action: change.dataset.proposalAction,
    });
    return;
  }
  const ref = event.target.closest('.tool-ref');
  if (ref) {
    const turn = ref.closest('.turn');
    post('chat.openRef', { id: turn.dataset.id, index: Number(ref.dataset.index), ref: Number(ref.dataset.ref) });
    return;
  }
  const link = event.target.closest('a[href]');
  if (!link) return;
  event.preventDefault();
  const href = link.getAttribute('href');
  if (href.startsWith('#')) return;
  post('chat.openLink', { href });
});

send.addEventListener('click', submit);
input.addEventListener('input', refreshComposer);
input.addEventListener('keydown', (event) => {
  // 한글처럼 조합 중인 글자를 확정하는 Enter는 보내기가 아니다.
  if (event.key !== 'Enter' || event.shiftKey || event.isComposing || event.keyCode === 229) return;
  event.preventDefault();
  submit();
});

newChat.addEventListener('click', () => post('chat.new', {}));
for (const toggle of [attachDocument, attachSelection]) {
  toggle.addEventListener('click', () => setToggle(toggle, !isOn(toggle)));
}
deleteChat.addEventListener('click', () => {
  if (conversations.currentId) post('chat.delete', { id: conversations.currentId });
});
conversationList.addEventListener('change', () => {
  const id = conversationList.value;
  // 고른 값은 호스트가 대화를 보내 줄 때까지 그대로 둔다. 열지 못하면 목록이 다시 온다.
  if (id && id !== conversations.currentId) post('chat.open', { id });
});
document.getElementById('open-settings').addEventListener('click', () => post('chat.openSettings', {}));

document.getElementById('notice-close').addEventListener('click', () => {
  notice.hidden = true;
});
