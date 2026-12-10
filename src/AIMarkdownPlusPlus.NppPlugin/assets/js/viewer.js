// 미리보기 탭: 본문 교체, 코드 블록(하이라이팅·언어 라벨·복사 버튼), 문서 이미지, 링크.
// Design Ref: §4.3 — 로직은 호스트(C#)에 두고 여기서는 화면 조작만 한다.
import { on, post } from './bridge.js';

const DOC_ORIGIN = 'https://doc.aimdpp.example';
const COPIED_MS = 1500;

const scroller = document.getElementById('tab-viewer');
const content = document.getElementById('content');
const hljs = window.hljs;

let lastSeq = 0;
let lastDocKey = null;
let nextBlockId = 1;
const copyButtons = new Map();

/** 문서가 가리키는 로컬 이미지를 호스트가 응답하는 주소로 바꾼다. http(s)와 data 주소는 그대로 둔다. */
function rewriteImages(root) {
  let count = 0;
  for (const img of root.querySelectorAll('img[src]')) {
    count++;
    const src = img.getAttribute('src');
    if (/^(https?:|data:)/i.test(src)) continue;

    img.dataset.source = src;
    img.setAttribute('src', DOC_ORIGIN + '/r?p=' + encodeURIComponent(src));
  }
  return count;
}

function languageOf(code) {
  for (const name of code.classList) {
    if (name.startsWith('language-')) return name.slice('language-'.length);
  }
  return '';
}

/** 코드 블록마다 하이라이팅하고 언어 라벨과 복사 버튼을 붙인다. Plan SC-02 */
function enhanceCodeBlocks(root) {
  let total = 0;
  let highlighted = 0;

  for (const code of root.querySelectorAll('pre > code')) {
    total++;
    const pre = code.parentElement;
    const language = languageOf(code);

    // 복사할 문자열은 하이라이팅 전의 원문이다.
    const source = code.textContent;

    // 언어를 적지 않았거나 모르는 언어면 그대로 둔다. 자동 감지는 쓰지 않는다.
    if (language && hljs && hljs.getLanguage(language)) {
      hljs.highlightElement(code);
      highlighted++;
    }

    const blockId = 'code-' + nextBlockId++;

    const wrapper = document.createElement('div');
    wrapper.className = 'code-block';

    const toolbar = document.createElement('div');
    toolbar.className = 'code-toolbar no-export';

    if (language) {
      const label = document.createElement('span');
      label.className = 'code-lang';
      label.textContent = language;
      toolbar.appendChild(label);
    }

    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'code-copy';
    button.textContent = '복사';
    button.addEventListener('click', () => {
      post('viewer.copyCode', { blockId, code: source });
    });
    toolbar.appendChild(button);
    copyButtons.set(blockId, button);

    pre.replaceWith(wrapper);
    wrapper.appendChild(toolbar);
    wrapper.appendChild(pre);
  }

  return { total, highlighted };
}

function watchImages(root) {
  for (const img of root.querySelectorAll('img')) {
    img.addEventListener('error', () => {
      post('viewer.imageFailed', { src: img.dataset.source || img.getAttribute('src') || '' });
    }, { once: true });
  }
}

on('viewer.render', (payload) => {
  if (payload.seq < lastSeq) return;
  lastSeq = payload.seq;

  // template 안의 내용은 화면에 붙기 전까지 아무것도 요청하거나 실행하지 않는다.
  const template = document.createElement('template');
  template.innerHTML = payload.html;
  const fragment = template.content;

  const images = rewriteImages(fragment);
  copyButtons.clear();
  const code = enhanceCodeBlocks(fragment);
  watchImages(fragment);
  const blocks = fragment.querySelectorAll('[data-line]').length;

  const sameDocument = payload.docKey === lastDocKey;
  const scrollTop = scroller.scrollTop;

  content.classList.remove('notice');
  content.replaceChildren(fragment);

  // 같은 문서를 고치는 중이면 보던 위치를 지킨다. 다른 문서면 맨 위에서 시작한다.
  scroller.scrollTop = sameDocument ? scrollTop : 0;
  lastDocKey = payload.docKey;

  post('viewer.rendered', {
    seq: payload.seq,
    blocks,
    codeBlocks: code.total,
    highlighted: code.highlighted,
    images,
  });
});

on('viewer.notice', (payload) => {
  const message = document.createElement('p');
  message.textContent = payload.text;

  content.classList.add('notice');
  content.dataset.kind = payload.kind;
  content.replaceChildren(message);

  copyButtons.clear();
  lastDocKey = null;
  scroller.scrollTop = 0;
});

on('viewer.codeCopied', (payload) => {
  const button = copyButtons.get(payload.blockId);
  if (!button) return;

  button.textContent = payload.ok ? '복사됨' : '복사 실패';
  button.classList.toggle('done', payload.ok === true);
  setTimeout(() => {
    button.textContent = '복사';
    button.classList.remove('done');
  }, COPIED_MS);
});

// 링크: 문서 안의 #앵커는 그 자리로 스크롤하고, 나머지는 호스트가 기본 브라우저로 연다.
// 패널 자체는 다른 주소로 이동하지 않는다 (Design Ref: §7).
content.addEventListener('click', (event) => {
  const link = event.target.closest('a[href]');
  if (!link) return;
  event.preventDefault();

  const href = link.getAttribute('href');
  if (href.startsWith('#')) {
    let id = href.slice(1);
    try { id = decodeURIComponent(id); } catch (error) { /* 잘못된 % 표기는 그대로 쓴다 */ }
    const target = id ? document.getElementById(id) : null;
    if (target && content.contains(target)) target.scrollIntoView();
    return;
  }

  post('viewer.openLink', { href });
});
