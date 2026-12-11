# ai-workspace-chat Design Document

> **Summary**: 모듈이 자기 패널과 메뉴를 선언하는 구조로 바꿔 채팅을 별도 도킹 패널로 떼어내고, 작업 폴더 하나를 지정해 Notepad++ 폴더 창과 채팅 패널에 연결한다. AI 채팅, 색인 검색, 파일 작업은 구조와 경계만 정한다.
>
> **Project**: AIMarkdownPlusPlus
> **Version**: 0.1.0
> **Author**: tawool83
> **Date**: 2026-12-11
> **Status**: Draft
> **Planning Doc**: [ai-workspace-chat.plan.md](../../01-plan/features/ai-workspace-chat.plan.md)
> **선행 설계**: [ai-markdown-plusplus.design.md](ai-markdown-plusplus.design.md) v0.9 (1단계 뷰어). 이 문서에 없는 규칙은 그 문서를 따른다.

---

## Context Anchor

> 계획 문서에서 가져왔다. 구현 세션마다 다시 읽는다.

| Key | Value |
|-----|-------|
| **WHY** | 폴더에 쌓인 md 문서를 찾고 정리하는 일을 에디터 안에서 대화로 끝낸다. 채팅이 현재 문서 하나가 아니라 폴더 전체를 상대해야 한다. |
| **WHO** | 본인 1명. Notepad++를 상시 띄워두고 md 메모·운영 문서를 다루는 개발자/DBA. Windows 10/11, Notepad++ x64, 회사 PC(i7-12700, 64GB, 외장 GPU 없음). |
| **RISK** | ① AI가 파일을 잘못 고치거나 작업 폴더 밖을 건드린다. ② 회사 문서가 외부 AI로 나간다(사내 정책 미확인). ③ GPU 없는 PC에서 로컬 모델이 느리고 도구 호출이 불안정하다. ④ Notepad++ 폴더 창을 플러그인에서 여는 공식 방법이 확인되지 않았다. |
| **SUCCESS** | 미리보기와 채팅을 동시에 본다. 작업 폴더를 지정하면 폴더 창에 뜬다. 자연어 질문에 근거 파일과 함께 답한다. 정리 작업의 변경안을 확인하고 적용하며, 적용한 것을 되돌릴 수 있다. |
| **SCOPE** | A 채팅 패널 분리 → B 작업 폴더 → C AI 공급자와 채팅 → D 색인과 자연어 검색 → E 채팅으로 파일 작업. |

---

## 1. Overview

### 1.1 이 문서의 범위

| 단계 | 내용 | 이 문서에서의 깊이 |
|------|------|--------------------|
| A | 채팅 패널 분리 | 상세. 바로 구현한다 |
| B | 작업 폴더 | 상세. 바로 구현한다 |
| C | AI 공급자와 채팅 | 개요 (§12). 구조와 경계만 정한다 |
| D | 색인과 자연어 검색 | 개요 (§12) |
| E | 채팅으로 파일 작업 | 개요 (§12) |

C~E는 착수 전에 이 문서를 보강한다. 보강의 선행 조건(사내 정책, 임베딩 모델, 저장 방식)은 §13에 있다.

### 1.2 Design Goals

- 미리보기와 채팅이 서로 다른 도킹 패널에 있고, 따로 열고 닫고 배치한다.
- 패널이 늘어도 `PluginRoot`가 바뀌지 않는다. 모듈이 자기 패널과 메뉴를 선언한다.
- 1단계에서 확인한 동작(시작 실패 처리, 메뉴 숨김, 스모크 테스트, 저장된 도킹 배치)이 그대로 유지된다.
- 작업 폴더의 경로 검사를 B 단계에서 먼저 만들어, E 단계의 "폴더 밖은 건드리지 않는다"가 처음부터 한곳에서 지켜지게 한다.

### 1.3 Design Principles

- **선언은 데이터로, 동작은 모듈로.** 모듈의 이름, 패널, 메뉴는 의존 DLL 없이 읽을 수 있는 데이터(`ModuleManifest`)로 둔다. 의존 DLL이 빠져도 메뉴가 등록돼야 하기 때문이다(1단계 설계 §6.1).
- **패널 하나에 묶음 하나.** WebView2 호스트와 메시지 라우터를 `PanelHost` 하나가 소유한다. 도킹 폼은 `PluginRoot`가 만들어 넘긴다(시작 실패 안내에도 같은 폼을 쓰는데, 그때는 `PanelHost`가 없을 수 있다). 패널끼리는 메시지를 주고받지 않는다.
- **브라우저 프로세스는 하나.** 두 패널의 WebView2는 같은 `CoreWebView2Environment`를 쓴다.
- **모듈끼리는 모른다.** Viewer와 Chat은 서로를 참조하지 않는다. 작업 폴더는 Chat의 것이다.
- **검증하지 못한 것은 먼저 실험한다.** 폴더 창 연동과 패널 안 키 입력은 해당 module의 첫 작업으로 실험하고, 결과에 따라 정해 둔 순서로 방법을 고른다.

### 1.4 확인한 사실 (2026-12-11, 이 PC)

| 항목 | 결과 |
|------|------|
| 설치된 Notepad++ | 8.5.7 x64. 스모크용 포터블과 같은 버전 |
| `AIMarkdownPlusPlus.Core` | `netstandard2.0`, 내용은 `CoreInfo.cs` 하나. `dist`에 `AIMarkdownPlusPlus.Core.dll`이 이미 들어간다 |
| 연동 헤더(`Infrastructure/Npp`) | "폴더를 작업 영역으로" 창에 경로를 넘기는 `NPPM_*` 메시지가 없다. 폴더 선택 창을 띄우는 메뉴 명령만 있다 |
| 실행 중인 Notepad++에 `notepad++.exe -openFoldersAsWorkspace <폴더>` | 두 번째 프로세스가 명령을 넘기고 바로 종료하는 것까지 확인. 폴더 창에 실제로 떴는지는 눈으로 확인하지 못했다 |
| 설정 파일 | `MissingMemberHandling.Ignore`. 없어진 항목이 파일에 남아 있어도 읽는 데 문제가 없다 |
| 도킹 패널 등록 | `NppTbData.dlgID`에 메뉴 명령의 순번을 넣는다. Notepad++는 지난번에 열려 있던 패널을 이 순번의 명령을 호출해 다시 연다 |

---

## 2. Architecture

### 2.0 Architecture Comparison

| 기준 | A. 최소 변경 | **B. 모듈이 패널을 소유 (선택)** | C. 패널 묶음 |
|------|--------------|----------------------------------|--------------|
| 방식 | `PluginRoot`에 채팅용 한 벌을 더 둔다 | 모듈이 패널과 메뉴를 선언하고 `PluginRoot`는 목록을 돈다 | 묶음만 만들고 조립은 `PluginRoot`가 한다 |
| 바뀌는 범위 | 작다 | 크다 | 중간 |
| 유지보수 | 같은 코드가 두 벌 | 패널이 늘어도 `PluginRoot`가 그대로 | `PluginRoot`가 패널마다 바뀐다 |
| 위험 | 한쪽만 고치는 실수 | 1단계 흐름의 회귀 | 낮음 |

**선택: B.** 2026-12-11 사용자 결정.
**회귀 위험을 줄이는 방법**: module-1에서 동작을 바꾸지 않고 구조만 옮긴다(탭은 그대로 둔다). 1단계의 단위 테스트 139개와 스모크 테스트가 통과하는 것을 확인한 뒤 module-2에서 탭을 걷어내고 채팅 패널을 붙인다.

### 2.1 Component Diagram

```
Notepad++
 └─ PluginEntry (native export)
     └─ PluginRoot                      모듈 목록을 돌며 조립한다. 패널과 메뉴의 내용은 모른다
         ├─ MenuBuilder                 선언을 모아 메뉴 순서를 정한다
         ├─ WebEnvironment              CoreWebView2Environment 하나 (공유)
         │
         ├─ ModuleSlot "viewer"
         │   ├─ ViewerManifest          선언: 패널(index.html), 명령 5개
         │   ├─ DockPanelForm           (폼은 PluginRoot의 슬롯이 만든다)
         │   ├─ PanelHost               WebViewHost + MessageRouter
         │   └─ ViewerModule            (1단계) + 명령 실행
         │
         └─ ModuleSlot "chat"           AI 기능 사용이 꺼져 있으면 패널도 메뉴도 없다
             ├─ ChatManifest            선언: 패널(chat.html), 명령 3개
             ├─ PanelHost
             └─ ChatModule
                 └─ WorkspaceController     작업 폴더 상태, 폴더 창 연동
                     ├─ Core.Workspace      경로 검사, 파일 세기
                     └─ IFolderPanel        Notepad++ 폴더 창에 폴더를 연다
```

### 2.2 Data Flow

**패널 열기** (어느 모듈이든 같다)

```
메뉴 "채팅 열기/닫기"
  → PluginRoot: 명령 순번으로 ModuleSlot을 찾는다
  → 시작 실패 상태인가? → 안내하고 끝
  → 모듈을 쓸 수 있는가? (chat: AiEnabled) → 아니면 아무것도 하지 않는다
  → PanelHost.Toggle()
      처음이면: DockPanelForm 등록 → WebViewHost 생성(공유 환경, chat.html)
      → 웹이 app.ready → PanelHost가 app.init 전송 → 모듈.OnWebReady()
  → 메뉴 체크 표시 갱신
```

**작업 폴더 지정**

```
메뉴 "작업 폴더 지정..." 또는 채팅 패널의 버튼(chat.pickWorkspace)
  → 폴더 선택 창 → WorkspacePath.TryCreate(경로)
  → 설정에 저장 (WorkFolder)
  → IFolderPanel.Open(경로)             Notepad++ 폴더 창에 표시
  → WorkspaceScanner.ScanAsync(경로)    백그라운드에서 파일 수를 센다
  → chat.workspace { state, name, path, fileCount, ... } 전송
```

### 2.3 Dependencies

