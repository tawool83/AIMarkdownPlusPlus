// 그린 Markdown(HTML)을 화면에 붙이기 전의 처리. 미리보기와 채팅이 함께 쓴다.
// Design Ref: workspace-chat §14.2 - viewer.js에서 떼어 냈다.

const hljs = window.hljs;

/**
 * HTML 문자열을 화면에 붙일 조각으로 만든다.
 * template 안의 내용은 화면에 붙기 전까지 아무것도 요청하거나 실행하지 않는다.
 * 본문에 있을 이유가 없고 페이지 전체에 영향을 주는 요소는 뺀다. Design Ref: §7 네트워크
 * link(preconnect, dns-prefetch 등)는 CSP와 요청 가로채기를 거치지 않고 외부 연결을 열 수 있고,
 * meta refresh는 패널을 계속 다시 로드하게 만들 수 있다.
 */
export function toFragment(html) {
  const template = document.createElement('template');
  template.innerHTML = html;
  const fragment = template.content;
  for (const element of fragment.querySelectorAll('link, meta, base')) element.remove();
  return fragment;
}

export function languageOf(code) {
  for (const name of code.classList) {
    if (name.startsWith('language-')) return name.slice('language-'.length);
  }
  return '';
}

/**
 * 코드 블록마다 하이라이팅하고 언어 라벨과 도구 막대를 붙인다. Plan SC-02
 * addActions(toolbar, block)로 버튼을 더한다. block: { code, source, language }
 */
export function enhanceCodeBlocks(root, addActions) {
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

    if (addActions) addActions(toolbar, { code, source, language });

    pre.replaceWith(wrapper);
    wrapper.appendChild(toolbar);
    wrapper.appendChild(pre);
  }

  return { total, highlighted };
}

/** 도구 막대의 작은 버튼. 마우스를 올렸을 때만 보인다(markdown.css의 .code-copy). */
export function codeButton(text, onClick) {
  const button = document.createElement('button');
  button.type = 'button';
  button.className = 'code-copy';
  button.textContent = text;
  button.addEventListener('click', onClick);
  return button;
}

/** 버튼에 결과를 잠깐 보여주고 원래 글로 되돌린다. */
export function flash(button, text, ok, ms) {
  const original = button.dataset.label || button.textContent;
  button.dataset.label = original;
  button.textContent = text;
  button.classList.toggle('done', ok === true);
  button.classList.toggle('failed', ok !== true);
  clearTimeout(Number(button.dataset.timer || 0));
  button.dataset.timer = String(setTimeout(() => {
    button.textContent = original;
    button.classList.remove('done', 'failed');
  }, ms));
}
