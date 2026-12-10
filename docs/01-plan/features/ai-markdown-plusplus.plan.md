# ai-markdown-plusplus Planning Document

> **Summary**: Notepad++ 안에서 쓰는 Markdown 뷰어 + AI 채팅 통합 플러그인. MarkdownViewer++를 포크해 WebView2 기반으로 개편하고, API 또는 로컬 LLM으로 문서 요약·정리·폴더 검색을 지원한다.
>
> **Project**: AIMarkdownPlusPlus
> **Version**: 0.1.0 (원본 MarkdownViewer++ 0.8.2 포크 기준)
> **Author**: tawool83
> **Date**: 2026-12-10
> **Status**: Draft
> **용도**: 개인·사내 사용 (Notepad++ 공식 Plugin Admin 등록은 목표 아님)
>
> **2026-12-10 변경**: 이 문서는 1단계(WebView2 뷰어)까지만 유효하다. 2~4단계는 [ai-workspace-chat 계획](ai-workspace-chat.plan.md)이 대체한다. 채팅은 미리보기 옆의 탭이 아니라 별도 패널이 되고, 작업 폴더 하나를 중심으로 검색과 파일 작업을 한다. 아래 본문의 2~4단계 내용(FR-14 이후, SC-03, SC-05, M2~M4)과 "미리보기 \| 채팅" 탭 구조(FR-03, FR-12의 탭 부분)는 기록으로만 남긴다.

---

## Executive Summary

| Perspective | Content |
|-------------|---------|
| **Problem** | MarkdownViewer++는 archived(0.8.2) 상태이고 렌더러(HTMLRenderer.WinForms)가 JavaScript를 실행하지 못해 코드 복사·하이라이팅을 붙일 수 없다. 문서를 요약하거나 흩어진 메모를 찾으려면 에디터 밖으로 나가야 하고, 회사 문서는 외부 AI로 보내기 부담스럽다. |
| **Solution** | 원본(MIT)을 포크해 렌더러를 WebView2로 교체하고, 같은 도킹 패널에 "미리보기 \| 채팅" 탭을 둔다. AI 공급자는 OpenAI 호환 API, Claude API, 로컬 LLM(Ollama) 중에서 고르며, 코드는 Core/Viewer/Chat으로 분리하되 플러그인 DLL은 하나로 만든다. |
| **Function/UX Effect** | 코드 블록을 클릭 한 번으로 복사하고, 깜빡임 없는 실시간 미리보기를 본다. Notepad++를 벗어나지 않고 현재 문서를 요약·질문하고 답변을 에디터에 삽입하며, 지정 폴더의 문서를 자연어로 찾는다. |
| **Core Value** | 에디터 하나에서 "읽기 → 묻기 → 반영"이 끝난다. 설정 하나로 API와 로컬 LLM을 전환하거나 AI를 완전히 꺼서, 문서 민감도에 맞는 보안 선택권을 갖는다. |

---

## Context Anchor

> Executive Summary에서 추출. Design/Do 문서로 전파해 세션 간 맥락을 유지한다.

| Key | Value |
|-----|-------|
| **WHY** | 업데이트가 끊긴 뷰어의 기능 한계(JS 미실행)와, AI를 쓰려면 에디터 밖으로 나가야 하는 동선 단절을 해소한다. |
| **WHO** | 본인 1명. Notepad++를 상시 띄워두고 md 메모·운영 문서를 다루는 개발자/DBA. Windows 10/11, Notepad++ x64, 회사 PC(i7-12700, 64GB, 외장 GPU 없음, 외부 CDN 차단 가능). |
| **RISK** | ① DllExport가 .NET 4.8·x64에서 불안정하면 플러그인이 로드되지 않는다. ② 회사의 외부 AI API 사용 정책이 미확인이다. ③ 범위 확장으로 일정이 밀린다. |
| **SUCCESS** | 원본 플러그인을 제거해도 불편이 없다. 코드 복사가 클릭 1번이다. Notepad++ 안에서 문서 요약·질문·답변 삽입이 된다. 폴더 색인 후 근거 파일과 함께 답변한다. 설정 하나로 API ↔ 로컬 LLM 전환과 AI 끄기가 된다. |
| **SCOPE** | 1단계 WebView2 뷰어(M0·M1) → 2단계 AI 공급자 + 채팅(M2) → 3단계 폴더 색인 + RAG(M3) → 4단계 선택 기능(M4). |

---

## 1. Overview

### 1.1 Purpose

Notepad++에서 Markdown 문서를 보는 경험을 현대화하고, 같은 패널에서 AI를 쓸 수 있게 한다. 완성 기준은 "질문 → 답변 → 버튼으로 에디터에 적용"까지다.

### 1.2 Background

- **현재 상황**: Notepad++에서 MarkdownViewer++로 md 문서를 보고 있다.
- **문제 1, 뷰어 기능 한계**
  - MarkdownViewer++ 저장소는 2026-05-29에 archived 됐고 마지막 버전은 0.8.2다.
  - 렌더러인 HTMLRenderer.WinForms는 JavaScript를 실행하지 못한다. 코드 복사 버튼, 문법 하이라이팅, Mermaid를 붙일 수 없다.
