// 웹 화면의 영어 글. Design Ref: §4.2 app.init
//
// 한국어가 기본이다. 화면에 넣는 글은 t()를 거치고, 영어일 때만 아래 사전에서 바꿔 넣는다.
// 열쇠는 한국어 글 그대로다. 사전에 없으면 한국어가 그대로 보인다(빠뜨려도 화면이 비지 않는다).
// 언어는 호스트가 app.init에 실어 보내고(payload.language) shell.js가 useLanguage로 넘긴다.
// HTML에 적어 둔 고정 글은 한국어이고, data-i18n 특성이 붙은 것을 translate()가 바꾼다.
// {0} {1}은 t()에 넘긴 값이 들어갈 자리다.

const EN = {
  // 대화할 수 없는 까닭 (chat.state의 reason)
  'AI 공급자를 설정해 주세요.': 'Choose an AI provider in the settings.',
  'API 키를 입력해 주세요.': 'Enter an API key in the settings.',
  '저장된 API 키를 이 PC에서 풀 수 없습니다. 설정에서 키를 다시 입력해 주세요.':
    'The stored API key cannot be unlocked on this PC. Enter the key again in the settings.',
  '모델을 설정해 주세요. 설정의 [연결 확인]으로 목록에서 고를 수 있습니다.':
    'Choose a model in the settings. [Check connection] loads the list to pick from.',
  'OpenAI 호환 엔드포인트 주소가 올바르지 않습니다. 설정에서 확인해 주세요.':
    'The OpenAI-compatible endpoint is not a valid address. Check it in the settings.',

  // 작업 폴더
  '파일을 세는 중...': 'Counting files…',
  '파일 수를 알 수 없음': 'File count unknown',
  '파일 20,000개 이상': 'More than 20,000 files',
  '문서 {0}개 · 전체 파일 {1}개': '{0} documents · {1} files in all',
  '폴더 창에서 보기': 'Show in Explorer',
  '변경': 'Change',
  '작업 폴더가 준비됐습니다.': 'The work folder is ready.',
  '폴더를 찾을 수 없습니다: {0}': 'The folder was not found: {0}',
  '다시 지정': 'Set it again',
  '작업 폴더를 지정하면 그 폴더의 문서를 상대로 대화할 수 있습니다.':
    'Set a work folder and you can talk about the documents in it.',
  '작업 폴더 지정': 'Set a work folder',

  // 답의 상태
  '생각하는 중...': 'Thinking…',
  '답변을 기다리는 중...': 'Waiting for an answer…',
  '답변이 길어 중간에 끊겼습니다.': 'The answer was long and got cut off.',
  '모델이 이 요청에 답하지 않았습니다.': 'The model did not answer this request.',
  '중단됨': 'Stopped',
  '요청을 처리하지 못했습니다.': 'The request could not be handled.',
  '다시 시도': 'Try again',
  '이어서': 'Continue',
  '계속': 'Carry on',
  '무엇이든 물어보세요.': 'Ask anything.',

  // 답 안의 이미지 (불러오지 않는다)
  '채팅에서는 이미지를 불러오지 않습니다': 'Images are not loaded in the chat',
  '이미지 (표시 안 함)': 'image (not shown)',

  // 코드 블록의 버튼
  '복사': 'Copy',
  '삽입': 'Insert',
  '교체': 'Replace',
  '에디터의 커서 위치에 넣습니다': 'Puts it at the cursor in the editor',
  '에디터에서 선택한 영역을 바꿉니다': 'Replaces what is selected in the editor',
  '복사됨': 'Copied',
  '삽입됨': 'Inserted',
  '교체됨': 'Replaced',
  '완료': 'Done',
  '실패': 'Failed',
  '복사 실패': 'Copy failed',

  // 답이 부른 도구
  '도구 {0}번': '{0} tool calls',
  ' · 실패 {0}': ' · {0} failed',
  'Notepad++에서 열기': 'Open in Notepad++',

  // 변경안
  '적용함': 'applied',
  '거절함': 'rejected',
  '적용 못 함': 'not applied',
  '되돌림': 'taken back',
  '📝 변경안 · 파일 {0}개': '📝 Proposal · {0} file(s)',
  '모두 적용': 'Apply all',
  '모두 거절': 'Reject all',
  '되돌리기': 'Take back',
  '비교': 'Diff',
  '새 파일': 'new file',
  '적용': 'Apply',
  '다시 적용': 'Apply again',
  '거절': 'Reject',
  '미리 보기': 'Preview',
  '… 나머지는 [비교]로 봅니다.\n': '… see the rest with [Diff].\n',

  // 질문에 붙인 것
  '🔁 변경안 결과를 함께 보냄': '🔁 Sent with the proposal results',
  '선택 영역 · ': 'Selection · ',
  '{0} ({1}줄)': '{0} ({1} lines)',

  // 대화 목록과 입력창
  '새 대화': 'New chat',
  '삭제': 'Delete',
  '지난 대화': 'Earlier conversations',
  '설정 열기': 'Open settings',
  '닫기': 'Close',
  '현재 문서': 'Current document',
  '현재 문서 전체를 이번 질문에 붙입니다': 'Attaches the whole document to this question',
  '선택 영역': 'Selection',
  '에디터에서 선택한 부분을 이번 질문에 붙입니다': 'Attaches what is selected in the editor to this question',
  '질문을 입력하세요 (Enter 전송, Shift+Enter 줄바꿈)': 'Ask a question (Enter to send, Shift+Enter for a new line)',
  '보내기': 'Send',
  '중단': 'Stop',
  'AIMarkdownPlusPlus - AI 채팅': 'AIMarkdownPlusPlus - AI Chat',

  // 자주 쓰는 작업: 이름과 입력창에 들어가는 글
  '중복 내용 찾기': 'Find duplicates',
  '작업 폴더의 문서들에서 내용이 겹치거나 중복된 부분을 찾아 파일과 줄로 알려 줘. 고치지는 말고 목록과 어떻게 합치면 좋을지만.':
    'Find content that overlaps or repeats across the documents in the work folder and tell me where it is, by file and line. ' +
    'Do not change anything: just the list and how you would merge it.',
  '오타와 맞춤법': 'Typos and spelling',
  '작업 폴더의 문서에서 오타와 맞춤법 오류를 찾아 고치는 변경안을 만들어 줘. 뜻이 바뀌는 수정은 하지 마.':
    'Find typos and spelling mistakes in the documents in the work folder and propose changes that fix them. ' +
    'Do not make edits that change the meaning.',
  '형식 통일': 'Consistent formatting',
  '작업 폴더의 Markdown 문서들의 형식(제목 단계, 목록 기호, 빈 줄)을 하나로 맞추는 변경안을 만들어 줘. 먼저 어떤 규칙으로 맞출지 알려 줘.':
    'Propose changes that make the formatting of the Markdown documents in the work folder consistent ' +
    '(heading levels, list markers, blank lines). Tell me the rules you would settle on first.',
  '요약 문서 만들기': 'Write a summary',
  '작업 폴더의 문서들을 읽고 핵심을 정리한 요약 문서를 새 파일 요약.md로 만드는 변경안을 만들어 줘.':
    'Read the documents in the work folder and propose a change that creates summary.md, a new file holding the main points.',

  // 미리보기 페이지
  '원격 이미지는 설정에서 "원격 이미지 표시"를 켜야 보입니다: {0}':
    'Remote images are shown only when "Show remote images" is on in the settings: {0}',
  '원격 이미지 (표시 안 함)': 'remote image (not shown)',
};

