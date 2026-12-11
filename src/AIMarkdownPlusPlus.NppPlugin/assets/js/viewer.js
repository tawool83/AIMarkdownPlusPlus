// 미리보기 페이지: 본문 교체, 코드 블록(하이라이팅·언어 라벨·복사 버튼), 문서 이미지, 링크, 스크롤 동기화.
// Design Ref: §4.3 — 로직은 호스트(C#)에 두고 여기서는 화면 조작만 한다.
import { on, post } from './bridge.js';

const DOC_ORIGIN = 'https://doc.aimdpp.example';
const COPIED_MS = 1500;

const scroller = document.getElementById('viewer');
const customCss = document.getElementById('custom-css');
const content = document.getElementById('content');
const hljs = window.hljs;

let lastSeq = 0;
let lastDocKey = null;
let nextBlockId = 1;
const copyButtons = new Map();

// 스크롤 동기화: data-line이 붙은 최상위 블록(문서 순서 = 줄 번호 순서)과 마지막으로 받은 위치.
let anchors = [];
let lastTarget = null;
// 호스트가 마지막으로 알려 준 문서의 줄 수. 마지막 블록 아래 구간을 줄로 바꾸는 데 쓴다.
let lineCount = 0;

// 우리가 마지막으로 맞춰 놓은 위치. scroll 이벤트가 이 값에서 왔으면 사용자가 움직인 것이 아니다.
let placedTop = 0;
let scrollReportPending = false;

/** 스크롤 위치를 코드에서 옮긴다. 이렇게 옮긴 것은 에디터에 알리지 않는다. */
function placeScroll(top) {
  scroller.scrollTop = top;
  placedTop = scroller.scrollTop;
}

/**
 * 문서가 가리키는 로컬 이미지를 호스트가 응답하는 주소로 바꾼다. data 주소는 그대로 둔다.
 * http(s) 이미지는 설정으로 허용했을 때만 그대로 두고, 아니면 주소를 빼고 대체 문구를 보여준다.
 * (호스트도 같은 요청을 막는다. Design Ref: §7 네트워크)
 */
function rewriteImages(root, allowRemote) {
  let count = 0;
  for (const img of root.querySelectorAll('img[src]')) {
    count++;
    const src = img.getAttribute('src');
    if (/^data:/i.test(src)) continue;
    if (/^(https?:)?\/\//i.test(src)) {
      if (allowRemote) continue;

      // 내보낼 때 문서에 적힌 그대로 되돌릴 수 있게 바꾸는 특성의 원래 값을 보관한다 (없던 것은 null).
      img.dataset.blocked = JSON.stringify({
        src,
        srcset: img.getAttribute('srcset'),
        title: img.getAttribute('title'),
        alt: img.getAttribute('alt'),
      });
      img.removeAttribute('src');
      img.removeAttribute('srcset');
      img.title = '원격 이미지는 설정에서 "원격 이미지 표시"를 켜야 보입니다: ' + src;
      if (!img.getAttribute('alt')) img.alt = '원격 이미지 (표시 안 함)';
      continue;
    }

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
      // 라벨이 코드 첫 줄과 겹치지 않게 위쪽에 자리를 둔다 (markdown.css).
      wrapper.classList.add('has-lang');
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
    // 이미지가 뜨면 아래 내용이 밀린다. 맞춰 둔 위치를 다시 잡는다.
    img.addEventListener('load', () => scrollToTarget(lastTarget), { once: true });
  }
}

function collectAnchors(root) {
  const list = [];
  for (const element of root.querySelectorAll('[data-line]')) {
    const line = Number(element.dataset.line);
    if (!Number.isFinite(line)) continue;
    // 코드 블록은 data-line이 안쪽 요소에 붙어 있다. 위치는 바깥 래퍼로 잰다.
    list.push({ line, element: element.closest('.code-block') || element });
  }
  return list;
}