| Component | Depends On | Purpose |
|-----------|-----------|---------|
| `PluginRoot` | `ModuleManifest`, `MenuBuilder`, `PanelHost`, `WebEnvironment`, 모듈 | 조립 |
| `PanelHost` | `DockPanelForm`, `WebViewHost`, `MessageRouter` | 패널 하나의 수명 관리 |
| `WebViewHost` | `WebEnvironment` | 공유 환경으로 컨트롤 생성 |
| `ChatModule` | `ModuleContext`, `Core.Workspace` | 채팅 패널의 내용 |
| `Core.Workspace` | BCL만 | 경로 검사, 파일 세기 |
| `NppFolderPanel` | Notepad++ 핸들, `IUiDispatcher` | 폴더 창 연동 |

새 패키지는 없다. A, B 단계에서 `AIMarkdownPlusPlus.Core`에 처음으로 코드가 들어간다.

### 2.4 솔루션 구조 (A, B 단계에서 바뀌는 것)

```
src/AIMarkdownPlusPlus.Core/
└─ Workspace/
    ├─ WorkspacePath.cs               [신규] 작업 폴더 경로. 정규화, 폴더 안인지 검사
    ├─ NativeFiles.cs                 [신규] 폴더 읽기(FindFirstFile). 링크와 OneDrive 항목을 구분한다
    ├─ WorkspaceScanner.cs            [신규] 파일 세기 (제외 규칙, 상한)
    └─ WorkspaceSummary.cs            [신규] 세기 결과

src/AIMarkdownPlusPlus.NppPlugin/
├─ PluginRoot.cs                      [변경] 모듈 목록 기반 조립
├─ SmokeProbe.cs                      [변경] 탭 확인 제거, 채팅 패널 확인 추가
├─ Infrastructure/
│   ├─ Abstractions/
│   │   ├─ IPanel.cs                  [신규] 모듈이 보는 자기 패널
│   │   ├─ IModuleMenu.cs             [신규] 모듈이 자기 명령의 체크 표시를 바꾼다
│   │   ├─ IFolderPanel.cs            [신규] Notepad++ 폴더 창
│   │   └─ IDialogService.cs          [변경] ShowFolderPicker, Confirm 추가
│   ├─ Modules/
│   │   ├─ ModuleManifest.cs          [신규] ModuleManifest, PanelSpec, MenuCommandSpec
│   │   ├─ MenuBuilder.cs             [신규] 선언 → 메뉴 항목 목록
│   │   ├─ IFeatureModule.cs          [변경] Execute 추가
│   │   └─ ModuleContext.cs           [변경] Panel, Menu, FolderPanel 추가
│   ├─ Docking/
│   │   ├─ PanelHost.cs               [신규]
│   │   └─ DockPanelForm.cs           [변경] 제목을 인자로 받는다
│   ├─ Web/
│   │   ├─ WebEnvironment.cs          [신규]
│   │   └─ WebViewHost.cs             [변경] 환경과 페이지를 인자로 받는다
│   ├─ NppAdapters/
│   │   ├─ NppFolderPanel.cs          [신규]
│   │   └─ WinFormsServices.cs        [변경] 폴더 선택 창, 확인 창
│   └─ Settings/
│       ├─ PluginSettings.cs          [변경] ActiveTab 제거, WorkFolder 추가, SchemaVersion 2
│       └─ SettingsDialog.cs          [변경] AI 탭에 작업 폴더
├─ Viewer/
│   ├─ ViewerManifest.cs              [신규]
│   └─ ViewerModule.cs                [변경] Execute, viewer.config 전송
├─ Chat/
│   ├─ ChatManifest.cs                [신규]
│   ├─ ChatModule.cs                  [변경] 빈 모듈 → 채팅 패널의 주인
│   └─ WorkspaceController.cs         [신규]
└─ assets/
    ├─ index.html                     [변경] 탭 바, 채팅 영역 제거
    ├─ chat.html                      [신규]
    ├─ js/shell.js                    [신규] app.js에서 공통 부분(ready, init, 테마, 오류 보고)을 옮긴다
    ├─ js/app.js                      [변경] 미리보기 페이지의 진입점. 탭 코드 제거
    ├─ js/chat-app.js                 [신규] 채팅 페이지의 진입점
    ├─ js/chat.js                     [신규]
    ├─ js/viewer.js                   [변경] 탭 숨김 처리 제거, viewer.config 처리
    ├─ css/app.css                    [변경] 탭 바 스타일 제거
    └─ css/chat.css                   [신규]
```

---

## 3. Data Model

### 3.1 모듈 선언

```csharp
// Infrastructure/Modules/ModuleManifest.cs
// 이 파일의 형식은 string, int, bool과 서로만 참조한다. 의존 DLL의 형식을 쓰지 않는다.
public sealed class ModuleManifest
{
    public string Name { get; }                 // "viewer", "chat". 메시지 type의 접두어
    public bool RequiresAi { get; }             // true면 AiEnabled가 꺼져 있을 때 패널과 명령이 없다
    public PanelSpec Panel { get; }             // 패널이 없으면 null
    public IReadOnlyList<MenuCommandSpec> Commands { get; }
}

public sealed class PanelSpec
{
    public string Title { get; }                // 도킹 패널의 제목
    public string Page { get; }                 // "index.html", "chat.html"
    public string ToggleCommandKey { get; }     // 이 패널을 여닫는 명령의 Key
    public bool ServesDocumentImages { get; }   // doc.aimdpp.example 요청을 처리하는가
    public PanelSide DefaultSide { get; }       // 처음 열 때 붙는 자리. Right 또는 Bottom
}

public sealed class MenuCommandSpec
{
    public string Key { get; }                  // 모듈 안에서 유일. 예: "toggle", "pickWorkspace"
    public string Text { get; }
    public int Order { get; }                   // 메뉴 안의 위치. 백의 자리가 같으면 같은 묶음
    public bool Checkable { get; }
}
```

선언은 `Viewer/ViewerManifest.cs`, `Chat/ChatManifest.cs`의 정적 클래스에 둔다. 모듈 클래스(`ViewerModule`) 안에 두지 않는다. 모듈 클래스는 Markdig 같은 의존 DLL의 형식을 필드로 가지므로, 그 DLL이 없을 때 선언까지 읽지 못하게 되기 때문이다.

### 3.2 메뉴 구성

`MenuBuilder`가 모든 선언의 명령과 `PluginRoot`의 공통 명령(설정, 정보)을 `Order` 순으로 늘어놓고, 백의 자리가 바뀌는 곳에 구분선을 넣는다.

| 순번 | Order | 모듈 | Key | 표시 | 비고 |
|:----:|:-----:|------|-----|------|------|
| 0 | 100 | viewer | `toggle` | 미리보기 열기/닫기 | 체크. 미리보기 패널의 `dlgID` |
| 1 | 110 | chat | `toggle` | 채팅 열기/닫기 | 체크. 채팅 패널의 `dlgID`. AI가 꺼져 있으면 없음 |
| 2 | 120 | chat | `pickWorkspace` | 작업 폴더 지정... | AI가 꺼져 있으면 없음 |
| 3 | 130 | chat | `useCurrentFolder` | 현재 문서의 폴더를 작업 폴더로 | AI가 꺼져 있으면 없음 |
| 4 | | | | (구분선) | |
| 5 | 200 | viewer | `syncScroll` | 스크롤 동기화 | 체크 |
| 6 | | | | (구분선) | |
| 7 | 300 | viewer | `exportHtml` | HTML로 내보내기... | |
| 8 | 310 | viewer | `exportPdf` | PDF로 내보내기... | |
| 9 | 320 | viewer | `copyHtml` | HTML로 클립보드에 복사 | |
| 10 | | | | (구분선) | |
| 11 | 900 | (root) | `settings` | 설정... | |
| 12 | 910 | (root) | `about` | 정보 | |

**지켜야 할 것**

- 순번 0과 1은 1단계와 같다(미리보기, 채팅). Notepad++가 저장해 둔 도킹 배치가 이 순번을 쓰므로 바꾸지 않는다. 단위 테스트로 고정한다.
- AI 전용 명령은 구분선 없이 한 묶음 안에 둔다. 숨겨도 구분선이 겹치지 않는다.
- 명령은 플러그인이 로드될 때 한 번 모두 등록한다. 숨기는 것은 1단계의 `PluginMenu.SetCommandVisible`을 그대로 쓴다.

### 3.3 설정 (`PluginSettings`)

| 항목 | 변경 | 형식 | 기본값 | 설명 |
|------|------|------|--------|------|
| `SchemaVersion` | 변경 | int | 2 | |
| `ActiveTab` | 삭제 | | | 파일에 남아 있어도 무시된다 |
| `WorkFolder` | 추가 | string | `""` | 작업 폴더의 절대 경로. 비어 있으면 지정하지 않은 것 |
| `AiEnabled` | 유지 | bool | false | 이름은 그대로. 뜻이 "채팅 패널과 작업 폴더 메뉴를 쓴다"로 넓어진다 |

- 이관 코드는 두지 않는다. `SchemaVersion`이 1인 파일을 읽으면 `ActiveTab`은 버려지고 `WorkFolder`는 기본값이 되며, 다음 저장 때 2로 쓰인다.
- `Normalize()`: `WorkFolder`의 앞뒤 공백을 지운다. 경로가 유효한지는 여기서 검사하지 않는다(폴더가 잠시 없을 수 있다. 예: 연결이 끊긴 드라이브).

### 3.4 작업 폴더 (`Core.Workspace`)

```csharp
public sealed class WorkspacePath
{
    public string Root { get; }                         // 정규화된 절대 경로. 끝에 구분자가 없다

    // 절대 경로가 아니거나, 드라이브 루트이거나, 형식이 잘못됐으면 false
    public static bool TryCreate(string path, out WorkspacePath workspace, out string reason);

    // 작업 폴더 안의 상대 경로 또는 절대 경로를 받아, 폴더 안이면 절대 경로를 돌려준다.
    // "..", 다른 드라이브, UNC, 폴더 밖을 가리키는 링크는 false.
    public bool TryResolve(string path, out string fullPath);

    public string ToRelative(string fullPath);          // 표시용. 구분자는 "/"
}

public sealed class WorkspaceSummary
{
    public bool Exists { get; }             // 폴더가 있는가. 없으면 나머지는 0
    public int FileCount { get; }           // 제외 규칙을 통과한 전체 파일 수
    public int DocumentCount { get; }       // 그중 md, markdown, txt
    public bool Truncated { get; }          // 상한에 걸려 세다 말았다
    public int SkippedFolders { get; }      // 읽을 수 없어 건너뛴 폴더 수 (로그용)
}
```