- **문제 2, AI 활용 동선 단절**
  - 문서를 요약·정리하거나 여러 폴더의 메모·운영 문서를 찾으려면 브라우저 AI 등 에디터 밖으로 나가야 한다.
  - 회사 문서는 외부 AI로 보내기 부담스러운 경우가 있다.
- **해결 방향**: 원본을 포크해 렌더러를 WebView2로 교체하고, 같은 패널에 VS Code 스타일의 AI 채팅을 붙인다.

### 1.3 핵심 설계 원칙: 코드는 분리, 플러그인은 하나

뷰어와 AI 채팅은 성격이 다르므로 코드(프로젝트·폴더·의존성)는 분리한다. 반면 Notepad++에 설치하는 플러그인 DLL은 하나로 만든다.

| 이유 | 설명 |
|------|------|
| 화면 엔진 공유 | 뷰어와 채팅 모두 WebView2로 그린다. 플러그인이 둘이면 Edge 엔진이 두 개 떠서 메모리를 두 배로 쓴다. |
| 어셈블리 버전 충돌 방지 | Notepad++ 플러그인은 한 프로세스에서 돈다. 두 .NET 플러그인이 WebView2나 Markdig를 다른 버전으로 들고 오면 먼저 로드된 쪽이 이기고, 원인 추적이 어렵다. |
| 연동 비용 | "현재 문서 AI에게 묻기" 같은 기능이 같은 DLL이면 내부 호출로 끝난다. 따로면 `NPPM_MSGTOPLUGIN`으로 주고받아야 한다. |
| 관리 비용 | 설정 화면, 설치, 업데이트를 한 번만 한다. |

뷰어를 공개 배포하거나 보안 정책상 AI 코드가 설치되면 안 되는 경우에는 분리가 필요해진다. 의존 방향을 지켜두면 그때 떼어내기 쉽다.

### 1.4 Related Documents