let english = false;

/** 호스트가 알려 준 언어("ko" 또는 "en")를 쓴다. 화면을 그리기 전에 한 번 부른다. */
export function useLanguage(language) {
  english = language === 'en';
  document.documentElement.lang = english ? 'en' : 'ko';
}

export function isEnglish() {
  return english;
}

/**
 * 지금 언어의 글. korean은 사전의 열쇠이기도 하다.
 * 값을 넘기면 글의 {0} {1} 자리에 차례로 넣는다.
 */
export function t(korean, ...values) {
  const text = (english && EN[korean]) || korean;
  if (values.length === 0) return text;
  return text.replace(/\{(\d+)\}/g, (match, index) => {
    const value = values[Number(index)];
    return value === undefined ? match : String(value);
  });
}

/**
 * HTML에 적어 둔 고정 글을 지금 언어로 바꾼다. 특성에 값을 적으면 그 값이 열쇠이고,
 * 비워 두면 지금 들어 있는 글(한국어)이 열쇠다.
 * data-i18n은 글, data-i18n-title은 title, data-i18n-placeholder는 placeholder, data-i18n-label은 aria-label.
 */
export function translate(root = document) {
  const attributes = [
    ['data-i18n', (node, text) => { node.textContent = text; }, (node) => node.textContent.trim()],
    ['data-i18n-title', (node, text) => node.setAttribute('title', text), (node) => node.getAttribute('title')],
    ['data-i18n-placeholder', (node, text) => node.setAttribute('placeholder', text), (node) => node.getAttribute('placeholder')],
    ['data-i18n-label', (node, text) => node.setAttribute('aria-label', text), (node) => node.getAttribute('aria-label')],
  ];
  for (const [attribute, apply, read] of attributes) {
    for (const node of root.querySelectorAll('[' + attribute + ']')) {
      const key = node.getAttribute(attribute) || read(node) || '';
      if (key) apply(node, t(key));
    }
  }
  if (root === document) document.title = t(document.title);
}
