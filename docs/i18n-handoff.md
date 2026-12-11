# 영어 UI / 영어 README 작업 인계

목적: Notepad++ 공식 플러그인 목록(nppPluginList) 등록 준비. 영어 UI와 영어 README가 필요하다.

## 정한 방식

- 언어 설정 `PluginSettings.UiLanguage`: `auto`(Windows 표시 언어가 한국어면 ko, 아니면 en) / `ko` / `en`.
  Notepad++를 다시 켜야 적용된다(메뉴 이름이 시작할 때 등록되므로).
- C# 글: `UiText.T("한국어", "English")` (`Infrastructure/Localization/UiText.cs`).
  Core는 플러그인 어셈블리를 모르므로 같은 값을 `CoreText.T(...)`(`Core/CoreText.cs`)가 따로 가진다.
- 기본은 한국어다. 테스트는 한국어 글을 그대로 본다(영어는 `LocalizationTests`가 따로 본다).
- 매니페스트(`ViewerManifest.Value`, `ChatManifest.Value`)와 설정 창의 목록 이름은 속성(`=>`)이다.
  `static readonly`로 두면 그 형식을 처음 건드린 때의 언어로 굳는다.
- 웹 페이지: `app.init` payload의 `language`("ko"/"en")를 `shell.js`가 `i18n.js`에 넘긴다.
  화면에 넣는 글은 `t('한국어 글')`을 거치고, 사전(`EN`)에 영어가 있으면 바꿔 넣는다. 열쇠는 한국어 글 그대로다.
  HTML의 고정 글은 한국어로 적어 두고 `data-i18n`(글), `data-i18n-title`, `data-i18n-placeholder`,
  `data-i18n-label` 특성을 붙인다. `translate()`가 한 번 바꾼다.
- 시스템 프롬프트는 언어와 상관없이 영어다("사용자가 쓰는 언어로 답하라"). 모델에게 가는 도구 설명과 도구 결과는
  화면 언어를 따른다(사용자가 그 글을 옮겨 읽기도 한다).
- 도구 이름(`list_files` 등), 인자 이름, 모듈 이름("viewer", "chat"), 명령 Key는 번역하지 않는다.

## 끝난 것

커밋 6617da0: UiText/CoreText, UiLanguage 설정, PluginRoot(메뉴·정보·시작 실패), ViewerManifest, ChatManifest,
ViewerModule, ViewerExports, WebViewHost, WorkspaceController, ChatContextBuilder, ChatHistoryStore,
ProviderFactory, ClaudeProvider, OpenAiCompatibleProvider, WorkspacePath, Changes.

그 뒤(이 작업):

1. 시작할 때 언어 적용: `PluginRoot.OnSetInfo`가 `UseLanguage(UiText.Auto)` → `LoadSettings()`(설정의 언어)
   → `CreateServices()` → `RegisterMenu()` 순으로 간다. 설정을 읽지 못해도(의존 DLL 없음) 메뉴는 등록한다.
   모듈 선언은 `ModuleSlot.Manifest`가 처음 읽을 때 만든다(그때 언어가 정해져 있다).
2. 설정 창: 일반 탭에 언어 선택과 "다시 시작하면 적용됩니다" 안내를 넣고, 글 전체를 번역했다.
   테스트용 `LanguageValue` 접근자를 더했다.
3. `ChatText`, `ChatController`, `Core/Tasks/WorkspaceTools`의 화면 글과 도구 결과를 번역했다.
   `ChatText.ContinuePrompt`, `ContinueToolsPrompt`는 `const`에서 속성으로 바꿨다.
4. `PluginRoot.InitPayload`에 `language = UiText.Language`를 더하고 `shell.js`가 `i18n.js`에 넘긴다.
5. 웹: `assets/js/i18n.js`(사전 83개)를 더하고 `chat.js`, `viewer.js`, `chat.html`을 번역했다.
   `index.html`에는 번역할 고정 글이 없다.
6. 테스트: `tests/.../LocalizationTests.cs`(언어 결정, 영어 메뉴·설정 창·오류 글·도구 정의, 한국어가 기본인지,
   웹 사전이 모든 한국어 글을 덮는지, HTML의 한국어에 `data-i18n`이 붙었는지).
   언어는 전역 상태라 `AssemblyInfo.cs`로 테스트 병렬 실행을 껐다.
7. README: `README.md`는 영어, 한국어 본문은 `README.ko.md`로 옮기고 서로 링크했다. 영어 README에 "Language" 절을
   더했다. 손으로 눌러 보는 확인 목록(100여 항목)은 한국어 README에만 두고 영어에서는 요약하고 링크한다
   — 두 곳에 두면 반드시 어긋난다.

## 남은 것 (Windows에서 해야 한다)

이 작업은 macOS에서 했다. C# 컴파일(`dotnet msbuild -t:Compile`)과 JS 구문 검사까지만 여기서 할 수 있다.

- [ ] `dotnet build AIMarkdownPlusPlus.sln -c Release` — macOS에서는 `dist\` 네이티브 export 단계가
      ilasm(.NET Framework 4.x)을 찾지 못해 실패한다. C# 컴파일 자체는 통과한다.
- [ ] `dotnet test AIMarkdownPlusPlus.sln -c Release --no-build` — net48이라 macOS에서 실행할 수 없다.
      특히 `LocalizationTests`가 처음 도는 것이니 여기서 확인한다.
- [ ] `scripts\smoke-test.ps1` — 한국어로 한 번, `-SettingsJson '{"UiLanguage":"en"}'`로 한 번.
- [ ] 영어로 띄워 눈으로 확인: 메뉴 이름, 설정 창 세 탭의 배치(영어 글이 길어 잘리는 곳이 없는지),
      채팅 패널(좁은 폭 200px 포함), 변경안 카드, 자주 쓰는 작업 네 개.
- [ ] 언어를 바꾸고 Notepad++를 다시 켜면 바뀌는지, `auto`가 Windows 표시 언어를 따르는지.

Windows 환경이 없을 때: GitHub Actions `windows-latest`(x64, .NET Framework 4.8, 데스크톱 세션)에서
빌드·테스트·스모크가 모두 돈다. 저장소에 아직 `.github/`가 없다.
Apple Silicon 맥의 VM(Parallels, VMware Fusion, UTM)은 Windows 11 ARM이 되지만, 이 플러그인은 x64 고정이라
x64 Notepad++를 에뮬레이션으로 써야 하고 ilasm 경로도 확인이 필요하다.

## 그다음 (공식 등록)

버전 결정 → 릴리스 zip → SHA-256 → nppPluginList `src/pl.x64.json`에 항목 추가 PR.
외부 저장소에 PR을 내기 전에는 사용자에게 확인받는다.

## 글을 더할 때

- C#: 플러그인은 `UiText.T(ko, en)`, Core는 `CoreText.T(ko, en)`. 개발자용 예외 메시지(`ArgumentException`)와
  스모크용 가짜 공급자의 글은 번역하지 않는다.
- 웹: `t('한국어 글')`로 넣고 `i18n.js`의 `EN`에 짝을 더한다. 값이 끼는 글은 `{0}`을 쓴다.
  빠뜨리면 `LocalizationTests.The_web_dictionary_has_an_english_text_for_every_korean_one`이 잡는다.
- HTML: 한국어로 적고 `data-i18n` 계열 특성을 붙인다. 빠뜨리면
  `LocalizationTests.The_pages_translate_their_fixed_text`가 잡는다.