**경로 규칙** (E 단계의 FR-24가 이 클래스를 쓴다. B 단계에서 테스트까지 끝낸다)

- 비교는 `Path.GetFullPath`로 정규화한 뒤, 루트에 구분자를 붙인 접두어로 대소문자 구분 없이 한다. `C:\notes`가 `C:\notes2`를 포함한다고 판단하지 않게 한다.
- 드라이브 루트(`C:\`)와 사용자 프로필 폴더 자체는 작업 폴더로 받지 않는다. 실수로 너무 큰 범위를 지정하는 것을 막는다.
- UNC 경로는 작업 폴더로 받지 않는다(응답 없는 공유에서 UI가 멈추는 문제. 1단계의 이미지 규칙과 같은 이유).
- **링크**(심볼릭 링크, 정션)는 세지도 따라가지도 않는다. `TryResolve`는 경로의 중간 폴더나 대상이 링크이면 거부한다.
- 재분석 지점 전체를 막지는 않는다(module-3에서 바꿈). OneDrive 폴더의 파일과 폴더도 재분석 지점이라, 특성만 보고 막으면 OneDrive 안의 작업 폴더는 비어 보인다. 그래서 `NativeFiles`가 `FindFirstFile`로 재분석 지점의 종류를 읽어 심볼릭 링크와 정션만 가려낸다. 종류를 읽지 못하면 링크로 본다.

**세기 규칙** (`WorkspaceScanner`)

- 제외: 이름이 `.`으로 시작하는 폴더(`.git` 등), 숨김·시스템 특성이 있는 폴더와 파일.
- 상한: 파일 20,000개 또는 2초. 넘으면 `Truncated = true`로 멈춘다. 채팅 패널은 "20,000개 이상"으로 표시한다.
- `Task.Run`에서 돈다. 취소할 수 있다(`CancellationToken`). 작업 폴더가 바뀌면 진행 중인 것을 취소한다.
- 접근이 거부된 폴더는 건너뛴다.

### 3.5 사용자 데이터 폴더

A, B 단계에서는 `settings.json` 외에 새로 쓰는 것이 없다. `chats\`, `index\`, `backups\`는 C~E에서 추가한다(§12).

---

## 4. 메시지 규격과 핵심 동작

### 4.1 메시지 형식

1단계와 같다(`{ type, payload }`). 달라지는 것은 **라우터가 패널마다 하나**라는 점이다. 미리보기 페이지는 `viewer.*`, 채팅 페이지는 `chat.*`만 주고받고, `app.*`는 두 페이지가 각자의 `PanelHost`와 주고받는다.

### 4.2 `app.*` (두 패널 공통, `PanelHost`가 처리)

**호스트 → 웹**

| type | payload | 1단계와의 차이 |
|------|---------|----------------|
| `app.init` | `{ panel, theme, pluginName, version }` | `customCss`, `aiEnabled`, `activeTab` 삭제. `panel`(`"viewer"` 또는 `"chat"`) 추가 |
| `app.theme` | `{ theme }` | `customCss` 삭제 |

**웹 → 호스트**

| type | payload | 1단계와의 차이 |
|------|---------|----------------|
| `app.ready` | `{}` | 같다 |
| `app.initialized` | `{ panel, theme }` | `aiEnabled`, `activeTab` 삭제 |
| `app.error` | `{ message, source, line }` | 같다. 로그에 패널 이름을 함께 남긴다 |

삭제: `app.config`, `app.tabChanged`.

### 4.3 `viewer.*` (바뀌는 것만)

| 방향 | type | payload | 설명 |
|------|------|---------|------|
| 호스트 → 웹 | `viewer.config` | `{ customCss }` | 신규. 사용자 CSS는 미리보기에만 적용한다. `OnWebReady`와 설정 변경 때 보낸다 |

나머지 `viewer.*`는 1단계 설계 §4.2 그대로다.

### 4.4 `chat.*` (A, B 단계)

**호스트 → 웹**

| type | payload | 설명 |
|------|---------|------|
| `chat.workspace` | `{ state, name, path, fileCount, documentCount, truncated, scanning }` | 작업 폴더 상태. `state`는 `none`(지정 안 함), `ok`, `missing`(폴더가 없거나 접근할 수 없음). `scanning`이 `true`이면 세는 중이고 수치는 `null`이다 |
| `chat.notice` | `{ kind, text }` | 패널 위쪽에 한 줄 안내. `kind`는 `info`, `error`. 예: 폴더 창을 열지 못했을 때의 안내 |

**웹 → 호스트**

| type | payload | 설명 |
|------|---------|------|
| `chat.pickWorkspace` | `{}` | "작업 폴더 지정" 버튼. 메뉴 명령과 같은 동작 |
| `chat.revealWorkspace` | `{}` | "폴더 창에서 보기" 버튼. `IFolderPanel.Open`을 다시 부른다 |
| `chat.rendered` | `{ state, scanning, documentCount }` | `chat.workspace`를 화면에 반영했다. 스모크 테스트의 통과 기준. `scanning`이 `true`인 보고는 건너뛰고 세기가 끝난 보고를 기다린다 |

C 단계에서 `chat.send`, `chat.delta` 등을 추가한다(§12.1).

### 4.5 핵심 동작

#### 패널의 수명 (`PanelHost`)

- **만드는 때**: 그 패널을 처음 열 때. 플러그인 로드 시점에는 폼도 WebView2도 만들지 않는다(1단계와 같다).
- **`app.ready`를 받으면**: `WebViewHost.NotifyPageReady()` → `app.init` 전송 → 모듈의 `OnWebReady()`.
- **닫기**: 패널을 숨긴다. WebView2는 그대로 둔다(1단계와 같다).
- **테마**: Notepad++ 다크 모드나 설정이 바뀌면 `PluginRoot`가 열려 있는 모든 `PanelHost`에 `app.theme`을 보낸다. 값이 같으면 보내지 않는다.
- **모듈을 쓸 수 없게 되면** (설정에서 AI를 끔): 패널이 열려 있으면 숨기고, 메뉴 명령을 숨긴다. WebView2는 Notepad++를 끌 때까지 둔다. 다시 켜면 메뉴가 돌아오고, 패널은 사용자가 연다.
- **Notepad++가 시작하면서 패널을 다시 열 때**: Notepad++는 지난번에 열려 있던 패널의 명령을 호출한다. 채팅 패널이 열린 채로 끄고 그 사이 AI를 껐다면 이 호출이 온다. 쓸 수 없는 모듈의 명령은 **아무것도 하지 않고 끝낸다**(안내 창도 띄우지 않는다. 시작할 때마다 뜨면 안 된다).

#### 공유 환경 (`WebEnvironment`)

- `CoreWebView2Environment.CreateAsync(null, userDataFolder, null)`를 한 번만 부르고 그 `Task`를 보관한다. 두 `WebViewHost`가 같은 `Task`를 기다린다.
- `SetLoaderDllFolderPath`도 여기서 한 번만 부른다. 이 함수는 WebView2의 다른 API를 쓴 뒤에 다시 부르면 예외를 던진다(module-2의 스모크에서 두 번째 패널이 이 예외로 뜨지 않는 것을 잡았다).
- 만들기에 실패하면 `Task`를 버려, 다음에 패널을 열 때 다시 시도한다(1단계의 `RetryIfFailed`와 맞춘다).
- 가상 호스트 매핑, CSP, 리소스 요청 필터는 `WebViewHost`마다 설정한다(컨트롤 단위 설정이다).
- 채팅 패널은 `ServesDocumentImages = false`다. `doc.aimdpp.example` 요청은 404로 끝낸다. 원격 이미지 차단은 미리보기와 같은 설정(`AllowRemoteImages`)을 따른다.
- 브라우저 프로세스가 죽으면 두 컨트롤 모두 `ProcessFailed`를 받는다. 복구는 1단계 규칙대로 컨트롤마다 한다(연속 3회 실패면 멈춤). 죽은 프로세스의 환경을 다시 쓸 수 있는지 확인하지 않고, 먼저 복구하는 쪽이 `WebEnvironment.Invalidate`로 환경을 버려 새로 만들고 다른 쪽은 그 새 환경을 받는다.

#### 시작 실패 (의존 DLL 누락)

1단계 설계 §6.1의 동작을 유지한다.

- 메뉴는 선언(`ModuleManifest`)만으로 등록하므로 실패 상태에서도 전부 등록된다.
- 실패 상태에서는 어느 명령이든 `PluginRoot`가 먼저 가로채 안내한다. "미리보기 열기/닫기"는 안내 패널을, 나머지는 안내 창을 띄운다. "채팅 열기/닫기"와 작업 폴더 명령은 `NPPN_READY`에서 숨긴다.
- 모듈 생성과 `Initialize`는 `NoInlining` 메서드 안에서 하고 예외를 잡는다. 한 모듈이 실패하면 전체를 실패로 본다(1단계와 같다).

#### 작업 폴더 지정 (`WorkspaceController`)

1. 폴더 선택 창(`IDialogService.ShowFolderPicker`). 처음 위치는 현재 작업 폴더, 없으면 현재 문서의 폴더.
2. `WorkspacePath.TryCreate`. 실패하면 이유를 안내 창으로 보여주고 끝낸다.
3. 파일 수를 센다. `Truncated`이면 "파일이 20,000개가 넘습니다. 그래도 이 폴더를 쓸까요?"를 확인한다.
4. 설정에 저장하고 `IFolderPanel.Open`을 부른다.
5. `chat.workspace`를 보낸다. 채팅 패널이 닫혀 있으면 보내지 않고, 열릴 때(`OnWebReady`) 현재 상태를 보낸다.

- "현재 문서의 폴더를 작업 폴더로": 1번을 건너뛴다. 현재 문서가 저장되지 않은 새 문서면 안내하고 끝낸다.
- 설정 창에서 경로를 바꾼 경우: `OnSettingsChanged`에서 `WorkFolder`가 달라졌으면 2, 4, 5번을 한다. **3번의 확인은 하지 않는다**(module-3에서 바꿈). 설정 창은 확인을 누를 때 경로 규칙만 검사하고, 큰 폴더는 채팅 패널에 "20,000개 이상"으로 보여준다. 설정 창 안에서 최대 2초를 세며 멈추는 것보다 낫다고 봤다.
- 같은 폴더를 다시 고르면 저장하지 않고 폴더 창만 다시 보여준 뒤 수를 새로 센다.
- 채팅 패널을 다시 열 때마다(`OnPanelVisibilityChanged(true)`) 폴더가 있는지 확인하고 수를 새로 센다.
- **플러그인 시작 시**: `IFolderPanel.Open`을 부르지 않는다. 지난번의 폴더 창 상태는 Notepad++가 스스로 복원한다(검증 항목. §13). 채팅 패널이 열릴 때 폴더가 있는지만 확인해 `ok` 또는 `missing`을 보낸다.
- **폴더가 사라진 경우** (`missing`): 설정은 지우지 않는다. 채팅 패널이 "폴더를 찾을 수 없습니다"와 "다시 지정" 버튼을 보여준다.

#### 폴더 창 연동 (`IFolderPanel`)

```csharp
public interface IFolderPanel
{
    // Notepad++의 "폴더를 작업 영역으로" 창에 폴더를 추가하고 창을 보여준다.
    // 열지 못했으면 false. 호출자가 직접 여는 방법을 안내한다.
    bool Open(string directory);
}
```

공식 메시지가 없으므로 module-3의 첫 작업으로 아래 후보를 **포터블 Notepad++(`-multiInst`)에서 실험**하고, 통과한 것 중 위에 있는 것을 쓴다.

| 순위 | 방법 | 장점 | 걸리는 점 |
|:----:|------|------|-----------|
| 1 | 자기 Notepad++ 창에 `WM_DROPFILES`를 보낸다(폴더 하나를 끌어다 놓은 것과 같다) | 같은 프로세스의 창에 보내므로 대상이 정확하다. Windows의 공개 규격이다 | Notepad++ 환경 설정 "폴더를 끌어다 놓으면 폴더 안의 파일을 모두 연다"가 켜져 있으면 파일이 전부 열린다. 이 설정을 읽을 수 있는지, 메인 창이 이 메시지를 받는지 확인해야 한다 |
| 2 | `notepad++.exe -openFoldersAsWorkspace "<폴더>"`를 실행한다 (`NPPM_GETNPPFULLFILEPATH`로 경로를 얻는다) | 공식 명령줄 인자다. 8.5.7에서 명령이 전달되는 것까지 확인했다 | Notepad++가 여러 개 떠 있으면 다른 창으로 갈 수 있다. 자동 테스트에서는 쓰지 않는다 |
| 3 | 열지 않고 안내만 한다 ("보기 > 폴더를 작업 영역으로"에서 직접 추가) | 항상 된다 | FR-06을 채우지 못한다. SC-02가 "부분 충족"이 된다 |

**실험 결과 (2026-12-11, 포터블 Notepad++ 8.5.7, `-multiInst`)**

- **1번이 된다.** 메인 창에 `WM_DROPFILES`를 `PostMessage`로 보내면 "Folder as Workspace" 창이 열리고 폴더가 추가된다. 파일은 열리지 않는다. Notepad++가 끄면서 `config.xml`의 `<FileBrowser>`에 그 폴더를 저장하는 것도 확인했다.
- 환경 설정은 읽을 수 있다. `config.xml`의 `isFolderDroppedOpenFiles`다. `config.xml`은 플러그인 설정 폴더의 세 단계 위에 있다(설치판 `%APPDATA%\Notepad++`, 포터블은 실행 파일 폴더).
- 그 설정을 `yes`로 바꾸고 실행하면 메시지를 보내지 않고 `chat.notice`로 직접 여는 방법을 안내한다. 파일이 열리지 않는 것을 화면으로 확인했다.

**고른 방법: 1번. 쓸 수 없으면 3번(안내). 2번은 구현하지 않았다.**

- 1번은 `isFolderDroppedOpenFiles`가 `no`로 읽힐 때만 쓴다. `yes`이거나, 항목이 없거나, 파일을 읽지 못하면 3번이다. 파일 수백 개가 열리는 사고가 안내 한 줄보다 훨씬 나쁘다.
- 2번(명령줄)을 뺀 이유: 다른 Notepad++ 창으로 갈 수 있고(이 문서의 §1.4 실험에서 실제로 그랬다), 2번이 필요한 경우는 사용자가 위 환경 설정을 켠 드문 경우뿐이다. 그 경우는 안내로 충분하다고 봤다.
- 놓은 자리의 좌표는 지금 쓰는 편집 뷰의 가운데로 준다. Notepad++는 이 좌표로 뷰를 골라 포커스를 옮기므로, 다른 값을 주면 뷰를 둘로 나눠 쓸 때 포커스가 넘어간다.
- **남은 위험**: Notepad++는 `config.xml`을 끌 때 쓴다. 사용자가 이번 실행 중에 그 환경 설정을 켰다면 파일에는 아직 `no`로 남아 있어 메시지가 나가고 파일이 열릴 수 있다. Notepad++가 한꺼번에 여는 파일이 많으면(200개 이상) 먼저 묻는 것으로 알고 있으나 확인하지 않았다.
- **확인하지 못한 것**: 재시작 뒤에 폴더 창이 다시 보이는지. `-multiInst`로 띄운 Notepad++는 패널 배치를 저장하지도 되돌리지도 않아서 이 방법으로는 볼 수 없었다(폴더 목록이 `config.xml`에 저장되는 것까지만 봤다). 사용 중인 Notepad++에서 직접 확인해야 한다.
- `Open`의 반환값은 "요청을 보냈다"는 뜻이다. 폴더 창이 실제로 떴는지는 플러그인이 알 수 없다.
- 폴더 창에 다른 폴더가 이미 있으면 **추가**한다. 이전 작업 폴더는 폴더 창에 남는다(플러그인이 지울 방법이 없다). 채팅 패널의 안내에 "이전 폴더는 폴더 창에서 직접 제거"를 한 번 보여준다.
- `Open`은 UI 스레드에서 부르고, 프로세스 실행은 기다리지 않는다.

#### 패널 안 키 입력 (module-2의 첫 작업)

채팅 패널에는 입력창이 생긴다. 1단계에서는 패널 안에 입력할 곳이 없어 확인하지 않았다. module-2에서 `chat.html`에 입력창(`<textarea>`)을 넣자마자 아래를 확인한다.

| 확인 | 기대 |
|------|------|
| 한글 입력(조합 중 글자, 조합 중 Enter) | 글자가 깨지거나 두 번 들어가지 않는다 |
| Enter, Shift+Enter, Tab, 방향키, Backspace, Delete | 입력창에서 동작한다. Notepad++ 에디터로 새지 않는다 |
| Ctrl+C / X / V / A / Z | 입력창에 적용된다. 에디터의 문서가 바뀌지 않는다 |
| Ctrl+S, Ctrl+N, F3 등 Notepad++ 단축키 | 입력창에 포커스가 있을 때 어떻게 되는지 기록한다(동작하지 않아도 결함으로 보지 않는다) |
| 패널을 클릭하면 포커스가 오고, 에디터를 클릭하면 돌아간다 | |
| 패널을 떼어 띄운 상태(floating)에서도 같다 | |

**결과 (2026-12-11)**: 입력창을 넣었고 화면에 뜨는 것까지 확인했다. 표의 항목은 실제 키보드로 눌러야 하므로 **아직 확인하지 못했다**. 사용자 확인이 필요하다.

문제가 있으면 그때 대책을 정해 이 절에 기록한다. 후보: `CoreWebView2Controller.AcceleratorKeyPressed`에서 걸러내기, 패널 폼의 `PreProcessMessage` 조정. A 단계의 입력창은 이 확인과 C 단계 준비를 위한 것이고, 보내기 버튼은 비활성이다.

---

## 5. UI/UX Design

### 5.1 Screen Layout

**미리보기 패널**: 1단계에서 탭 바만 없어진다. AI가 꺼진 상태의 1단계 화면과 같다.

**채팅 패널** (기본 위치: **아래쪽**. 미리보기와 같은 오른쪽에 붙이면 Notepad++ 8.5.7이 두 패널을 탭으로 겹쳐 하나만 보인다는 것을 module-2에서 확인했다. 처음부터 둘 다 보이게 아래에 붙이고, 그 뒤의 배치는 사용자가 끌어서 정한다. 아래 그림은 오른쪽으로 옮겼을 때의 모양이다)

```
┌ AI 채팅 ─────────────────────────────────┐
│ 📁 notes                    [폴더 창에서 보기] [변경]
│    C:\work\notes                          │
│    문서 132개 · 전체 파일 148개            │
├──────────────────────────────────────────┤
│                                          │
│   작업 폴더가 준비됐습니다.                │
│   AI 공급자 설정은 다음 단계에서           │
│   추가됩니다.                             │
│                                          │
├──────────────────────────────────────────┤
│ ┌──────────────────────────────────────┐ │
│ │ (입력창. A, B 단계에서는 보내기 비활성) │ │
│ └──────────────────────────────────────┘ │
│                                 [보내기]  │
└──────────────────────────────────────────┘
```

상태별 머리 영역

| `state` | 표시 |
|---------|------|
| `none` | "작업 폴더를 지정하면 그 폴더의 문서를 상대로 대화할 수 있습니다." + [작업 폴더 지정] |
| `ok`, 세는 중 | 폴더 이름, 경로, "파일을 세는 중..." |
| `ok` | 폴더 이름, 경로, "문서 N개 · 전체 파일 M개" (`truncated`면 "20,000개 이상") + [폴더 창에서 보기] [변경] |
| `missing` | "폴더를 찾을 수 없습니다: 경로" + [다시 지정] |

- 경로가 길면 가운데를 줄여 보여주고, 전체 경로는 `title`로 둔다.
- 아이콘은 글자 대신 CSS로 그린다(오프라인 자산 규칙. 외부 글꼴이나 이미지를 쓰지 않는다).

**플러그인 메뉴**: §3.2의 표.

**설정 창**: AI 탭이 바뀐다.

```
│ AI:       AI 기능 사용 [ ]                       │
│           켜면 채팅 패널과 작업 폴더 메뉴가 생깁니다.
│           작업 폴더 [C:\work\notes        ] [찾아보기...]
│           (공급자 설정은 다음 단계에서 추가)       │
```

- "작업 폴더" 줄은 "AI 기능 사용"이 꺼져 있으면 비활성이다.
- 확인을 누를 때 경로를 검사한다(`WorkspacePath.TryCreate`). 잘못됐으면 창을 닫지 않고 이유를 보여준다. 빈 값은 "지정 안 함"으로 받는다.

### 5.2 User Flow

```
설정 > AI 기능 사용 켬
  → 메뉴에 "채팅 열기/닫기", "작업 폴더 지정...", "현재 문서의 폴더를 작업 폴더로"가 생긴다
  → 채팅 열기 → 패널이 "작업 폴더를 지정하면..."을 보여준다
  → [작업 폴더 지정] → 폴더 선택
  → Notepad++ 폴더 창에 폴더가 뜨고, 채팅 패널에 폴더 이름과 파일 수가 나온다
  → Notepad++를 껐다 켠다 → 폴더 창, 채팅 패널, 미리보기 패널이 그대로 돌아온다
```

### 5.3 Component List

| Component | Location | Responsibility |
|-----------|----------|----------------|
| `ModuleManifest` 등 | `Infrastructure/Modules` | 모듈의 선언 (데이터) |
| `MenuBuilder` | `Infrastructure/Modules` | 선언 → 정렬된 메뉴 항목 목록. 순수 함수. Notepad++를 모른다 |
| `PanelHost` | `Infrastructure/Docking` | 패널 하나의 WebView2, 라우터. `app.*` 처리. `IPanel` 구현. 폼은 받아서 쓴다 |
| `WebEnvironment` | `Infrastructure/Web` | 공유 환경 |
| `NppFolderPanel` | `Infrastructure/NppAdapters` | `IFolderPanel` 구현 |
| `ViewerManifest` | `Viewer` | 미리보기의 선언 |
| `ChatManifest` | `Chat` | 채팅의 선언 |
| `ChatModule` | `Chat` | `chat.*` 처리, 명령 실행 |
| `WorkspaceController` | `Chat` | 작업 폴더의 상태와 흐름 |
| `WorkspacePath`, `WorkspaceScanner` | `Core/Workspace` | 경로 검사, 파일 세기 |
| `shell.js` | `assets/js` | 두 페이지 공통: ready, init, 테마, 오류 보고 |
| `chat.js`, `chat-app.js` | `assets/js` | 채팅 페이지 |

**모듈 계약의 변경**

```csharp
public interface IFeatureModule
{
    string Name { get; }
    void Initialize(ModuleContext context);
    void Execute(string commandKey);            // [신규] 메뉴 명령. 패널 여닫기(toggle)는 오지 않는다
    void OnNotification(NppNotification notification);
    void OnPanelVisibilityChanged(bool visible);
    void OnWebReady();
    void OnSettingsChanged(PluginSettings settings);
    void Shutdown();
}

public sealed class ModuleContext
{
    // 기존: Host, Editor, Web, Page, Settings, Clipboard, Dialogs, Ui
    public IPanel Panel { get; }                // [신규] 자기 패널. Show(), Hide(), IsVisible
    public IModuleMenu Menu { get; }            // [신규] SetChecked(commandKey, value)
    public IFolderPanel FolderPanel { get; }    // [신규]
}
```

- `ModuleContext`는 모듈마다 하나씩 만든다. `Web`과 `Page`는 그 모듈의 패널 것이다. `Panel`과 `Menu`는 생성자의 선택 인자이고, 주지 않으면 아무것도 하지 않는 구현이 들어간다(테스트용).
- 체크 표시는 모듈이 `Menu.SetChecked`로 정한다. 메뉴가 만들어지기 전(`Initialize`)에 정한 값은 `PluginRoot`가 기억했다가 명령을 등록할 때와 `NPPN_READY`에 적용한다.
- 패널 여닫기는 `PluginRoot`와 `PanelHost`가 처리한다. 모듈은 `OnPanelVisibilityChanged`로 결과만 받는다.
- `Execute`가 `async` 작업을 시작하면(내보내기) 모듈이 스스로 예외를 잡아 안내한다. 1단계의 `RunExport`가 `ViewerModule` 안으로 옮겨진다.
- 추가되는 추상화: `INppHost.OpenFile(path)`(C 단계의 근거 파일 열기에도 쓴다. B 단계에서는 쓰는 곳이 없으므로 **C 단계에서 추가**한다), `IDialogService.ShowFolderPicker(description, initialDirectory)`, `IDialogService.Confirm(message)`.
- 설정 창(`Infrastructure/Settings`)은 `Core`를 참조할 수 없으므로(§9.2), 작업 폴더 검사는 `Func<string, string>`(쓸 수 없는 이유 또는 null)으로 받는다. `PluginRoot`가 `WorkspacePath.TryCreate`를 감싸서 넘긴다.
- `WorkspaceController`는 파일 세기를 돌릴 곳(`Action<Action>`)과 세는 함수를 생성자에서 받을 수 있다. 테스트는 그 자리에서 바로 실행하는 것을 주어 기다리지 않는다.

### 5.4 Page UI Checklist

**미리보기 페이지 (`index.html`)**

- [ ] 탭 바가 없다. `#tab-bar`, `#tab-chat` 요소가 문서에 없다
- [ ] 본문 영역이 패널 전체를 쓴다
- [ ] 사용자 CSS가 `viewer.config`로 적용된다. 설정에서 바꾸면 바로 반영된다
- [ ] 1단계 체크리스트의 나머지 항목이 그대로 통과한다

**채팅 페이지 (`chat.html`)**

- [ ] 머리 영역: 상태 네 가지(`none`, 세는 중, `ok`, `missing`)가 §5.1의 표대로 보인다
- [ ] 버튼: [작업 폴더 지정], [폴더 창에서 보기], [변경], [다시 지정]이 상태에 맞게 보이고 동작한다
- [ ] 긴 경로가 줄여져 보이고 마우스를 올리면 전체가 보인다
- [ ] 입력창에 글자를 넣을 수 있다. [보내기]는 비활성이고 이유가 보인다
- [ ] `chat.notice`가 머리 영역 아래에 한 줄로 보이고 닫을 수 있다
- [ ] 라이트/다크 테마가 미리보기와 같이 바뀐다
- [ ] 패널 폭을 200px까지 줄여도 버튼과 글자가 겹치지 않는다
- [ ] CSP가 `index.html`과 같다. 인라인 스크립트가 없다

---

## 6. Error Handling

### 6.1 실패 상황과 처리

| 상황 | 처리 |
|------|------|
| 의존 DLL 누락 | §4.5 시작 실패. 1단계와 같다 |
| 채팅 패널의 WebView2 생성 실패 | 그 패널에 안내를 보여준다. 미리보기 패널은 영향을 받지 않는다 |
| 공유 환경 생성 실패 | 연 패널에 안내. 다음에 패널을 열 때 다시 시도한다 |
| 작업 폴더 경로가 규칙에 맞지 않음 | 이유와 함께 안내 창. 설정은 바뀌지 않는다 |
| 작업 폴더가 사라짐 | `chat.workspace { state: "missing" }`. 설정은 지우지 않는다 |
| 파일을 세다가 접근 거부 | 그 폴더를 건너뛴다. 로그에 건수만 남긴다 |
| 파일을 세다가 예외 | 로그에 남기고 수치 없이 `ok`로 보여준다("파일 수를 알 수 없음") |
| 폴더 창을 열지 못함 | `chat.notice`로 직접 여는 방법을 안내한다. 작업 폴더 지정 자체는 성공으로 둔다 |
| 쓸 수 없는 모듈의 명령이 호출됨 (시작 시 패널 복원) | 아무것도 하지 않는다. 로그에 한 줄 |
| 모듈의 `Execute`에서 예외 | `SafeCall`이 잡아 로그에 남긴다. 사용자가 시작한 명령이면 안내 창 |

### 6.2 스레드 규칙

1단계 설계 §6.2에 더한다.

- 파일 세기는 `Task.Run`에서 하고, 결과는 `IUiDispatcher.Post`로 UI 스레드에 넘긴다.
- `WebEnvironment`의 `Task`는 UI 스레드에서만 만들고 기다린다.
- `IFolderPanel.Open`은 UI 스레드에서 부른다. 프로세스를 실행하는 방법을 쓰더라도 끝나기를 기다리지 않는다.

### 6.3 로그

- 패널이 둘이므로 웹 관련 로그에 패널 이름을 붙인다(`[viewer]`, `[chat]`).
- 작업 폴더의 **경로는 로그에 남긴다**(문제 추적에 필요하다). 폴더 안의 **파일 이름과 내용은 남기지 않는다**. 건수만 남긴다.

---

## 7. Security Considerations

- [ ] AI가 꺼져 있으면 채팅 패널의 WebView2를 만들지 않는다. 외부로 나가는 호출이 없다(1단계 유지)
- [ ] `chat.html`의 CSP는 `index.html`과 같다. `connect-src`를 열지 않는다. AI 호출은 C 단계에서도 호스트(C#)가 하고 웹은 하지 않는다
- [ ] 작업 폴더의 경로 검사는 `WorkspacePath` 한 곳에서만 한다. 문자열 비교를 다른 곳에 따로 만들지 않는다(`ArchitectureTests`로 `Chat`에서 `Path.GetFullPath`를 직접 부르는 것을 막을 수 있는지 module-3에서 검토한다)
- [ ] 드라이브 루트, 사용자 프로필 폴더, UNC 경로는 작업 폴더가 될 수 없다
- [ ] 링크(심볼릭 링크, 정션)를 따라가지 않는다. OneDrive의 재분석 지점은 링크가 아니므로 센다 (§3.4)
- [ ] `Chat` 폴더의 코드는 `Path.GetFullPath`와 `System.IO`를 직접 쓰지 않는다 (`ArchitectureTests`)
- [ ] 웹에서 오는 `chat.*` 메시지는 경로를 싣지 않는다(A, B 단계). 폴더는 호스트의 선택 창으로만 정한다
- [ ] 채팅 패널에서 원격 이미지 차단이 미리보기와 같이 적용된다

---

## 8. Test Plan

### 8.1 Test Scope

| Type | Target | Tool | 단계 |
|------|--------|------|------|
| L1: 단위 테스트 | 메뉴 구성, 선언, 경로 검사, 파일 세기, 설정, 의존 규칙 | xUnit (`dotnet test`) | Do |
| L2: UI 동작 확인 | 패널 둘, 메뉴 숨김, 채팅 페이지의 상태 표시 | `scripts/smoke-test.ps1` + `SmokeProbe` | Do |
| L3: 시나리오 확인 | 키 입력, 폴더 창 연동, 재시작 뒤 복원 | 수동 (README 체크리스트) | Check |

### 8.2 L1: 단위 테스트

| # | 대상 | 시험 | 기대 |
|---|------|------|------|
| 1 | `MenuBuilder` | 두 선언과 공통 명령으로 구성 | 순서와 구분선 위치가 §3.2의 표와 같다 |
| 2 | `MenuBuilder` | 미리보기 `toggle`의 순번 | 0 |
| 3 | `MenuBuilder` | 채팅 `toggle`의 순번 | 1 |
| 4 | `MenuBuilder` | `RequiresAi` 모듈의 명령 사이 | 구분선이 없다 |
| 5 | `MenuBuilder` | 같은 모듈에 같은 `Key`가 둘 | 예외 |
| 6 | 선언 | `ViewerManifest`, `ChatManifest`, `ModuleManifest`가 참조하는 형식 | `System.*`와 `Infrastructure.Modules`뿐이다 (리플렉션) |
| 7 | `WorkspacePath.TryCreate` | 상대 경로, 빈 값, 드라이브 루트, 사용자 프로필, UNC, 잘못된 문자 | 모두 false, 이유가 있다 |
| 8 | `WorkspacePath.TryCreate` | 끝에 `\`가 붙은 경로, `.`과 `..`이 섞인 경로 | 정규화돼 같은 `Root`가 된다 |
| 9 | `WorkspacePath.TryResolve` | 폴더 안의 상대·절대 경로 | true |
| 10 | `WorkspacePath.TryResolve` | `..\밖`, `C:\notes2\a.md`(루트가 `C:\notes`), 다른 드라이브, UNC, `file://` | false |
| 11 | `WorkspacePath.TryResolve` | 대소문자가 다른 같은 경로 | true |
| 12 | `WorkspacePath.TryResolve` | 중간 폴더가 정션인 경로 | false (정션을 만들 수 없는 환경이면 건너뛴다) |
| 13 | `WorkspaceScanner` | md 3, txt 1, png 2, `.git` 안의 파일, 숨김 폴더 | `DocumentCount` 4, `FileCount` 6 |
| 14 | `WorkspaceScanner` | 상한을 3으로 주고 파일 10개 | `Truncated` true |
| 15 | `WorkspaceScanner` | 취소 | `OperationCanceledException`, 부분 결과를 돌려주지 않는다 |
| 16 | `WorkspaceScanner` | 없는 폴더 | 예외가 아니라 "없음" 결과 |
| 17 | `PluginSettings` | `SchemaVersion` 1, `ActiveTab`이 있는 파일을 읽는다 | 읽힌다. `WorkFolder`는 `""`. 저장하면 2이고 `ActiveTab`이 없다 |
| 18 | `SettingsDialog` | `WorkFolder` 왕복 | 값이 유지된다 |
| 19 | `MessageRouter` | 라우터 둘에 같은 `app.ready` 처리기를 각각 등록 | 서로 영향을 주지 않는다 |
| 20 | `ArchitectureTests` | `Core`가 WinForms, WebView2, Notepad++ 연동을 참조하지 않는다 | 통과 |
| 21 | `ArchitectureTests` | 자산: `index.html`에 `tab-bar`가 없다. `chat.html`의 CSP가 `index.html`과 같다 | 통과 |
| 22 | `WorkspaceController` | 가짜 `IFolderPanel`, `IDialogService`, `IWebBridge`로 지정 흐름 | 설정 저장 → `Open` 호출 → `chat.workspace` 전송 순서 |
| 23 | `WorkspaceController` | `IFolderPanel.Open`이 false | 설정은 저장되고 `chat.notice`가 나간다 |
| 24 | `WorkspaceController` | 설정된 폴더가 없다 | `state: "missing"`, 설정은 그대로 |

1단계의 단위 테스트 139개는 그대로 통과해야 한다. 탭 관련 테스트는 지우지 않고 새 동작에 맞게 고친다.

### 8.3 L2: UI 동작 확인 (스모크)

| # | 설정 | 확인 | 기대 |
|---|------|------|------|
| 1 | 기본 (AI 꺼짐) | 1단계와 같은 확인 | `SMOKE PASS`. 로그에 `[chat]`이 없다 |
| 2 | 기본 | 미리보기 페이지에 `#tab-bar`가 없다 | 통과 |
| 3 | `AiEnabled: true` | 채팅 패널을 열고 `chat.rendered`를 기다린다 | `state: "none"` |
| 4 | `AiEnabled: true`, `WorkFolder: <tests/samples>` | `chat.rendered` | `state: "ok"`, 문서 수가 0보다 크다 |
| 5 | `AiEnabled: true`, `WorkFolder: <없는 경로>` | `chat.rendered` | `state: "missing"` |
| 6 | `AiEnabled: true` | 두 패널이 열린 상태의 브라우저 프로세스 | 프로필 폴더가 하나이고, 로그에 환경 생성이 한 번만 나온다 |

- `SmokeProbe`는 스모크 모드에서 `AiEnabled`가 켜져 있으면 미리보기 확인 뒤에 채팅 패널을 열고 `chat.rendered`를 15초까지 기다린다.
- 환경 변수 `AIMDPP_SMOKE_HOLD=1`을 함께 주면 확인을 마친 뒤 Notepad++를 닫지 않는다. 화면을 직접 보거나 캡처할 때 쓴다.
- 환경 변수 `AIMDPP_SMOKE_COMMAND=chat.useCurrentFolder`처럼 "모듈.명령"을 주면 채팅 패널 확인 뒤에 그 명령을 한 번 실행한다. 폴더 창 연동을 화면으로 볼 때 쓴다. `scripts/smoke-test.ps1`은 이 변수를 주지 않는다.
- 스모크 테스트는 **`IFolderPanel.Open`을 부르지 않는다**(설정으로 주어진 작업 폴더는 시작 시 열지 않는 규칙 그대로다). 폴더 창 연동은 수동으로 확인한다.
- 포터블 Notepad++는 항상 `-multiInst`로 띄운다. 사용 중인 Notepad++로 명령이 넘어가지 않게 한다.

### 8.4 L3: 시나리오 확인 (README 체크리스트에 추가)

| # | 시나리오 | 기대 |
|---|----------|------|
| 1 | 미리보기와 채팅을 둘 다 열어 나란히 둔다. Notepad++를 껐다 켠다 | 둘 다 같은 자리에 돌아온다 |
| 2 | 채팅을 연 채 끄고, `settings.json`에서 AI를 끈 뒤 켠다 | 채팅 패널이 뜨지 않는다. 안내 창도 없다. 메뉴에 채팅이 없다 |
| 3 | §4.5 키 입력 표 | 표의 기대대로 |
| 4 | 작업 폴더 지정 | 폴더 창에 뜨고 채팅 패널에 파일 수가 나온다 |
| 5 | Notepad++를 껐다 켠다 | 폴더 창에 작업 폴더가 그대로 있다 |
| 6 | 작업 폴더의 이름을 탐색기에서 바꾼 뒤 채팅 패널을 다시 연다 | "폴더를 찾을 수 없습니다" |
| 7 | 1단계에서 저장해 둔 `settings.json`으로 시작 | 설정이 유지된다. 미리보기 패널이 원래 자리에 뜬다 |
| 8 | 다크 모드 전환 | 두 패널이 함께 바뀐다 |

### 8.5 테스트 자료

- 따로 만들지 않았다(module-3에서 바꿈). `.git`이라는 이름의 폴더는 저장소에 넣을 수 없고 숨김 특성과 정션도 저장되지 않으므로, 단위 테스트가 임시 폴더에 전부 만든다. 스모크 #4는 `tests/samples`를 작업 폴더로 쓴다.

---

## 9. Clean Architecture

### 9.1 Layer Assignment

| Component | Layer | Location |
|-----------|-------|----------|
| `WorkspacePath`, `WorkspaceScanner` | Domain | `AIMarkdownPlusPlus.Core/Workspace` |
| `ChatModule`, `WorkspaceController` | Application | `NppPlugin/Chat` |
| `ModuleManifest`, `MenuBuilder`, `ModuleContext` | Application (계약) | `NppPlugin/Infrastructure/Modules` |
| `PanelHost`, `WebEnvironment`, `NppFolderPanel` | Infrastructure | `NppPlugin/Infrastructure/*` |
| `chat.html`, `chat.js` | Presentation | `NppPlugin/assets` |

### 9.2 Dependency Rules

1단계의 규칙을 유지하고 다음을 더한다.

| 규칙 | 검사 |
|------|------|
| `Core`는 WinForms, WebView2, Newtonsoft.Json, Notepad++ 연동을 참조하지 않는다 | `ArchitectureTests` (어셈블리 참조 목록) |
| `Chat`은 `Core`를 참조할 수 있다. `Viewer`는 참조하지 않는다 (유지) | `ArchitectureTests` |
| `Infrastructure`는 `Core`를 참조하지 않는다 (유지). 그래서 `ModuleContext`에 `Core`의 형식을 싣지 않는다 | `ArchitectureTests` |
| 선언 클래스(`*Manifest`)는 `System.*`와 `Infrastructure.Modules`만 참조한다 | `ArchitectureTests` |
| `PluginRoot`는 `"viewer"`, `"chat"` 같은 모듈 이름으로 분기하지 않는다 | 코드 리뷰. 예외: 스모크 프로브 연결 |

---

## 10. Coding Convention Reference

1단계 설계 §10을 따른다. 이 기능에서 더하는 것:

| 항목 | 규칙 |
|------|------|
| 명령 Key | camelCase. 모듈 안에서 유일. 패널 여닫기는 항상 `toggle` |
| 메시지 type | 채팅 패널은 `chat.*`. 작업 폴더도 채팅 패널에 보이므로 `chat.workspace`다(`workspace.*` 영역을 따로 만들지 않는다) |
| 경로 표시 | 화면과 메시지의 상대 경로는 `/` 구분자. 절대 경로는 Windows 형식 그대로 |
| 로그의 패널 표시 | `[viewer]`, `[chat]` 접두어 |
| `Design Ref` 주석 | 이 문서를 가리킬 때는 `Design Ref: workspace-chat §4.5`처럼 문서 이름을 붙인다. 붙이지 않은 것은 1단계 설계다 |

---

## 11. Implementation Guide

### 11.1 Implementation Order

1. [ ] **module-1**: 모듈 계약과 패널 묶음으로 구조를 옮긴다. 화면과 동작은 그대로 둔다
2. [ ] **module-2**: 탭을 걷어내고 채팅 패널을 붙인다. 키 입력을 확인한다
3. [ ] **module-3**: 작업 폴더. 폴더 창 연동 실험부터 한다
4. [ ] **module-4**: 문서와 체크리스트 정리

### 11.2 Session Guide

#### Module Map

| Module | Scope Key | 내용 | 주요 파일 | 완료 기준 |
|--------|-----------|------|-----------|-----------|
| 구조 옮기기 | `module-1` | `ModuleManifest`, `MenuBuilder`, `PanelHost`, `WebEnvironment`, `IPanel`, `IModuleMenu`. `PluginRoot`를 모듈 목록 기반으로. `ViewerModule.Execute`. 채팅 모듈은 선언만 있고 패널 페이지는 아직 `index.html`의 탭이다 | `PluginRoot.cs`, `Infrastructure/Modules/*`, `Infrastructure/Docking/PanelHost.cs`, `Infrastructure/Web/*`, `Viewer/*` | 단위 테스트(기존 139 + §8.2의 1~6, 19) 통과. 스모크 기본·다크 통과. DLL 누락 세 가지에서 Notepad++가 살아 있고 메뉴가 등록된다 |
| 채팅 패널 | `module-2` | `index.html`에서 탭 제거, `shell.js` 분리, `chat.html`·`chat.js`·`chat.css`, `ChatModule`이 패널을 가진다, `app.*` 정리, `viewer.config`, `ActiveTab` 삭제, `SmokeProbe` 갱신. **첫 작업은 입력창을 넣고 §4.5 키 입력 확인** | `assets/*`, `Chat/ChatModule.cs`, `PluginSettings.cs`, `SmokeProbe.cs` | §8.2의 17, 21 통과. §8.3의 1~3, 6 통과. 키 입력 결과를 §4.5에 기록 |
| 작업 폴더 | `module-3` | **첫 작업은 §4.5 폴더 창 연동 실험**. `Core/Workspace/*`, `WorkspaceController`, `IFolderPanel`과 `NppFolderPanel`, 폴더 선택 창, 설정 창의 작업 폴더, 메뉴 명령 둘, 채팅 페이지의 상태 표시 | `Core/Workspace/*`, `Chat/WorkspaceController.cs`, `NppAdapters/NppFolderPanel.cs`, `SettingsDialog.cs`, `assets/js/chat.js` | §8.2의 7~16, 18, 20, 22~24 통과. §8.3의 4, 5 통과. 실험 결과와 고른 방법을 §4.5에 기록 |
| 마무리 | `module-4` | README(기능, 체크리스트 §8.4), 1단계 설계 문서의 탭 관련 절에 "이 문서로 대체" 표시, 이 문서 개정 | `README.md`, `docs/02-design/*` | 문서와 구현이 맞는다 |

#### module-1 결과 (2026-12-11)

- 단위 테스트 155개 통과(기존 139 + 신규 16). 스모크 기본, 다크+사용자 CSS+AI 통과.
- Markdig, Newtonsoft.Json, WebView2.WinForms, WebView2.Core를 하나씩 뺀 실행에서 Notepad++가 살아 있고 메뉴가 등록된다. 안내 패널의 화면은 다시 캡처하지 않았다.
- **module-2에서 걷어낼 임시 코드** (탭이 남아 있는 동안만 필요하다)
  - `ChatManifest`: 패널이 없고 명령이 "채팅 열기"다. `ChatModule.Execute`가 미리보기 패널을 열고 채팅 탭으로 간다.
  - `PluginRoot.CreateServices`: 패널이 없는 모듈에 첫 패널(미리보기)을 넘긴다.
  - `PluginRoot.InitPayload`, `app.theme`, `app.config`, `app.tabChanged`: 1단계의 payload 그대로다.
  - `PanelHost.OnWebInitialized`: 로그에 `aiEnabled`, `activeTab`을 남긴다.

#### module-2 결과 (2026-12-11)

- 단위 테스트 159개 통과. 스모크: 기본(AI 꺼짐), AI 켬, AI 켬+다크+사용자 CSS+버전 1 설정 파일 통과.
- AI를 켠 실행에서 환경 생성은 한 번이고, `[viewer]`와 `[chat]`이 각각 준비된다. 채팅 페이지는 `state=none`을 그린다.
- 화면 캡처로 확인: 미리보기(오른쪽)와 채팅(아래쪽)이 동시에 보인다. 다크 테마가 두 패널에 적용된다.
- Markdig를 빼고 AI를 켠 실행에서 Notepad++가 살아 있고 메뉴가 등록된다.
- module-1의 임시 코드는 모두 걷어냈다. `ChatModule`의 `chat.pickWorkspace`, `chat.revealWorkspace` 처리는 "준비 중" 안내만 한다(module-3에서 구현).
- 확인하지 못한 것: §4.5의 키 입력 표, §8.4의 시나리오(재시작 뒤 패널 복원, AI를 끈 뒤의 복원 호출), 패널 폭 200px에서의 모양.

#### module-3 결과 (2026-12-11)

- 단위 테스트 254개 통과(module-2의 159 + 신규 95). §8.2의 7~16, 18, 20, 22~24를 포함한다.
- 스모크: 기본, 작업 폴더 있음(`state=ok`, 문서 6개), 없는 폴더(`state=missing`), 미지정(`state=none`) 통과.
- 폴더 창 연동: §4.5의 실험 결과대로다. 화면 캡처로 확인했다.
- 테스트가 잡은 결함 둘을 고쳤다.
  - `FindFirstFile` 구조체의 필드 정렬이 틀려 파일 세기가 작업 폴더 밖(상위 폴더)으로 나갔다.
  - 의존 DLL이 빠졌을 때 시작 실패를 기록하다가 다시 예외가 나 메뉴가 등록되지 않았다(스택 추적을 만들며 빠진 DLL의 형식을 읽는다). `Logger`가 그때는 예외의 종류와 메시지만 남긴다. Core, Markdig, Newtonsoft.Json을 하나씩 뺀 실행에서 Notepad++가 살아 있고 메뉴가 등록된다.
- 모듈의 `Initialize`가 던진 예외는 삼키지 않고 시작 실패로 본다(§4.5 "한 모듈이 실패하면 전체를 실패로 본다"에 맞췄다).
- 채팅 패널이 낮을 때(아래쪽에 붙은 기본 높이 200px) 입력창 아래가 잘리던 것을 고쳤다. 높이 280px 이하에서는 입력창과 버튼을 한 줄에 놓는다.
- 설계와 다르게 한 것: 명령줄 방식(2번)을 뺐다, 설정 창에서는 큰 폴더를 묻지 않는다, 재분석 지점 중 링크만 막는다, `tests/samples/workspace`를 만들지 않았다. 이유는 각 절에 적었다.
- 확인하지 못한 것: 재시작 뒤 폴더 창과 패널의 복원(§8.4의 1, 5), 폴더 선택 창과 설정 창의 "찾아보기"를 실제로 눌러 보는 것, §4.5의 키 입력 표, 패널 폭 200px에서의 모양, OneDrive 폴더에서의 세기(규칙은 구현했으나 OneDrive 폴더로 돌려 보지 않았다).

#### module-4 결과 (2026-12-11)

- README: 현재 상태(AI 대화는 아직 없음), 채팅 패널과 작업 폴더의 기능, 스모크 테스트의 채팅 확인, §8.4와 §4.5의 수동 확인 항목을 넣었다.
- 1단계 설계 문서: 머리말과 탭 관련 절·표의 행에 "대체됨" 표시를 넣었다. 내용은 지우지 않았다.
- 이로써 A, B 단계의 module 넷이 끝났다. 사람이 확인해야 하는 항목은 README의 "채팅 패널과 작업 폴더" 목록에 모았다.

#### Recommended Session Plan

| 세션 | 범위 | 비고 |
|------|------|------|
| 1 | `module-1` | 가장 크고 회귀 위험이 있다. 한 세션을 온전히 쓴다 |
| 2 | `module-2` | 키 입력 확인은 사람이 직접 해야 하는 항목이 있다(한글 입력) |
| 3 | `module-3`, `module-4` | 폴더 창 연동 실험 결과에 따라 길이가 달라진다 |

사용법: `/pdca do ai-workspace-chat --scope module-1`

브랜치: `feature/phase1-webview2`를 먼저 마무리(보고서, PR)한 뒤 `feature/phase2a-chat-panel`에서 진행하는 것을 권한다. 순서는 착수 때 정한다.

---

## 12. C~E 단계 개요

여기서는 **구조와 경계**만 정한다. 각 단계의 착수 전에 이 절을 상세 설계로 바꾸고 module을 추가한다.

### 12.1 C. AI 공급자와 채팅

```
Core/Providers/
├─ IAiProvider            StreamAsync(ChatRequest, CancellationToken) → IAsyncEnumerable 대신
│                         콜백 방식(netstandard2.0). 도구 호출을 이벤트로 돌려준다
├─ OpenAiCompatibleProvider   /v1/chat/completions (SSE). OpenAI, Ollama, LM Studio
├─ ClaudeProvider             /v1/messages (SSE)
└─ ProviderCatalog            설정 → 구현체. Ollama 감지와 모델 목록
Chat/
├─ ChatSession            대화 한 건의 상태. 메시지 목록, 진행 중인 요청의 취소
├─ ChatHistoryStore       chats\{작업 폴더 해시}\{대화 ID}.json
└─ SecretStore            DPAPI(CurrentUser). 설정 파일에는 암호문만
```

- HTTP는 `HttpClient` 하나를 공유한다. 호출은 호스트(C#)가 하고 웹은 결과만 받는다(CSP를 열지 않는다).
- 스트리밍은 백그라운드에서 받고, 화면 갱신은 50ms 단위로 묶어 `chat.delta`로 보낸다.
- 답변의 Markdown은 호스트가 Markdig으로 바꿔 HTML로 보낸다. 미리보기와 같은 정리 규칙(스크립트, `link`/`meta`/`base` 제거, 원격 이미지 차단)을 거친다. 이를 위해 `MarkdownRenderer`와 코드 블록 처리(JS)를 Viewer 밖의 공용 위치로 옮겨야 한다(의존 규칙상 Chat은 Viewer를 참조하지 못한다). 옮길 위치는 C 설계에서 정한다.
- 메시지(초안): `chat.send`, `chat.cancel`, `chat.delta`, `chat.done`, `chat.error`, `chat.history`, `chat.insert`(코드 블록을 에디터에).
- 외부 공급자 첫 사용 때의 고지(FR-30)는 호스트의 확인 창으로 한다.
- **Claude API 구현체는 착수 시점의 공식 문서를 보고 쓴다**(모델 ID, 스트리밍 이벤트, 도구 호출 형식). 기억에 의존하지 않는다.

### 12.2 D. 색인과 자연어 검색

```
Core/Indexing/
├─ MarkdownChunker        제목 단위로 나눈다. 조각마다 파일, 줄 범위, 제목 경로
├─ IEmbeddingProvider     OpenAI 호환 /v1/embeddings (OpenAI, Ollama)
├─ IndexStore             저장 방식 미정 (SQLite 또는 파일 하나)
├─ IndexUpdater           변경 감지 (크기+수정 시각 → 해시), 바뀐 파일만 다시
└─ IndexSearch            코사인 유사도 상위 N개
```

- 파일 목록은 B 단계의 `WorkspaceScanner`와 같은 제외 규칙을 쓴다(규칙을 한곳에 둔다).
- 변경 감지: Notepad++에서 저장한 것은 `FileSaved` 알림으로, 밖에서 바뀐 것은 `FileSystemWatcher`와 채팅 패널을 열 때의 전체 비교로 잡는다.
- 색인 위치는 `index\{작업 폴더 해시}\`. 작업 폴더 안에 두지 않는다.
- 근거 파일 열기: `INppHost.OpenFile(path, line)`. 경로는 `WorkspacePath.TryResolve`를 거친다.
- 채팅 패널의 머리 영역에 색인 상태와 진행률이 추가된다(`chat.workspace`에 `index` 필드).

### 12.3 E. 채팅으로 파일 작업

```
Core/Tasks/
├─ ToolDefinitions        list_files, search_index, search_text, read_file, propose_changes
├─ ToolRunner             모든 경로 인자를 WorkspacePath.TryResolve로 검사
├─ ChangeProposal         파일, 원본 해시, 교체 목록(찾을 문자열 → 바꿀 문자열)
├─ ProposalApplier        해시 확인 → 백업 → 쓰기. 인코딩과 줄바꿈 유지
└─ BackupStore            backups\{작업 ID}\ 원본 사본과 목록. 되돌리기
```

- AI는 `propose_changes`로 변경안만 낸다. 쓰는 것은 사용자 승인 뒤 `ProposalApplier`가 한다. 쓰기 도구는 없다.
- 열려 있는 파일은 에디터 버퍼에 적용하고, 저장하지 않은 수정이 있으면 적용하지 않는다(FR-26). 이를 위해 `IEditorGateway`에 "열려 있는 파일 목록, 수정 여부, 버퍼 교체"가 추가된다.
- 변경안의 비교 화면을 패널 안에 둘지 에디터 탭으로 열지는 E 설계에서 정한다.
- 도구 호출 상한(FR-28)과 로컬 모델에서의 허용 기준은 실제로 돌려 보고 정한다.

### 12.4 A, B 단계에서 미리 맞춰 두는 것

| 뒤 단계의 요구 | A, B에서 해 두는 것 |
|----------------|---------------------|
| 폴더 밖 접근 금지 (E) | `WorkspacePath.TryResolve`와 그 테스트 |
| 제외 규칙의 일관성 (D) | `WorkspaceScanner`의 규칙을 한 메서드로 |
| 웹이 네트워크에 나가지 않음 (C) | `chat.html`의 CSP를 `index.html`과 같게 |
| 입력창과 키 입력 (C) | module-2의 확인 |
| 대화가 작업 폴더별로 나뉨 (C) | 작업 폴더가 바뀌면 `ChatModule`이 알 수 있는 구조(`WorkspaceController.Changed`) |

---

## 13. 열린 항목

| 항목 | 상태 | 정하는 때 |
|------|------|-----------|
| 폴더 창 연동 방법 (§4.5의 후보 1~3) | 확인: 1번(`WM_DROPFILES`)이 된다. 1번을 쓰고, 쓸 수 없으면 안내한다 | 완료 |
| 실행 중인 Notepad++에 넘긴 `ws-test` 폴더가 폴더 창에 떴는지 | 사용자 확인 대기 (2026-12-11 실험) | 답을 받는 대로 §1.4에 기록 |
| Notepad++가 폴더 창의 폴더를 재시작 뒤에 복원하는지 (폴더 창을 닫은 채 끈 경우 포함) | 폴더 목록이 `config.xml`에 저장되는 것까지 확인. 창이 다시 보이는지는 `-multiInst` 환경에서 볼 수 없었다 | 사용자 확인 |
| 이번 실행 중에 "폴더 안의 파일을 모두 연다" 설정을 켠 경우 (§4.5의 남은 위험) | 대책 없음. `config.xml`이 끌 때만 저장되기 때문이다 | 문제가 보고되면 |
| OneDrive 폴더를 작업 폴더로 썼을 때의 세기 | 규칙만 구현. 실제 OneDrive 폴더로 확인하지 않았다 | 사용자 확인 |
| 패널 안 키 입력 (§4.5) | 입력창은 준비됐다. 실제 키 입력은 사용자 확인 대기 | 사용자 확인 뒤 |
| 브라우저 프로세스가 죽은 뒤의 복구 | 확인할 필요가 없게 구현했다(환경을 버리고 새로 만든다. §4.5). 실제로 프로세스를 죽여 보는 시험은 하지 않았다 | module-2에서 두 패널로 확인 |
| 두 패널을 같은 쪽에 도킹했을 때 Notepad++의 기본 배치 | 확인: 탭으로 겹친다. 채팅의 기본 위치를 아래쪽으로 정했다 (§5.1) | 완료 |
| AI를 끈 상태에서 작업 폴더 메뉴를 숨기는 것이 맞는지 | 이 문서의 결정(숨김). 작업 폴더는 채팅을 위한 것이기 때문이다. 다르게 원하면 `ChatManifest`의 명령을 별도 모듈로 옮기면 된다 | 검토 때 |
| 1단계 브랜치 마무리와 새 브랜치의 순서 | 미정 | module-1 착수 때 |
| 사내 외부 AI 정책, 임베딩 모델, 색인 저장 방식, 비교 화면의 위치 | 미정 (계획 §10) | C, D, E 착수 전 |

---

## Version History

| Version | Date | Changes | Author |
|---------|------|---------|--------|
| 0.1 | 2026-12-11 | 초안. 설계안 B(모듈이 패널을 소유). A, B 단계 상세, C~E 개요 | tawool83 |
| 0.2 | 2026-12-11 | module-1 구현 반영: 폼은 PluginRoot가 소유, 환경 무효화, 체크 표시의 적용 시점, module-1 결과 | tawool83 |
| 0.3 | 2026-12-11 | module-2 구현 반영: 채팅 패널의 기본 위치(아래쪽), 로더 경로 설정을 한 번으로, 스모크의 채팅 확인과 hold 변수, module-2 결과 | tawool83 |
| 0.4 | 2026-12-11 | module-3 구현 반영: 폴더 창 연동 실험 결과와 고른 방법(1번, 2번은 제외), 링크만 막는 규칙(OneDrive), 설정 창의 검사 방식, 스모크 명령 변수, module-3 결과 | tawool83 |
| 0.5 | 2026-12-11 | module-4: README와 1단계 설계 문서 정리, module-4 결과 | tawool83 |
| 0.6 | 2026-12-11 | 사용자 결정: 설정 창에서 작업 폴더 칸을 뺐다(자주 바뀌는 값이다). 지정은 메뉴 둘과 채팅 패널의 버튼으로만 한다. 값은 지금처럼 `settings.json`의 `WorkFolder`에 저장한다. 이 문서의 §3.3, §5.1에서 설정 창의 작업 폴더 칸과 "찾아보기", 설정 창 경로 검사를 다루는 부분은 더 이상 맞지 않는다 | tawool83 |
