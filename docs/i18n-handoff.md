# 영어 UI / 영어 README 작업 인계 (feature/i18n)

목적: Notepad++ 공식 플러그인 목록(nppPluginList) 등록 준비. 영어 UI와 영어 README가 필요하다.

## 정한 방식

- 언어 설정 `PluginSettings.UiLanguage`: `auto`(Windows 표시 언어가 한국어면 ko, 아니면 en) / `ko` / `en`.
  Notepad++를 다시 켜야 적용된다(메뉴 이름이 시작할 때 등록되므로).
- C# 글: `UiText.T("한국어", "English")` (`Infrastructure/Localization/UiText.cs`).
  Core는 플러그인 어셈블리를 모르므로 같은 값을 `CoreText.T(...)`(`Core/CoreText.cs`)가 따로 가진다.
- 기본은 한국어다. 테스트는 한국어 글을 그대로 본다(영어 테스트는 `UiText.Use("en")`로 따로).
- 매니페스트(`ViewerManifest.Value`, `ChatManifest.Value`)는 언어가 정해진 뒤 만들도록 속성(`=>`)으로 바꿨다.
- 웹 페이지: `app.init` payload에 `language`("ko"/"en")를 싣고, 작은 사전 모듈(`assets/js/i18n.js`)로
  화면에 넣는 순간 번역한다. HTML의 고정 글은 `data-i18n` 속성 등으로 바꾼다.
- 시스템 프롬프트는 이미 영어이고 "사용자가 쓰는 언어로 답하라"고 되어 있다. 그대로 둔다.

## 끝난 것 (커밋 6617da0)

UiText/CoreText, UiLanguage 설정, 그리고 다음 파일의 화면 글:
PluginRoot(메뉴·정보·시작 실패), ViewerManifest, ChatManifest, ViewerModule, ViewerExports, WebViewHost,
WorkspaceController, ChatContextBuilder, ChatHistoryStore, ProviderFactory, ClaudeProvider,
OpenAiCompatibleProvider, WorkspacePath, Changes.

## 남은 것

1. 시작할 때 언어 적용: `PluginRoot.OnSetInfo`에서 설정을 읽은 뒤(메뉴 등록 전)
   `UiText.Use(UiText.Resolve(settings.UiLanguage))`, `CoreText.English = UiText.English`.
   현재 `_settings`는 `CreateServices` 안에서 만들어지므로 그 직후, `RegisterMenu` 전에 둔다.
2. 설정 창(`SettingsDialog.cs`, 한국어 49곳)에 언어 선택 항목 추가 + 글 번역. "다시 켜면 적용" 안내.
3. `ChatText.cs`(24곳), `ChatController.cs`(31곳), `Core/Tasks/WorkspaceTools.cs`(98곳; 화면에 보이는 요약과
   모델에게 가는 도구 결과) 번역.
4. `PluginRoot.InitPayload`에 `language = UiText.Language` 추가 → `shell.js`가 받아 i18n 모듈에 넘김.
5. 웹 글 번역: `js/chat.js`(오류 이유, 작업 폴더 안내, 변경안 버튼, 자주 쓰는 작업 4개와 그 프롬프트 등),
   `js/viewer.js`(복사 버튼, 원격 이미지 안내), `chat.html`(버튼·placeholder·title), `index.html`.
   `grep -nP "[가-힣]"`로 주석을 뺀 줄을 찾으면 된다.
6. 영어 테스트 몇 개(UiText.Use("en") 후 메뉴 이름 등) 추가, 끝나면 `UiText.Use("ko")`로 되돌린다.
7. README: `README.md`를 영어로, 지금 한국어 내용은 `README.ko.md`로 옮기고 서로 링크.
8. 빌드·테스트·스모크(`scripts/smoke-test.ps1`, 영어 설정으로도 한 번) 후 커밋.

## 그다음 (공식 등록)

버전 결정 → 릴리스 zip → SHA-256 → nppPluginList `src/pl.x64.json`에 항목 추가 PR.
외부 저장소에 PR을 내기 전에는 사용자에게 확인받는다.