/** 스크롤 영역 안에서 요소의 위쪽 위치(px). */
function topOf(element) {
  return element.getBoundingClientRect().top - scroller.getBoundingClientRect().top + scroller.scrollTop;
}

/**
 * 에디터 맨 위의 줄이 뷰어 맨 위에 오게 한다. Design Ref: §4.3 스크롤 동기화
 * 그 줄을 감싸는 앞뒤 블록을 찾아 사이를 줄 수 비율로 보간한다.
 * 첫 블록 앞은 문서 시작(0줄, 0px), 마지막 블록 뒤는 문서 끝(lineCount줄, 본문 끝)과 보간한다.
 */
function scrollToTarget(target) {
  if (!target) return;

  if (anchors.length === 0) {
    // 줄 번호를 쓸 수 없으면 비율로 맞춘다.
    placeScroll(target.ratio * (scroller.scrollHeight - scroller.clientHeight));
    return;
  }

  // line 이하인 마지막 블록을 이분 탐색으로 찾는다. 없으면 -1.
  let low = 0;
  let high = anchors.length - 1;
  let index = -1;
  while (low <= high) {
    const middle = (low + high) >> 1;
    if (anchors[middle].line <= target.line) {
      index = middle;
      low = middle + 1;
    } else {
      high = middle - 1;
    }
  }

  const before = index >= 0
    ? { line: anchors[index].line, top: topOf(anchors[index].element) }
    : { line: 0, top: 0 };
  const after = index + 1 < anchors.length
    ? { line: anchors[index + 1].line, top: topOf(anchors[index + 1].element) }
    : { line: Math.max(target.lineCount || 0, before.line + 1), top: scroller.scrollHeight };

  const span = after.line - before.line;
  const fraction = span > 0 ? Math.min((target.line - before.line) / span, 1) : 0;
  placeScroll(before.top + fraction * (after.top - before.top));
}

/**
 * 뷰어 맨 위에 보이는 위치가 문서의 몇 번째 줄인지 구한다. scrollToTarget의 반대 방향이다.
 * 줄 번호를 쓸 수 없으면 line은 null이고 ratio만 쓴다.
 */
function currentPosition() {
  const top = scroller.scrollTop;
  const range = scroller.scrollHeight - scroller.clientHeight;
  const ratio = range > 0 ? Math.min(Math.max(top / range, 0), 1) : 0;
  if (anchors.length === 0) return { line: null, ratio };

  // 위쪽 위치가 top 이하인 마지막 블록. 없으면 -1.
  let low = 0;
  let high = anchors.length - 1;
  let index = -1;
  while (low <= high) {
    const middle = (low + high) >> 1;
    if (topOf(anchors[middle].element) <= top + 1) {
      index = middle;
      low = middle + 1;
    } else {
      high = middle - 1;
    }
  }

  const before = index >= 0
    ? { line: anchors[index].line, top: topOf(anchors[index].element) }
    : { line: 0, top: 0 };
  const after = index + 1 < anchors.length
    ? { line: anchors[index + 1].line, top: topOf(anchors[index + 1].element) }
    : { line: Math.max(lineCount, before.line + 1), top: scroller.scrollHeight };

  const height = after.top - before.top;
  const fraction = height > 0 ? Math.min(Math.max((top - before.top) / height, 0), 1) : 0;
  return { line: Math.floor(before.line + fraction * (after.line - before.line)), ratio };
}

// 사용자가 뷰어를 스크롤하면 에디터가 따라오게 알린다. 동기화가 꺼져 있으면 호스트가 무시한다.
scroller.addEventListener('scroll', () => {
  if (Math.abs(scroller.scrollTop - placedTop) < 1) return;
  if (scrollReportPending) return;

  scrollReportPending = true;
  requestAnimationFrame(() => {
    scrollReportPending = false;
    if (Math.abs(scroller.scrollTop - placedTop) < 1) return;

    placedTop = scroller.scrollTop;
    // 늦게 뜬 이미지가 예전 에디터 위치로 되돌리지 않게 한다.
    lastTarget = null;
    post('viewer.scrolled', currentPosition());
  });
}, { passive: true });