- 원본 기획: Notion "프로젝트 북 / 아이디어 목록 / Markdownplusplus" (https://app.notion.com/p/4327ef635229806da50ac64c16af77ef)
- 원본 플러그인: https://github.com/nea/MarkdownViewerPlusPlus (MIT, archived)
- 1단계 에이전트용 프롬프트: 위 Notion 문서 부록

### 1.5 확정된 결정 (2026-12-10 확인)

| 항목 | 결정 | 비고 |
|------|------|------|
| 문서 범위 | 1~4단계 전체 로드맵을 Plan 하나로 작성 | Design 문서는 단계별로 나눠 작성한다 |
| 플러그인 이름 | `AIMarkdownPlusPlus` | 노션의 가칭 `MarkdownPlus`를 대체한다. 이름은 상수 한 곳에서 관리한다 |
| 2단계 AI 공급자 | OpenAI 호환과 Claude API를 동시에 구현 | M2 완료 기준에 두 구현체를 모두 포함한다 |
| 사내 외부 AI 정책 | 미확인 | "AI 기능 사용" 기본값은 꺼짐. 정책 확인을 M2 착수 전 선행 조건으로 둔다 |

---

## 2. Scope

### 2.1 In Scope

**1단계: WebView2 뷰어 (MVP-1, M0·M1)**

- [ ] MarkdownViewer++ 포크와 이름 변경(`AIMarkdownPlusPlus`). 원본과 동시에 설치해도 충돌하지 않는다
- [ ] 솔루션 재구성(Core / NppPlugin)과 .NET Framework 4.8 타깃 변경
- [ ] 렌더러를 HTMLRenderer에서 WebView2로 교체 (마크다운 변환은 Markdig 유지)
- [ ] 기존 기능 유지: 실시간 미리보기, 스크롤 동기화, HTML/PDF 내보내기
- [ ] 코드 블록 복사 버튼, 언어 라벨, highlight.js 하이라이팅
- [ ] 라이트/다크 테마 (Notepad++ 다크모드 연동)
- [ ] md 기준 상대경로 이미지 표시
- [ ] "미리보기 | 채팅" 탭 구조와 "AI 기능 사용" 토글 (채팅 탭은 "준비 중" 자리만)
- [ ] C#↔JS 메시지 라우터 (`{ type, payload }`)

**2단계: AI 공급자 + 채팅 패널 (MVP-2, M2)**

- [ ] `IAiProvider` 추상화 (스트리밍 필수)
- [ ] OpenAI 호환 구현체 (OpenAI, Ollama, LM Studio 커버)와 Claude API 구현체
- [ ] 설정 화면: 공급자, 엔드포인트, API 키(DPAPI 암호화), 모델
- [ ] Ollama 실행 감지, 설치 모델 목록, 모델 받기(pull)
- [ ] 채팅 탭: 스트리밍 출력, 현재 문서/선택 영역 맥락 첨부, 대화 기록 저장·불러오기
- [ ] 답변 코드 블록의 "복사 / 커서 위치에 삽입 / 선택 영역 교체" (Ctrl+Z 한 번에 복원)

**3단계: 폴더 색인 + RAG (M3)**

- [ ] 색인 폴더 지정: 직접 추가, "현재 문서 폴더 추가", "작업 영역에서 가져오기" (자동 동기화는 하지 않는다)
- [ ] 지정 폴더의 txt/md/xlsx/pptx 텍스트 추출 (xlsx·pptx는 OpenXML)
- [ ] 청킹 후 임베딩 생성, SQLite 저장
- [ ] 채팅에서 `@폴더`, `@파일`로 검색 결과를 맥락에 첨부하고 근거 파일 표시
- [ ] 색인 DB에 임베딩 모델명 기록, 설정 모델과 다르면 재색인 안내

**4단계: 선택 기능 (M4, 일정 미정)**

- [ ] diff 미리보기 후 적용
- [ ] tool calling 기반 에이전트 모드 (AI가 직접 파일 검색·수정)
- [ ] 구형 xls/ppt 지원, Mermaid·수식 렌더링

### 2.2 Out of Scope

- Notepad++ 공식 Plugin Admin 등록과 공개 배포
- x86(32비트) Notepad++ 지원
- 플러그인 안에 LLM 모델 내장 (Ollama 등 외부 런타임을 쓴다)
- 단독 exe 앱(개인메모비서, `MemoAssistant.App`). Core를 재사용할 수 있게 구조만 대비한다
- 외부 CDN에서 JS/CSS를 받아오는 방식

---

## 3. Requirements

### 3.1 Functional Requirements

| ID | Requirement | 단계 | Priority | Status |
|----|-------------|:----:|----------|--------|
| FR-01 | 원본을 포크해 `AIMarkdownPlusPlus`로 이름을 바꾼다. DLL 이름, 메뉴 이름, 설정 파일 경로를 모두 바꾸고 이름은 상수 한 곳에서 관리한다 | 1 | High | Pending |
| FR-02 | 타깃 프레임워크를 .NET Framework 4.8로 올리고, x64에서 Notepad++가 플러그인을 로드한다 | 1 | High | Pending |
| FR-03 | 도킹 패널 하나에 WebView2 하나를 두고, HTML 안에서 "미리보기 \| 채팅" 탭을 전환한다 | 1 | High | Pending |
| FR-04 | C#↔JS 메시지를 `{ type, payload }` JSON으로 통일하고 type별 핸들러 라우터를 둔다 (`viewer.render`, `viewer.copyCode`, `chat.send`, `chat.stream`) | 1 | High | Pending |
| FR-05 | Markdig로 만든 HTML을 편집 시 실시간으로 갱신한다. 페이지를 다시 로드하지 않고 `PostWebMessage`로 본문만 교체하며 스크롤 위치를 유지한다 | 1 | High | Pending |
| FR-06 | 에디터와 미리보기의 스크롤을 동기화한다 | 1 | Medium | Pending |
| FR-07 | HTML/PDF 내보내기를 유지한다 (PDF는 WebView2 `PrintToPdf`로 대체 가능) | 1 | Medium | Pending |
| FR-08 | md 파일 기준 상대경로 이미지를 표시한다 (`SetVirtualHostNameToFolderMapping`) | 1 | High | Pending |
| FR-09 | 코드 블록 우측 상단에 "복사" 버튼을 둔다. 클릭하면 하이라이팅 태그가 없는 원문이 클립보드에 들어가고 1~2초간 "복사됨"을 표시한다 | 1 | High | Pending |
| FR-10 | 코드 블록에 언어 라벨을 표시하고 highlight.js(로컬 번들)로 하이라이팅한다 | 1 | High | Pending |
| FR-11 | 라이트/다크 테마를 두고 Notepad++ 다크모드 여부를 따라간다 | 1 | Medium | Pending |
| FR-12 | "AI 기능 사용" 토글을 둔다. 끄면 채팅 탭과 채팅 메뉴가 숨겨져 순수 뷰어로 동작한다. 기본값은 꺼짐이다 | 1 | High | Pending |
| FR-13 | 플러그인 메뉴: 미리보기 열기/닫기, 채팅 열기, HTML/PDF 내보내기, 설정 | 1 | High | Pending |
| FR-14 | `IAiProvider`를 Core에 두고 스트리밍 응답을 지원한다 | 2 | High | Pending |
| FR-15 | OpenAI 호환 구현체 하나로 OpenAI, Ollama(`localhost:11434/v1`), LM Studio를 커버한다 | 2 | High | Pending |
| FR-16 | Claude API 구현체를 별도로 만든다 (FR-15와 같은 마일스톤에 완료) | 2 | High | Pending |
| FR-17 | 설정 화면에서 공급자, 엔드포인트, API 키, 모델을 입력받는다. API 키는 DPAPI로 암호화 저장하고 평문으로 노출하지 않는다 | 2 | High | Pending |
| FR-18 | Ollama 실행 여부를 감지해 미실행 시 안내하고, 설치된 모델 목록 표시와 모델 받기(pull)를 지원한다 | 2 | Medium | Pending |
| FR-19 | 채팅 탭에서 답변을 스트리밍으로 출력하고, "현재 문서 첨부"와 "선택 영역 첨부"를 켜고 질문할 수 있다 | 2 | High | Pending |
| FR-20 | 대화 기록을 로컬에 저장하고 불러온다 | 2 | Medium | Pending |
| FR-21 | 답변 코드 블록에 "복사 / 커서 위치에 삽입 / 선택 영역 교체" 버튼을 둔다. `SCI_BEGINUNDOACTION`/`SCI_ENDUNDOACTION`으로 묶어 Ctrl+Z 한 번에 되돌린다 | 2 | High | Pending |
| FR-22 | 설정에서 색인할 폴더를 지정하고 txt/md/xlsx/pptx에서 텍스트를 추출한다. 색인 진행률을 보여준다 | 3 | Medium | Pending |
| FR-23 | 청킹 후 임베딩을 만들어 SQLite에 저장한다. 색인 DB에 임베딩 모델명을 기록한다 | 3 | Medium | Pending |
| FR-24 | 채팅에서 `@폴더`, `@파일`로 질문하면 답변과 근거 파일 목록을 표시하고, 클릭하면 해당 파일을 연다 | 3 | Medium | Pending |
| FR-25 | 설정한 임베딩 모델이 색인 DB의 모델과 다르면 재색인을 안내한다 | 3 | Medium | Pending |
| FR-26 | AI 수정안을 diff로 미리 본 뒤 적용한다 | 4 | Low | Pending |
| FR-27 | tool calling 기반 에이전트 모드 | 4 | Low | Pending |
| FR-28 | 구형 xls/ppt 텍스트 추출, Mermaid·수식 렌더링 | 4 | Low | Pending |
| FR-29 | 색인 설정에 "현재 문서 폴더 추가" 버튼을 둔다. `NPPM_GETCURRENTDIRECTORY`로 현재 문서의 폴더를 색인 목록에 추가한다 | 3 | Medium | Pending |
| FR-30 | 색인 설정에 "작업 영역에서 가져오기" 버튼을 둔다. Notepad++ "폴더를 작업 영역으로"의 루트 폴더 목록을 읽어 체크박스로 보여주고, 고른 폴더만 색인 목록에 추가한다. 누를 때 한 번 가져오며 자동 동기화는 하지 않는다 | 3 | Medium | Pending |

### 3.2 유저 스토리 매핑

| ID | 스토리 | 우선순위/크기 | 관련 FR |
|----|--------|:------------:|---------|
| US-01 | 코드 블록을 버튼 한 번으로 복사한다 | P0 / S | FR-09, FR-10 |
| US-02 | 깜빡임 없이 실시간 미리보기가 갱신된다 | P0 / M | FR-05, FR-06, FR-08 |
| US-03 | 현재 문서에 대해 Notepad++ 안에서 AI에게 질문한다 | P0 / M | FR-19, FR-21 |
| US-04 | 문서 민감도에 따라 API와 로컬 LLM을 전환한다 | P0 / M | FR-12, FR-15~18 |
| US-05 | 흩어진 문서를 자연어로 찾는다 | P1 / L | FR-22~25, FR-29, FR-30 |

### 3.3 Non-Functional Requirements

| Category | Criteria | Measurement Method |
|----------|----------|-------------------|
| 안정성 | WebView2 런타임이 없는 PC에서 Notepad++가 죽지 않고 안내 메시지만 표시한다 | 런타임 미설치 환경(또는 레지스트리 감지 우회)에서 수동 확인 |
| 응답성 | WebView2 초기화, AI 호출, 색인이 Notepad++ UI 스레드를 막지 않는다. 색인 중에도 편집이 가능하다 | 대용량 폴더 색인 중 타이핑·스크롤 수동 확인 |
| 오프라인 | 모든 JS/CSS/HTML을 플러그인 폴더 `assets/`에 로컬 번들한다. 외부 CDN 요청이 0건이다 | WebView2 DevTools Network 탭 |
| 보안 | API 키는 DPAPI(CurrentUser)로 암호화하고 설정 파일·로그·UI에 평문이 남지 않는다 | 설정 파일 열람, 설정 창 재진입 시 마스킹 확인 |
| 보안 | AI 기능이 꺼져 있으면 외부로 나가는 네트워크 호출이 없다 | 토글 꺼짐 상태에서 네트워크 모니터링 |
| 권한 | WebView2 UserDataFolder를 `%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus\WebView2`에 둔다. Program Files 설치에서도 권한 오류가 없다 | Program Files에 설치된 Notepad++에서 수동 확인 |
| 호환성 | Windows 10/11, Notepad++ x64. 원본 MarkdownViewer++와 동시에 설치해도 충돌하지 않는다 | 두 플러그인 동시 설치 후 각각 실행 |
| 구조 | Core는 Notepad++와 WinForms에 의존하지 않는다. Viewer는 Chat과 Core를 참조하지 않는다 | 프로젝트 참조와 `using` 검사 |
| 라이선스 | 원본 MIT `LICENSE`와 저작권 문구를 유지하고 본인 저작권을 추가한다. 번들 JS 라이브러리의 라이선스 파일을 `assets/`에 포함한다 | 배포 폴더 점검 |

---

## 4. Success Criteria

### 4.1 목표별 성공 기준

| ID | 목표 | 성공 기준 | 단계 |
|----|------|-----------|:----:|
| SC-01 | MarkdownViewer++ 완전 대체 | 실시간 미리보기, 스크롤 동기화, HTML/PDF 내보내기가 모두 동작하고, 원본 플러그인을 제거해도 불편이 없다 | 1 |
| SC-02 | 코드 블록 사용성 | 코드 블록 복사가 클릭 1번으로 되고 주요 언어가 하이라이팅된다 | 1 |
| SC-03 | 에디터 안에서 AI 활용 | Notepad++를 벗어나지 않고 현재 문서 요약·질문·답변 삽입이 된다 | 2 |
| SC-04 | 보안 선택권 | 설정 하나로 API ↔ 로컬 LLM을 전환하고 AI 기능 전체를 끌 수 있다 | 1·2 |
| SC-05 | 폴더 문서 검색 | 지정 폴더를 색인한 뒤 자연어 질문에 관련 문서 근거와 함께 답변한다 | 3 |

### 4.2 Definition of Done (단계 공통)

- [ ] 해당 단계의 FR이 모두 구현됐다
- [ ] Release x64 빌드가 성공하고 Notepad++가 플러그인을 로드한다
- [ ] README의 수동 테스트 체크리스트를 모두 통과했다
- [ ] README에 빌드 방법과 설치 방법(`plugins\AIMarkdownPlusPlus\`에 복사할 파일 목록)을 적었다
- [ ] 의존 규칙(3.3 구조 항목)을 위반하지 않았다

### 4.3 Quality Criteria

- [ ] 빌드 경고 중 신규 오류성 경고(참조 충돌, 미해결 어셈블리)가 없다
- [ ] Core의 공급자·청킹·색인 로직에 단위 테스트가 있다 (2단계부터)
- [ ] API 키와 `appsettings.local.json` 같은 비밀 파일이 Git에 올라가지 않는다

---

## 5. Risks and Mitigation

| Risk | Impact | Likelihood | Mitigation |
|------|--------|------------|------------|
| DllExport가 .NET 4.8·x64에서 불안정해 플러그인이 로드되지 않는다 | High | Medium | M0에서 최소 샘플 플러그인으로 먼저 검증한다. 안 되면 대체 export 방식으로 바꾼다 |
| 회사 PC에 WebView2 런타임이 없거나 설치가 제한된다 | High | Medium | 런타임을 감지해 안내한다. 필요하면 고정 버전(Fixed Version) 런타임 동봉을 검토한다 |
| 회사 문서를 외부 AI로 보내 정책을 위반한다 | High | Medium | 정책이 미확인이므로 AI 기본값을 꺼짐으로 둔다. M2 착수 전에 정책을 확인하고, 로컬 LLM 옵션을 제공한다 |
| GPU 없는 PC에서 로컬 LLM 답변이 느리다 | Medium | High | 임베딩(bge-m3 등 다국어 모델)은 로컬 CPU로 돌리고, 답변 생성은 API를 주력으로 한다. 로컬 생성은 3B~8B 양자화 모델로 민감 문서용 보조로 둔다 |
| 두 공급자를 동시에 구현해 M2가 길어진다 | Medium | Medium | `IAiProvider` 계약과 스트리밍 이벤트 형식을 먼저 확정한다. 채팅 UI는 구현체 하나로 먼저 완성하고 두 번째는 계약에 맞춰 붙인다 |
| 범위가 확장된다 (에이전트 모드 등) | Medium | High | 4단계로 분리한다. "질문 → 답변 → 버튼으로 적용"까지를 완성 기준으로 삼는다 |
| 원본 코드 구조 파악에 시간이 든다 | Medium | Medium | M0에서 원본 구조를 분석해 변경 계획을 먼저 보고하고, 확인받은 뒤 진행한다 |
| 같은 프로세스의 다른 .NET 플러그인과 어셈블리 버전이 충돌한다 | Medium | Low | 관리 어셈블리를 `AppDomain.AssemblyResolve`로 플러그인 폴더에서 로드한다. `WebView2Loader.dll`(x64)을 함께 배포한다 |
| 색인 모델과 검색 모델이 달라 검색 품질이 무너진다 | Medium | Medium | 색인 DB에 모델명을 기록하고 불일치 시 재색인을 안내한다 (FR-25) |

---

## 6. Impact Analysis

### 6.1 Changed Resources

새 저장소라 자체 소비자는 없다. 영향 대상은 포크하는 원본 코드와 사용자 PC의 Notepad++ 환경이다.

| Resource | Type | Change Description |
|----------|------|--------------------|
| 원본 렌더러 (HTMLRenderer.WinForms 기반 미리보기) | Code | WebView2 호스트로 전면 교체 |
| 원본 프로젝트 파일 | Build Config | 타깃 프레임워크 4.8, x64, NuGet 참조(WebView2, Markdig) 재구성 |
| 플러그인 식별자 (DLL·메뉴·설정 경로) | Config | `MarkdownViewerPlusPlus` → `AIMarkdownPlusPlus` |
| PDF 내보내기 | Code | 기존 구현에서 WebView2 `PrintToPdf`로 대체 가능 |
| Notepad++ 플러그인 폴더 | 설치 환경 | `plugins\AIMarkdownPlusPlus\`에 DLL, `WebView2Loader.dll`, `assets/` 추가 |
| `%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus\` | 사용자 데이터 | 설정, WebView2 UserData, 대화 기록, 색인 DB 저장 |

### 6.2 Current Consumers

| Resource | Operation | Code Path | Impact |
|----------|-----------|-----------|--------|
| 원본 렌더러 | READ | 원본의 미리보기 갱신, 스크롤 동기화, 내보내기 경로 | Breaking. 세 기능 모두 WebView2 기준으로 다시 연결한다 |
| 원본 설정 파일 | READ/UPDATE | 원본 옵션 창 | Needs verification. 경로가 바뀌므로 기존 설정은 이관하지 않는다 |
| 원본 MarkdownViewer++ 설치본 | 공존 | 같은 Notepad++ 프로세스 | Needs verification. 이름·경로를 분리해 공존을 확인한다 |
| 다른 .NET 플러그인 | 공존 | 같은 프로세스의 어셈블리 로딩 | Needs verification. Markdig·WebView2 버전 충돌 여부를 확인한다 |

### 6.3 Verification

- [ ] 원본 기능 3종(미리보기, 스크롤 동기화, 내보내기)이 교체 후에도 동작한다
- [ ] 원본 MarkdownViewer++와 동시에 설치해도 두 플러그인이 모두 로드된다
- [ ] Program Files 설치 환경에서 권한 오류가 없다

---

## 7. Architecture Considerations

### 7.1 Project Level Selection

bkit의 레벨 구분은 웹 프로젝트 기준이라 그대로 맞지 않는다. 이 프로젝트는 Windows 데스크톱 플러그인이며, 기능 모듈 분리 수준으로 보면 Dynamic에 가장 가깝다.

| Level | Characteristics | Selected |
|-------|-----------------|:--------:|
| **Starter** | 단순 구조 | ☐ |
| **Dynamic** | 기능 단위 모듈 분리 (Core / Viewer / Chat) | ☑ |
| **Enterprise** | 엄격한 계층 분리, DI, 마이크로서비스 | ☐ |

### 7.2 Key Architectural Decisions

| Decision | Selected | Rationale |
|----------|----------|-----------|
| 언어/런타임 | C# / .NET Framework 4.8 | 원본이 .NET 기반이다. WebView2는 4.6.2 이상이 필요하다 |
| 플러그인 export | DllExport (M0에서 4.8·x64 호환을 확인한 뒤 확정) | Notepad++는 네이티브 DLL export를 요구한다 |
| 마크다운 변환 | Markdig | 원본이 이미 쓰고 있고 CommonMark를 준수한다 |
| 렌더링/UI | WebView2 (WinForms) + HTML/JS | JS를 실행할 수 있어 코드 복사·하이라이팅·채팅 UI를 구현할 수 있다 |
| 하이라이팅 | highlight.js (로컬 번들) | 가볍고 CDN 없이 쓸 수 있다 |
| AI 공급자 | OpenAI 호환 API + Claude API (동시 구현), Ollama는 OpenAI 호환으로 연결 | 구현체 둘로 OpenAI·Ollama·LM Studio·Claude를 모두 커버한다 |
| 문서 파싱 | OpenXML SDK | xlsx/pptx 텍스트 추출 |
| 색인 저장소 | SQLite | 서버 없이 파일 하나로 끝난다 |
| 키 저장 | DPAPI | Windows 사용자 계정 기준으로 암호화한다 |
| C#↔JS 통신 | `{ type, payload }` JSON + type별 핸들러 라우터 | 뷰어와 채팅이 같은 채널을 쓰되 서로의 메시지를 모른다 |
| 플러그인 구성 | DLL 하나, WebView2 인스턴스 하나 | 1.3 참고 |

### 7.3 솔루션 구조

```
AIMarkdownPlusPlus.sln
├─ AIMarkdownPlusPlus.Core        ← AI 공급자, 색인, RAG 엔진 (UI 의존성 없음)
│                                    1단계에서는 빈 프로젝트로 생성만 한다
└─ AIMarkdownPlusPlus.NppPlugin   ← Notepad++ 플러그인 DLL 하나
    ├─ Infrastructure/            ← Notepad++ 연동, 도킹 패널, WebView2 호스트, 설정, 메시지 라우터
    ├─ Viewer/                    ← Markdown 미리보기
    ├─ Chat/                      ← AI 채팅 (1단계에서는 폴더와 빈 탭 자리만)
    └─ assets/                    ← 번들 HTML/JS/CSS, 라이브러리 라이선스
(향후) MemoAssistant.App          ← 단독 exe 앱에서 Core 재사용
```

**의존 규칙**

- Viewer는 Chat과 Core를 참조하지 않는다.
- Chat은 Core를 참조한다.
- Viewer와 Chat은 모두 Infrastructure를 쓴다.
- Core는 Notepad++와 WinForms에 의존하지 않는다.

### 7.4 화면 구성

- **도킹 패널** (WebView2 하나)
  - 상단 탭: `미리보기` | `채팅` (AI 기능을 끄면 채팅 탭 숨김)
  - 미리보기 탭: 렌더링된 문서, 코드 블록 복사 버튼, 테마
  - 채팅 탭: 대화 목록, 입력창, 맥락 첨부 토글(현재 문서 / 선택 영역 / `@폴더`), 답변 코드 블록 액션 버튼
- **Notepad++ 플러그인 메뉴**: 미리보기 열기/닫기, 채팅 열기, HTML/PDF 내보내기, 설정
- **설정 창**
  - 일반: 테마, 스크롤 동기화
  - AI: 사용 토글, 공급자, 엔드포인트, API 키, 모델, Ollama 상태
  - 색인: 폴더 목록(직접 추가 / 현재 문서 폴더 추가 / 작업 영역에서 가져오기), 임베딩 모델, 재색인 버튼

**색인 폴더 지정 방식**

색인 대상은 사용자가 명시적으로 고른다. 작업 영역과 자동으로 동기화하지 않는다. 작업 영역에 소스 저장소 같은 큰 폴더가 걸려 있으면 의도치 않게 전부 색인되기 때문이다.

| 방식 | 구현 | 비고 |
|------|------|------|
| 직접 추가 | 폴더 선택 창 | 기본 방식 |
| 현재 문서 폴더 추가 | `NPPM_GETCURRENTDIRECTORY` | 공식 플러그인 API |
| 작업 영역에서 가져오기 | 1순위: `session.xml`의 `<FileBrowser><root foldername="..."/>` 읽기 | 작업 영역 루트를 돌려주는 공식 `NPPM_*` 메시지는 없는 것으로 파악했다. session.xml은 종료나 세션 저장 시점에만 기록되므로 실행 중 추가한 폴더는 바로 보이지 않을 수 있다. 구조와 기록 시점은 M3 착수 전에 검증한다 |

### 7.5 반드시 처리할 기술 함정

| 함정 | 처리 방법 |
|------|-----------|
| WebView2 UserDataFolder 기본값이 exe 옆 폴더라 Program Files에서 권한 오류가 난다 | `%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus\WebView2`로 지정한다 |
| 네이티브 DLL과 관리 어셈블리 로딩 | `WebView2Loader.dll`(x64)을 함께 배포한다. Markdig, WebView2 Core/WinForms는 `AppDomain.AssemblyResolve`로 플러그인 폴더에서 로드한다 |
| WebView2 런타임 미설치 | 초기화 실패를 잡아 안내 메시지만 표시한다. Notepad++는 계속 동작한다 |
| UI 스레드 차단 | `EnsureCoreWebView2Async` 등 초기화, AI 호출, 색인을 비동기나 백그라운드로 처리한다 |
| 임베딩 모델 일관성 | 색인과 검색에 같은 모델을 쓴다. 모델을 바꾸면 재색인한다 |

---

## 8. Convention Prerequisites

### 8.1 Existing Project Conventions

저장소에는 `LICENSE`만 있다. 컨벤션 문서는 아직 없다.

- [ ] `CLAUDE.md`에 코딩 컨벤션 섹션
- [ ] `docs/01-plan/conventions.md`
- [ ] `.editorconfig` (C# 스타일)
- [ ] `.gitignore` (bin/obj, `appsettings.local.json`, WebView2 UserData)

### 8.2 Conventions to Define/Verify

| Category | Current State | To Define | Priority |
|----------|---------------|-----------|:--------:|
| **Naming** | 없음 | 프로젝트·네임스페이스 접두어 `AIMarkdownPlusPlus.*`, 플러그인 이름 상수 위치 | High |
| **Folder structure** | 없음 | 7.3의 구조와 의존 규칙 | High |
| **메시지 type 규칙** | 없음 | `{영역}.{동작}` 형식 (`viewer.render`, `chat.stream`) | High |
| **브랜치/커밋** | 없음 | 단계별 브랜치(`feature/phase1-webview2`), 커밋 메시지는 한국어 + Conventional Commits 접두어 | Medium |
| **Error handling** | 없음 | 플러그인 경계에서 예외를 잡아 Notepad++가 죽지 않게 한다 | High |
| **비밀 정보** | 없음 | API 키는 DPAPI 저장소 또는 .gitignore 대상 파일에만 둔다 | High |

### 8.3 설정 항목

환경 변수는 쓰지 않는다. 설정은 `%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus\` 아래 파일에 저장한다.

| 설정 | 용도 | 기본값 | 단계 |
|------|------|--------|:----:|
| 테마 | 라이트 / 다크 / Notepad++ 따라가기 | Notepad++ 따라가기 | 1 |
| 스크롤 동기화 | 사용 여부 | 켜짐 | 1 |
| AI 기능 사용 | 채팅 탭·메뉴 표시 | 꺼짐 | 1 |
| 공급자 / 엔드포인트 / 모델 | AI 호출 대상 | 없음 | 2 |
| API 키 | DPAPI 암호화 저장 | 없음 | 2 |
| 색인 폴더 목록 / 임베딩 모델 | RAG 대상 | 없음 | 3 |

---

## 9. 실행 계획

아래 기간은 본업과 병행하는 사이드 프로젝트 기준의 가정이다. 1단계를 진행하면서 조정한다.

| 마일스톤 | 내용 | 예상 기간(가정) | 완료 조건 |
|----------|------|:---------------:|-----------|
| M0 | 원본 히스토리를 저장소로 가져오고 원본 구조를 분석해 변경 계획을 확정한다. DllExport를 4.8·x64 최소 샘플로 검증한다 | 1주 | 샘플 플러그인이 Notepad++ x64에서 로드된다 |
| M1 | 1단계: 솔루션 재구성, .NET 4.8, WebView2 교체, 코드 복사·하이라이팅·테마, 탭 구조와 AI 토글 | 2~3주 | SC-01, SC-02 |
| M2 | 2단계: AI 공급자 추상화(OpenAI 호환 + Claude), 설정 화면, 채팅 패널 | 3~4주 | SC-03, SC-04 |
| M3 | 3단계: 폴더 색인, RAG 검색, `@폴더` 연동 | 3~4주 | SC-05 |
| M4 | 선택 기능 (diff 적용, 에이전트 모드 등) | 미정 | 항목별로 정한다 |

**M1 커밋 단위**

1. 솔루션 재구성과 이름 변경
2. 프레임워크 업그레이드
3. WebView2 패널과 메시지 라우터
4. 미리보기 이전
5. 코드 블록 기능
6. 테마
7. 탭 구조와 AI 토글

**저장소 운영**

- 비공개 저장소에 원본 히스토리를 가져온다. 공개 저장소의 포크는 비공개로 만들 수 없고, 원본이 archived라 포크로 업데이트를 받을 이점도 없다.
- 원본 remote는 `upstream`으로 남긴다. 작업은 단계별 브랜치에서 한다.
- 현재 저장소에는 `Initial commit`(LICENSE)만 있다. 원본 히스토리를 가져오는 방법(히스토리 병합 또는 저장소 재생성)은 M0에서 정한다.

---

## 10. 오픈 이슈

| 이슈 | 상태 | 결정 시점 |
|------|------|-----------|
| 플러그인 최종 이름 | 해결: `AIMarkdownPlusPlus` | - |
| 2단계 AI 공급자 우선순위 | 해결: OpenAI 호환과 Claude 동시 구현 | - |
| Notepad++ 비트 수 | x64로 가정. 회사 PC에서 최종 확인 필요 | M0 |
| 회사의 외부 AI API 사용 정책 | 미확인. AI 기본값 꺼짐으로 대응 | M2 착수 전 |
| 개인메모비서(단독 exe)와 Core 공유 시점, 저장소 분리 여부 | 미정 | M3 이후 |
| 원본 히스토리를 현재 저장소에 가져오는 방법 | 미정 | M0 |
| 작업 영역 루트 폴더를 읽는 방법 (session.xml의 `FileBrowser` 구조와 기록 시점, 대상 Notepad++ 버전에서 확인) | 미검증. session.xml 읽기를 1순위로 가정. 안 되면 FR-30을 빼고 FR-29만 유지한다 | M3 착수 전 |

---

## 11. Next Steps

1. [ ] M0 수행: 원본 히스토리 가져오기, 원본 구조 분석, DllExport 검증
2. [ ] 1단계 Design 문서 작성 (`/pdca design ai-markdown-plusplus`)
3. [ ] 1단계 구현 착수 (`feature/phase1-webview2`)
4. [ ] M2 착수 전 사내 외부 AI 정책 확인

---

## Version History

| Version | Date | Changes | Author |
|---------|------|---------|--------|
| 0.1 | 2026-12-10 | Notion 기획(Markdownplusplus)을 바탕으로 초안 작성. 플러그인 이름, 공급자 우선순위, AI 기본값 확정 | tawool83 |
| 0.2 | 2026-12-10 | 색인 폴더 지정 방식 추가 (FR-29 현재 문서 폴더 추가, FR-30 작업 영역에서 가져오기), 관련 오픈 이슈 추가 | tawool83 |
| 0.3 | 2026-12-10 | 2~4단계를 ai-workspace-chat 계획으로 대체한다는 표시 추가 | tawool83 |