on('viewer.render', (payload) => {
  if (payload.seq < lastSeq) return;
  lastSeq = payload.seq;

  // template 안의 내용은 화면에 붙기 전까지 아무것도 요청하거나 실행하지 않는다.
  const template = document.createElement('template');
  template.innerHTML = payload.html;
  const fragment = template.content;

  // 본문에 있을 이유가 없고 페이지 전체에 영향을 주는 요소는 뺀다. Design Ref: §7 네트워크
  // link(preconnect, dns-prefetch 등)는 CSP와 요청 가로채기를 거치지 않고 외부 연결을 열 수 있고,
  // meta refresh는 패널을 계속 다시 로드하게 만들 수 있다.
  for (const element of fragment.querySelectorAll('link, meta, base')) element.remove();

  const images = rewriteImages(fragment, payload.remoteImages === true);
  copyButtons.clear();
  const code = enhanceCodeBlocks(fragment);
  watchImages(fragment);
  const newAnchors = collectAnchors(fragment);
  const blocks = newAnchors.length;

  const sameDocument = payload.docKey === lastDocKey;
  const scrollTop = scroller.scrollTop;

  content.classList.remove('notice');
  content.replaceChildren(fragment);
  anchors = newAnchors;
  // 스크롤 동기화가 꺼져 있으면 scroll이 오지 않는다.
  lastTarget = payload.scroll || null;
  if (lastTarget && lastTarget.lineCount) lineCount = lastTarget.lineCount;

  // 같은 문서를 고치는 중이면 보던 위치를 지킨다.
  // 다른 문서면 에디터가 보고 있는 줄로 가고, 동기화가 꺼져 있으면 맨 위에서 시작한다.
  if (sameDocument) {
    placeScroll(scrollTop);
  } else {
    placeScroll(0);
    scrollToTarget(lastTarget);
  }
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
  anchors = [];
  lastTarget = null;
  lastDocKey = null;
  placeScroll(0);
});

on('viewer.scrollTo', (payload) => {
  lastTarget = payload;
  if (payload.lineCount) lineCount = payload.lineCount;
  scrollToTarget(payload);
});

// 사용자 CSS. 미리보기에만 적용한다. Design Ref: workspace-chat §4.3
on('viewer.config', (payload) => {
  customCss.textContent = typeof payload.customCss === 'string' ? payload.customCss : '';
});

// 내보내기: 호스트가 ExecuteScript로 부른다. Design Ref: §4.3 내보내기
// 화면의 본문에서 버튼과 라벨(no-export)을 빼고, 이미지 주소를 문서에 적힌 원래 값으로 되돌린다.
window.AimdppExport = {
  snapshot() {
    const clone = content.cloneNode(true);
    for (const element of clone.querySelectorAll('.no-export')) element.remove();
    for (const element of clone.querySelectorAll('.has-lang')) element.classList.remove('has-lang');
    for (const img of clone.querySelectorAll('img[data-source]')) {
      img.setAttribute('src', img.dataset.source);
      img.removeAttribute('data-source');
    }
    // 화면에서 막아 둔 원격 이미지도 내보낸 파일에는 문서에 적힌 그대로 남긴다.
    for (const img of clone.querySelectorAll('img[data-blocked]')) {
      const original = JSON.parse(img.dataset.blocked);
      img.removeAttribute('data-blocked');
      for (const name of ['src', 'srcset', 'title', 'alt']) {
        if (original[name] === null) img.removeAttribute(name);
        else img.setAttribute(name, original[name]);
      }
    }
    for (const element of clone.querySelectorAll('[data-line]')) element.removeAttribute('data-line');

    // 안내 화면(확장자 필터, 오류)은 내보낼 본문이 아니다.
    return { ready: lastDocKey !== null, html: clone.innerHTML };
  },
};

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
