# ai-markdown-plusplus Design Document (1단계: WebView2 뷰어)

> **Summary**: MarkdownViewer++를 대체하는 WebView2 기반 뷰어를 새 솔루션 구조로 다시 작성한다. 2단계(AI 채팅)가 그대로 올라갈 수 있는 호스트·메시지 라우터·모듈 경계를 함께 만든다.
>
> **Project**: AIMarkdownPlusPlus
> **Version**: 0.1.0
> **Author**: tawool83
> **Date**: 2026-12-10
> **Status**: Draft
> **Planning Doc**: [ai-markdown-plusplus.plan.md](../../01-plan/features/ai-markdown-plusplus.plan.md)
> **범위**: Plan의 1단계(M0·M1, FR-01~FR-13). 2~4단계는 단계별 Design 문서를 따로 작성한다.
> **이후 변경**: 패널 안의 탭 구조(미리보기/채팅 탭, `ActiveTab`, `app.config`, `app.tabChanged`)는 [ai-workspace-chat 설계](ai-workspace-chat.design.md)로 대체됐다. 해당 절에 표시해 두었다. 렌더링, 스크롤 동기화, 내보내기, 보안 규칙은 이 문서가 그대로 유효하다.

---

## Context Anchor

> Plan 문서에서 복사. Design → Do 전환에서 맥락을 유지한다.

| Key | Value |
|-----|-------|
| **WHY** | 업데이트가 끊긴 뷰어의 기능 한계(JS 미실행)와, AI를 쓰려면 에디터 밖으로 나가야 하는 동선 단절을 해소한다. |
| **WHO** | 본인 1명. Notepad++를 상시 띄워두고 md 메모·운영 문서를 다루는 개발자/DBA. Windows 10/11, Notepad++ x64, 회사 PC(i7-12700, 64GB, 외장 GPU 없음, 외부 CDN 차단 가능). |
| **RISK** | ① DllExport가 .NET 4.8·x64에서 불안정하면 플러그인이 로드되지 않는다. ② 회사의 외부 AI API 사용 정책이 미확인이다. ③ 범위 확장으로 일정이 밀린다. |
| **SUCCESS** | 원본 플러그인을 제거해도 불편이 없다. 코드 복사가 클릭 1번이다. Notepad++ 안에서 문서 요약·질문·답변 삽입이 된다. 폴더 색인 후 근거 파일과 함께 답변한다. 설정 하나로 API ↔ 로컬 LLM 전환과 AI 끄기가 된다. |
| **SCOPE** | 1단계 WebView2 뷰어(M0·M1) → 2단계 AI 공급자 + 채팅(M2) → 3단계 폴더 색인 + RAG(M3) → 4단계 선택 기능(M4). |

---

## 1. Overview

### 1.1 Design Goals

- 원본 MarkdownViewer++의 뷰어 기능을 WebView2 위에서 다시 구현해 원본을 제거해도 불편이 없게 한다 (SC-01).
- 코드 블록 복사·언어 라벨·하이라이팅을 제공한다 (SC-02).
- 2단계 채팅이 호스트 코드를 고치지 않고 모듈 하나를 추가하는 것으로 붙도록 경계를 만든다.
- Notepad++ 프로세스 안에서 도는 코드이므로 어떤 실패도 Notepad++를 죽이지 않는다.

### 1.2 Design Principles

- **코드는 분리, 플러그인은 하나**: 프로젝트와 폴더는 나누되 배포 DLL과 WebView2 인스턴스는 하나다.
- **Notepad++ 의존 격리**: Viewer와 Chat은 Notepad++ 타입을 직접 쓰지 않고 인터페이스(`INppHost`, `IEditorGateway`)로만 접근한다. 덕분에 Notepad++ 없이 단위 테스트한다.
- **메시지 단일 채널**: C#↔JS 통신은 `{ type, payload }` 하나로 통일하고, 모듈은 자기 접두어(`viewer.*`, `chat.*`)의 핸들러만 등록한다.
- **UI 스레드 비차단**: 텍스트 읽기만 UI 스레드에서 하고, Markdown 변환과 문서 이미지 읽기는 백그라운드에서 한다. 설정 저장과 로그 쓰기는 예외다 (§6.2).
- **오프라인 우선**: 실행 시점에 외부 네트워크 요청을 하지 않는다.

### 1.3 원본 분석 요약 (2026-12-10, upstream/master 0.8.2)

| 항목 | 원본 상태 | 설계에 주는 영향 |
|------|-----------|------------------|
| 규모 | 프로젝트 1개. 고유 로직 약 1,400줄, 나머지 약 15,000줄은 Notepad++ 연동 템플릿(`PluginInfrastructure/`, NppPlugin.NET v0.94) | 고유 로직이 작아 다시 쓰는 비용이 크지 않다 |
| 빌드 | .NET Framework 4.0, 구형 csproj, `packages.config`, ILMerge로 단일 DLL | WebView2는 네이티브 로더가 있어 ILMerge를 쓸 수 없다. 의존 DLL을 플러그인 폴더에 두고 `AssemblyResolve`로 로드한다 |
| export | 저장소에 동봉된 `NppPlugin.DllExport` MSBuild 태스크. Visual Studio의 C++ 도구 경로와 `ildasm`을 요구한다 | 개발 PC에 Visual Studio와 `ildasm`이 없다. export 방식을 M0에서 다시 정한다 (§2.5) |
| 알림 구조체 | `ScNotification.position`이 `int`(4바이트) | Notepad++ 8.3 이후 x64는 `Sci_Position`이 8바이트다. 원본 정의로는 `ModificationType` 등 뒤따르는 필드의 위치가 어긋난다. 연동 템플릿을 최신본으로 교체한다 |
| 렌더링 | `AbstractRenderer`(도킹 폼 + 상단 메뉴) + `HtmlPanel`. 편집마다 HTML 전체를 다시 넣는다 | 전부 새로 작성한다 |
| 스크롤 동기화 | 에디터 스크롤바 비율을 뷰어 스크롤 비율로 옮긴다 | 줄 번호 기반으로 바꾸고 비율 방식은 대체 수단으로 남긴다 (§4.3) |
| 설정 | INI 파일. 구조체 필드를 리플렉션으로 읽고 쓴다 | JSON 파일로 바꾼다. 원본 설정은 이관하지 않는다 |
| 부가 기능 | Outlook 메일 보내기, 인쇄, HTML 클립보드 복사, 사용자 CSS, 확장자 필터 | 사용자 CSS·확장자 필터·HTML 클립보드 복사는 유지한다. 인쇄와 Outlook 메일은 제거한다 |

### 1.4 개발 환경 확인 결과 (2026-12-10, 이 PC)

| 항목 | 결과 |
|------|------|
| Notepad++ | 8.5.7 x64, `C:\Program Files\Notepad++` |
| 원본 MarkdownViewer++ | 설치돼 있음. 공존 검증에 쓴다 |
| WebView2 런타임 | 설치돼 있음 (158.0.4370.61) |
| .NET Framework | 4.8 이상 |
| .NET SDK | 9.0.321 |
| Visual Studio / MSBuild | 찾지 못함 |
| `ilasm.exe` | 있음 (`Framework64\v4.0.30319`) |
| `ildasm.exe` | 찾지 못함 |

회사 PC의 환경은 따로 확인해야 한다.

---

## 2. Architecture

### 2.0 Architecture Comparison

| Criteria | Option A: 최소 변경 | Option B: 전면 재작성 | Option C: 실용 절충 |
|----------|:-:|:-:|:-:|
| **Approach** | 원본 구조 유지, HtmlPanel 자리에 WebView2만 교체 | 연동 템플릿만 가져오고 나머지를 새로 작성. 인터페이스 분리와 테스트 프로젝트 포함 | 솔루션 재구성 후 원본 로직을 옮겨 쓰고 렌더링 폼만 새로 작성 |
| **New Files** | 약 8 | 약 55 | 약 35 |
| **Modified Files** | 약 10 | 0 (원본 프로젝트는 마지막에 삭제) | 약 8 |
| **Complexity** | Low | High | Medium |
| **Maintainability** | Low | High | Medium |
| **Effort** | Low | High | Medium |
| **Risk** | 2단계에서 구조를 다시 바꿔야 한다 | M1 기간(2~3주)을 넘길 수 있다 | 원본 코드의 결합이 일부 남는다 |

**Selected**: Option B (전면 재작성)

**Rationale**: 사용자가 선택했다(2026-12-10). 원본의 고유 로직이 약 1,400줄로 작고, 알림 구조체 문제 때문에 연동 템플릿도 어차피 교체해야 한다. 옮겨 쓸 수 있는 코드가 적어 절충안의 이점이 작다. 기간 위험은 모듈 단위 세션 분할(§11.3)과 M0 검증으로 줄인다.

### 2.1 Component Diagram

```
┌──────────────────────── notepad++.exe (x64) ────────────────────────┐
│                                                                      │
│  Notepad++ / Scintilla                                               │
│        │ setInfo, beNotified, 메뉴 명령                              │
│        ▼                                                             │
│  ┌──────────────── AIMarkdownPlusPlus.dll ───────────────────────┐   │
│  │  PluginEntry (네이티브 export)  →  PluginRoot (조립 지점)      │   │
│  │                                        │                      │   │
│  │  ┌─ Infrastructure ────────────────────┼───────────────────┐  │   │
│  │  │ Npp/ (연동 템플릿)   NppHost, EditorGateway            │  │   │
│  │  │ Hosting/  AssemblyLoader, Logger, PluginInfo           │  │   │
│  │  │ Docking/  DockPanelForm                                │  │   │
│  │  │ Web/      WebViewHost, MessageRouter, DocResourceHandler│ │   │
│  │  │ Settings/ PluginSettings, JsonSettingsStore, SettingsDialog││   │
│  │  │ Modules/  IFeatureModule, ModuleContext                │  │   │
│  │  └────────────▲──────────────────────────▲────────────────┘  │   │
│  │               │                          │                   │   │
│  │        ┌──────┴──────┐            ┌──────┴──────┐            │   │
│  │        │   Viewer    │            │    Chat     │──▶ Core    │   │
│  │        │ ViewerModule│            │ ChatModule  │  (2단계)   │   │
│  │        └─────────────┘            └─────────────┘            │   │
│  └──────────────────────────┬────────────────────────────────────┘   │
│                             │ PostWebMessageAsJson / WebMessageReceived
│                             ▼                                        │
│  ┌──────────── WebView2 (도킹 패널 안, 인스턴스 1개) ─────────────┐  │
│  │  assets/index.html                                             │  │
│  │   bridge.js ── app.js (탭·테마) ── viewer.js  (chat.js는 2단계) │  │
│  └────────────────────────────────────────────────────────────────┘  │
└──────────────────────────────────────────────────────────────────────┘
```

### 2.2 Data Flow

**편집 → 미리보기 갱신**

```
SCN_MODIFIED (UI 스레드)
  → ViewerModule: 갱신 예약 (디바운스 150ms)
  → 타이머 만료 (UI 스레드): IEditorGateway.GetText(), 순번 n 부여
  → Task.Run: MarkdownRenderer.Render(text) → html
  → UI 스레드로 복귀: 순번 n이 최신이면 router.Post("viewer.render", { html, seq, docKey, scroll })
  → viewer.js: #content.innerHTML 교체 → 코드 블록 하이라이팅·버튼 부착 → 스크롤 위치 복원
```

**코드 복사**

```
복사 버튼 클릭 (viewer.js) → post("viewer.copyCode", { blockId, code })
  → ViewerModule: IClipboardService.SetText(code)
  → router.Post("viewer.codeCopied", { blockId, ok })
  → viewer.js: 버튼 문구를 1.5초간 "복사됨"으로 바꾼다
```

**스크롤 동기화**

```
SCN_UPDATEUI (SC_UPDATE_V_SCROLL) → IEditorGateway.GetFirstVisibleDocLine()
  → ScrollSync.Compute(첫 줄, 줄 수, 화면 줄 수) → 줄이 직전과 다르면
  → router.Post("viewer.scrollTo", { line, ratio, lineCount })
  → viewer.js: data-line이 line 이하인 마지막 블록과 다음 블록 사이를 보간해 scrollTop 설정
```

### 2.3 Dependencies

**의존 규칙**

| From | 참조 가능 | 참조 금지 |
|------|-----------|-----------|
| `Viewer/` | `Infrastructure/` (Npp 제외한 추상화), Markdig | `Chat/`, `Core`, `Infrastructure/Npp/` 타입 직접 사용 |
| `Chat/` | `Infrastructure/`, `Core` | `Viewer/` |
| `Infrastructure/` | 연동 템플릿, WebView2, Newtonsoft.Json | `Viewer/`, `Chat/`, `Core` |
| `PluginRoot`, `PluginEntry` (프로젝트 루트) | 전부. 모듈을 조립하는 유일한 지점이다 | - |
| `Core` | .NET Standard 2.0 기본 라이브러리 | Notepad++, WinForms, WebView2 |

한 어셈블리 안의 폴더 경계는 컴파일러가 막아주지 않는다. `ArchitectureTests`가 소스의 `using`과 네임스페이스를 검사해 위반을 테스트 실패로 만든다 (§8.2).

**외부 패키지**

| 패키지 | 용도 | 선택 이유 |
|--------|------|-----------|
| `Microsoft.Web.WebView2` | 렌더링 | Core와 WinForms DLL만 배포한다. Wpf DLL은 제외한다 |
| `Markdig.Signed` | Markdown → HTML | 강한 이름이 있어 다른 플러그인이 다른 버전의 Markdig를 올려도 함께 로드된다 |
| `Newtonsoft.Json` | 메시지와 설정 직렬화 | DLL 하나로 끝난다. `System.Text.Json`은 .NET Framework에서 의존 DLL이 여럿 딸려 오는데, notepad++.exe에는 바인딩 리디렉션을 걸 수 없다 |
| highlight.js 11.11.1 (JS, 로컬 번들) | 하이라이팅 | BSD-3-Clause. 배포본의 common 묶음(`highlight.min.js`)에 powershell, dockerfile, nginx, pgsql 언어 파일을 따로 얹는다. npm을 쓰지 않으므로 한 파일로 다시 빌드하지 않는다 |
| xUnit (테스트 전용) | 단위 테스트 | - |

### 2.4 솔루션 구조

```
AIMarkdownPlusPlus.sln
├─ src/
│  ├─ AIMarkdownPlusPlus.Core/               netstandard2.0. 1단계에서는 빈 프로젝트
│  └─ AIMarkdownPlusPlus.NppPlugin/          net48, x64, AssemblyName=AIMarkdownPlusPlus
│     ├─ PluginEntry.cs                      네이티브 export (isUnicode, setInfo, getName, getFuncsArray, beNotified, messageProc)
│     ├─ PluginRoot.cs                       조립 지점: 설정·호스트·모듈 생성, 메뉴 등록, 알림 분배
│     ├─ SmokeProbe.cs                       smoke test 전용 확인 (AIMDPP_SMOKE=1일 때만 동작)
│     ├─ Infrastructure/
│     │  ├─ Npp/                             최신 연동 템플릿 원본 (수정하지 않는다)
│     │  ├─ Hosting/                         PluginInfo, AssemblyLoader, Logger, SafeCall
│     │  ├─ Abstractions/                    INppHost, IEditorGateway, IWebBridge, IWebPage, IClipboardService, IDialogService, ISettingsStore, IUiDispatcher
│     │  ├─ NppAdapters/                     NppHost, EditorGateway (Abstractions 구현), PluginMenu (메뉴 항목 숨기기)
│     │  ├─ Docking/                         DockPanelForm
│     │  ├─ Web/                             WebViewHost, WebPageProxy, MessageRouter, WebMessage, DocResourceHandler
│     │  ├─ Settings/                        PluginSettings, JsonSettingsStore, SettingsDialog
│     │  └─ Modules/                         IFeatureModule, ModuleContext
│     ├─ Viewer/
│     │  ├─ ViewerModule.cs
│     │  ├─ MarkdownRenderer.cs
│     │  ├─ RenderScheduler.cs
│     │  ├─ ScrollSync.cs
│     │  ├─ ExtensionFilter.cs
│     │  └─ Export/                          ViewerExports (흐름), HtmlExporter, PdfExporter, CfHtml
│     ├─ Chat/
│     │  └─ ChatModule.cs                    1단계에서는 자리만
│     └─ assets/                             빌드 시 출력 폴더로 복사
│        ├─ index.html
│        ├─ css/   base.css (색 변수와 글꼴. 테마는 변수만 바꾼다), app.css (패널 틀), markdown.css, print.css, export.css (내보낸 HTML 전용)
│        ├─ js/    bridge.js, app.js, viewer.js (chat.js는 2단계에서 추가)
│        └─ vendor/highlight/                highlight.min.js, github.min.css, github-dark.min.css, languages/
├─ tests/
│  └─ AIMarkdownPlusPlus.NppPlugin.Tests/    net48, xUnit
├─ Directory.Build.props                     모든 프로젝트가 공유하는 빌드 설정
├─ build/                                    DllExport.targets, Export-NativeFunctions.ps1, Stage.targets
├─ licenses/                                 원본과 라이브러리의 라이선스 전문. 배포 폴더의 licenses/로 복사된다
├─ scripts/                                  install.ps1, smoke-test.ps1
└─ docs/
```

원본 `MarkdownViewerPlusPlus/` 폴더와 원본의 빌드 설정(`MarkdownViewerPlusPlus.sln`, `appveyor.yml`, `_config.yml`, `.github/`)은 module-5에서 삭제했다. git 이력에는 남아 있다.

### 2.5 빌드와 export 방식

| 결정 | 내용 |
|------|------|
| 프로젝트 형식 | SDK 스타일 csproj, `PackageReference`. `dotnet build -c Release -p:Platform=x64`로 빌드한다. Visual Studio 없이 빌드되는 것을 목표로 한다 |
| WinForms | `UseWindowsForms=true`. 디자이너와 `.resx`는 쓰지 않고 폼을 코드로 만든다. 아이콘은 일반 포함 리소스로 읽는다 |
| 이름 상수 | `PluginInfo.Name = "AIMarkdownPlusPlus"` 한 곳. DLL 이름, 메뉴 이름, 설정 폴더, 가상 호스트 이름이 모두 여기서 나온다. 가상 호스트 이름은 값을 넘겨줄 수 없는 두 곳(`index.html`의 CSP, `viewer.js`)에 사본이 있고, 어긋나면 `ArchitectureTests`가 잡는다 |
| export | `build/DllExport.targets` 한 파일에 격리한다. 방식을 바꿔도 이 파일과 `PluginEntry.cs`의 특성만 바뀐다 |

**export 방식 (M0에서 확정, 2026-12-10)**

IL 왕복 방식을 쓴다. `build/Export-NativeFunctions.ps1`이 다음을 한다.

1. NuGet 패키지 `runtime.win-x64.Microsoft.NETCore.ILDAsm`의 `ildasm`으로 bin의 DLL을 IL로 분해한다.
2. `PluginEntry` 클래스의 메서드 여섯 개에 `.export` 지시문을 넣고 ILONLY 플래그를 끈다.
3. .NET Framework에 들어 있는 `ilasm`(`Framework64\v4.0.30319`)으로 x64 DLL을 다시 만든다.

- export된 DLL은 `dist/`에만 만든다. `bin/`의 DLL은 순수 관리 어셈블리로 남아서 테스트 프로젝트가 그대로 참조한다.
- export할 메서드는 특성이 아니라 `build/DllExport.targets`의 이름 목록으로 정한다. `PluginEntry`의 메서드 이름을 바꾸면 그 목록도 바꾼다.
- export된 DLL에는 PDB가 없다. 예외 스택에 줄 번호가 나오지 않는다.
- 검토했다가 쓰지 않은 방식: 최신 연동 템플릿이 쓰는 NuGet 패키지 `UnmanagedExports.Repack.Upgrade`. 이 패키지의 MSBuild 태스크는 .NET Framework용 MSBuild와 Windows SDK의 `ildasm`을 요구해서 `dotnet build`에서 쓸 수 없다.

**M0 통과 조건과 결과**: 메뉴와 WebView2 도킹 패널만 있는 최소 플러그인이 Notepad++ 8.5.7 x64에서 로드된다. `scripts/smoke-test.ps1`이 포터블 Notepad++에서 이를 자동으로 확인한다. 2026-12-10에 통과했다 (export 로드, 플러그인 폴더의 의존 DLL 로드, 도킹 패널 안의 WebView2, 웹 → 호스트 메시지).

**연동 템플릿**: [NppCSharpPluginPack](https://github.com/molsonkiko/NppCSharpPluginPack) (Apache-2.0)의 `PluginInfrastructure/`에서 순수 interop 파일 11개를 가져왔다. 데모 코드에 묶인 `NppPluginNETBase`, `NotepadPPGateway`, `SettingsBase`, `UnmanagedExports`는 가져오지 않았고 `NppAdapters/NppSession`과 `PluginEntry`가 대신한다. 출처와 커밋은 `Infrastructure/Npp/README.md`에 적었다.

**배포 폴더** (`dist/AIMarkdownPlusPlus/` → `C:\Program Files\Notepad++\plugins\AIMarkdownPlusPlus\`)

```
AIMarkdownPlusPlus.dll
AIMarkdownPlusPlus.Core.dll
Markdig.Signed.dll
Newtonsoft.Json.dll
Microsoft.Web.WebView2.Core.dll
Microsoft.Web.WebView2.WinForms.dll
System.Memory.dll 외 3개      (Markdig 1.6이 요구하는 System.Buffers, System.Numerics.Vectors,
                               System.Runtime.CompilerServices.Unsafe)
WebView2Loader.dll            (x64)
assets/
LICENSE                       (이 플러그인, MIT)
licenses/                     (원본 MarkdownViewer++와 라이브러리의 라이선스 전문, README.md에 목록)
```

`scripts/install.ps1`이 이 폴더를 Notepad++의 `plugins` 폴더에 복사한다. Notepad++가 실행 중이면 거부하고, 설정 폴더는 건드리지 않는다.

---

## 3. Data Model

### 3.1 설정 (`PluginSettings`)

저장 위치: `%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus\settings.json`. 폴더는 `NPPM_GETPLUGINSCONFIGDIR`로 얻는다.

```csharp
public sealed class PluginSettings
{
    public int SchemaVersion { get; set; } = 1;

    // 일반
    public ThemeMode Theme { get; set; } = ThemeMode.FollowNpp;   // FollowNpp | Light | Dark
    public bool SyncScroll { get; set; } = true;
    public string FileExtensions { get; set; } = "";               // 쉼표 구분. 비어 있으면 모든 파일
    public bool IncludeNewFiles { get; set; } = true;              // 저장 전 "new 1" 문서 포함
    public string CustomCss { get; set; } = "";
    public bool AllowRemoteImages { get; set; } = false;           // 문서의 http(s) 이미지를 요청할지
    public string ActiveTab { get; set; } = "viewer";              // viewer | chat   // 대체됨: 삭제 (ai-workspace-chat §3.3)

    // 내보내기
    public PdfOrientation PdfOrientation { get; set; } = PdfOrientation.Portrait;
    public PdfPageSize PdfPageSize { get; set; } = PdfPageSize.A4; // A3 | A4 | A5 | Letter | Legal
    public int[] PdfMarginsMm { get; set; } = { 5, 5, 5, 5 };      // 좌, 상, 우, 하
    public bool OpenPdfAfterExport { get; set; } = false;
    public bool OpenHtmlAfterExport { get; set; } = false;

    // AI (1단계에서는 토글만)
    public bool AiEnabled { get; set; } = false;

    // 진단
    public bool DevToolsEnabled { get; set; } = false;
}
```

- 읽기에 실패하거나 JSON이 깨졌으면 기본값으로 시작하고 깨진 파일은 `settings.json.bak`으로 옮긴다.
- 저장은 임시 파일에 쓴 뒤 교체한다.
- 원본 MarkdownViewer++의 INI 설정은 읽지 않는다.

### 3.2 사용자 데이터 폴더

```
%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus\
├─ settings.json
├─ plugin.log            (1MB를 넘으면 plugin.log.1로 한 번 회전)
└─ WebView2\             (UserDataFolder)
```

### 3.3 문서 상태 (`DocumentInfo`)

```csharp
public sealed class DocumentInfo
{
    public string BufferId { get; }      // NPPN_BUFFERACTIVATED의 버퍼 ID
    public string FullPath { get; }      // 저장 전 문서는 "new 1" 같은 이름
    public string Directory { get; }     // 저장 전 문서는 null
    public string Extension { get; }     // 점 없는 소문자
    public bool IsUntitled { get; }
}
```

---

## 4. 메시지 규격과 핵심 동작

### 4.1 메시지 형식

```json
{ "type": "viewer.render", "payload": { } }
```

- `type`은 `{영역}.{동작}` 형식이다. 영역은 `app`, `viewer`, `chat` 중 하나다.
- `MessageRouter.On(type, handler)`로 등록한다. 같은 `type`을 두 번 등록하면 예외를 던진다.
- 등록되지 않은 `type`이 오면 로그만 남기고 무시한다.
- 핸들러 안에서 난 예외는 라우터가 잡아 로그로 남긴다.
- 웹이 `app.ready`를 보내기 전에 호스트가 보낸 메시지는 큐에 쌓았다가 `app.ready` 뒤에 순서대로 보낸다.

### 4.2 메시지 목록 (1단계)

**호스트 → 웹**

| type | payload | 설명 |
|------|---------|------|
| `app.init` | `{ theme, customCss, aiEnabled, activeTab, pluginName, version }` | `app.ready`에 대한 응답. 초기 상태 전체 |
| `app.theme` | `{ theme, customCss }` | 테마나 사용자 CSS 변경. `theme`은 `light` 또는 `dark` |
| `app.config` | `{ aiEnabled, activeTab }` | AI 토글 변경, 메뉴에서 탭 전환 **(대체됨: ai-workspace-chat 설계)** |
| `viewer.render` | `{ html, seq, docKey, scroll, remoteImages }` | 본문 교체. `remoteImages`가 `true`가 아니면 http(s) 이미지의 주소를 빼고 대체 문구만 보여준다. `scroll`은 `viewer.scrollTo`의 payload와 같은 모양이고, 스크롤 동기화가 꺼져 있으면 `null`이다. `docKey`가 바뀌면 `scroll` 위치로 가고(없으면 맨 위), 같은 문서면 보던 위치를 지킨다 |
| `viewer.notice` | `{ kind, text }` | 본문 대신 안내를 보여준다. `kind`는 `filtered`(확장자 필터 제외), `error` |
| `viewer.scrollTo` | `{ line, ratio, lineCount }` | 스크롤 동기화. `line`은 에디터 맨 위의 문서 줄(0부터), `lineCount`는 문서의 줄 수 |
| `viewer.codeCopied` | `{ blockId, ok }` | 복사 결과 |

**웹 → 호스트**

| type | payload | 설명 |
|------|---------|------|
| `app.ready` | `{}` | 스크립트 로드 완료 |
| `app.initialized` | `{ theme, aiEnabled, activeTab }` | `app.init`을 적용했다. 로그에 남기고, smoke test의 통과 기준으로 쓴다 |
| `app.tabChanged` | `{ tab }` | 사용자가 탭을 눌렀다. 설정에 저장한다 **(대체됨: ai-workspace-chat 설계)** |
| `app.error` | `{ message, source, line }` | `window.onerror`로 잡은 오류. 로그에 남긴다 |
| `viewer.copyCode` | `{ blockId, code }` | 코드 원문 복사 요청 |
| `viewer.openLink` | `{ href }` | 링크 클릭. `http`, `https`, `mailto`만 기본 브라우저로 연다. 문서 안의 `#앵커`는 웹에서 그 자리로 스크롤하고 호스트로 보내지 않는다 |
| `viewer.scrolled` | `{ line, ratio }` | (웹 → 호스트) 사용자가 뷰어를 스크롤했다. `line`은 뷰어 맨 위의 문서 줄, 모르면 null이고 `ratio`(0~1)를 쓴다 |
| `viewer.rendered` | `{ seq, blocks, codeBlocks, highlighted, images }` | 본문 교체를 마쳤다. smoke test의 통과 기준으로 쓴다 |
| `viewer.imageFailed` | `{ src }` | 이미지를 불러오지 못했다. 로그에 경고로 남긴다 |

2단계에서 `chat.send`, `chat.stream` 등을 추가한다.

### 4.3 핵심 동작

**렌더링 (FR-05)**

- Markdig 파이프라인은 `UseAdvancedExtensions()`를 쓴다. 원본과 같은 확장 집합이다.
- 파싱 후 최상위 블록마다 `data-line="{시작 줄}"` 특성을 붙인다. 스크롤 동기화가 이 값을 쓴다.
- 직전에 보낸 HTML과 같으면 메시지를 보내지 않는다.
- 순번(`seq`)이 최신이 아닌 결과는 버린다.
- 문서가 1MB를 넘으면 디바운스를 500ms로 늘린다.
- 웹에서는 `#content.innerHTML`만 바꾼다. 페이지를 다시 로드하지 않는다.

**스크롤 동기화 (FR-06)**

- 방향은 양쪽이다. 처음에는 원본처럼 에디터 → 뷰어 한쪽이었고, 2026-12-11 사용자 요청으로 뷰어 → 에디터를 추가했다.
  - 뷰어 → 에디터: 사용자가 뷰어를 스크롤하면 웹이 맨 위에 보이는 위치의 문서 줄을 `viewer.scrolled { line, ratio }`로 보낸다(줄 번호를 모르면 `line`은 null). 호스트는 그 줄이 에디터 맨 위에 오게 한다. 커서와 선택은 건드리지 않는다.
  - 되먹임 방지: 웹은 코드로 옮긴 위치를 기억해 두고 그 위치에서 온 scroll 이벤트는 보내지 않는다. 호스트는 에디터를 옮긴 뒤 실제로 간 줄을 "이미 보낸 줄"로 적어 뷰어로 되돌려 보내지 않는다.
  - 설정은 "스크롤 동기화" 하나로 두 방향을 함께 켜고 끈다.
- 줄 번호 기준으로 맞춘다. `data-line`이 있는 블록 중 대상 줄을 감싸는 앞뒤 블록을 찾아 그 사이를 줄 수 비율로 보간한다.
- 첫 블록 앞은 문서 시작(0줄, 0px)과, 마지막 블록 뒤는 문서 끝(`lineCount`줄, 본문 끝)과 보간한다. 그래서 `lineCount`를 함께 보낸다 (module-3에서 추가).
- `data-line` 블록이 하나도 없으면 `ratio`(첫 보이는 줄 ÷ 스크롤 가능한 줄 수)로 맞춘다.
- 줄 바꿈(word wrap)과 접힌 줄을 반영하려고 화면 줄이 아니라 문서 줄(`SCI_DOCLINEFROMVISIBLE`)을 쓴다.
- 줄이 직전에 보낸 것과 같으면 보내지 않는다.
- 문서 탭을 바꾼 직후와 안내 화면에서는 보내지 않는다. 화면의 본문이 현재 문서의 것이 아니기 때문이다. 새 문서의 위치는 `viewer.render`의 `scroll`에 담아 본문과 함께 보낸다.
- 패널을 다시 열거나 설정에서 동기화를 켜면 현재 위치를 한 번 보낸다.
- 이미지가 로드돼 아래 내용이 밀리면 웹이 마지막으로 받은 위치를 다시 적용한다.

**상대경로 이미지 (FR-08)**

- 자산은 `https://app.aimdpp.example/`에 `SetVirtualHostNameToFolderMapping`으로 `assets/` 폴더를 매핑한다.
- 문서 이미지는 `https://doc.aimdpp.example/` 요청을 `WebResourceRequested`로 가로채 현재 문서 폴더 기준으로 파일을 읽어 응답한다 (`DocResourceHandler`).
- **Plan과 다른 점**: Plan의 FR-08은 문서 폴더도 `SetVirtualHostNameToFolderMapping`으로 매핑한다고 적었다. 폴더 매핑은 매핑한 폴더 밖(`../images/a.png`)을 줄 수 없어서, 문서 이미지는 요청 가로채기로 바꾼다.
- 이미지 확장자(png, jpg, jpeg, gif, svg, webp, bmp, ico)만 응답한다. 그 밖의 파일은 404를 돌려준다.
- viewer.js가 `img[src]`를 `https://doc.aimdpp.example/r?p={원래 주소}`로 바꾼다. `data:` 주소는 그대로 둔다. `http`, `https`, `//host/...` 주소는 "원격 이미지 표시" 설정이 켜져 있을 때만 그대로 두고, 꺼져 있으면(기본값) 주소를 빼고 대체 문구를 보여준다. 호스트도 같은 요청을 403으로 막는다. 원래 주소를 URL 경로가 아니라 쿼리에 담는 이유는 브라우저가 경로의 `../`를 미리 접어 버리기 때문이다 (module-2에서 확정).
- 절대 경로(`C:\img\a.png`)와 `file:` 주소도 같은 방식으로 응답한다. 원본 플러그인에서 보이던 이미지가 계속 보이게 하기 위해서다. 이미지 확장자 제한은 똑같이 적용한다.
- 네트워크 공유(`\\host\share\a.png`, `file://host/...`)는 응답하지 않는다. 문서 하나가 임의의 호스트로 SMB 연결(Windows 인증 포함)을 열게 할 수 있기 때문이다. 문서 자체가 공유 폴더에 있을 때만 같은 공유 안의 이미지를 허용한다.
- 파일 확인과 읽기는 `GetDeferral`로 응답을 미루고 백그라운드에서 한다. 느린 드라이브가 Notepad++를 멈추지 않게 하기 위해서다.
- 본문은 `<template>` 안에서 주소 변환과 하이라이팅을 마친 뒤 화면에 붙인다. 변환 전 주소로 요청이 나가지 않는다.
- 저장 전 문서는 폴더가 없으므로 상대경로 이미지를 표시하지 않는다.

**코드 블록 (FR-09, FR-10)**

- 본문 교체 뒤 `pre > code`마다 `hljs.highlightElement`를 호출한다. 언어는 Markdig가 붙인 `language-xxx` 클래스에서 읽는다. 언어가 없으면 하이라이팅하지 않는다 (자동 감지를 끈다).
- 각 `pre`를 래퍼로 감싸 우측 상단에 언어 라벨과 "복사" 버튼을 둔다. 라벨은 항상 보이고, 첫 줄을 가리지 않게 라벨이 있는 블록은 위를 띄운다. 버튼은 마우스를 올리거나 포커스가 갔을 때 보인다.
- 복사할 문자열은 하이라이팅 전 `code.textContent`다.
- 라벨과 버튼에는 `no-export` 클래스를 붙여 내보내기와 인쇄에서 뺀다.

**테마 (FR-11)**

- `FollowNpp`일 때 `NPPM_ISDARKMODEENABLED`로 판단하고, `NPPN_DARKMODECHANGED`가 오면 다시 보낸다. 이 메시지들은 Notepad++ 8.4.1 이후에 있다. 지원하지 않는 버전이면 라이트로 둔다.
- 테마는 `<html data-theme="dark">` 특성 하나로 바꾼다. highlight.js 테마 CSS도 이 특성에 따라 바뀐다.
- 사용자 CSS는 `<style id="custom-css">`에 넣어 기본 테마 뒤에 적용한다.

**탭과 AI 토글 (FR-03, FR-12)**

> **대체됨 (2026-12-11)**: 탭은 없어졌다. 채팅은 별도 패널이다. 이 절의 탭, `ActiveTab`, `app.config`, `app.tabChanged`는 [ai-workspace-chat 설계](ai-workspace-chat.design.md) §3.3, §4.2, §5.1을 따른다.

- 탭 바는 HTML 안에 있다. `aiEnabled`가 거짓이면 탭 바 전체를 숨긴다 (탭이 하나뿐이므로).
- 1단계의 채팅 탭은 "준비 중" 문구만 보여준다.
- AI를 끄면 "채팅 열기" 메뉴 항목을 플러그인 메뉴에서 뺀다 (`RemoveMenu`). 켜면 원래 자리에 다시 넣는다 (`InsertMenu`). 플러그인 하위 메뉴를 찾지 못하면 비활성화(회색)로 대신한다. Notepad++가 메뉴를 만든 뒤(`NPPN_READY`)부터 적용한다.
- "채팅 열기"는 패널을 열고 `ActiveTab`을 `chat`으로 바꾼다.
- 채팅 탭에 있는 동안 온 스크롤 위치는 미리보기 탭으로 돌아올 때 적용한다.

**내보내기 (FR-07)**

| 기능 | 방법 |
|------|------|
| HTML | 웹의 `AimdppExport.snapshot()`을 `ExecuteScriptAsync`로 호출해 `{ ready, html }`을 받는다. `html`은 하이라이팅이 적용되고 `no-export` 요소가 빠진 본문이며, 이미지 주소는 문서에 적힌 원래 값으로 되돌려져 있다. `base.css`, `markdown.css`, highlight.js 라이트 테마, `export.css`, 사용자 CSS를 순서대로 `<style>`에 넣은 단일 파일을 쓴다. 항상 라이트 테마다 |
| PDF | `CoreWebView2.PrintToPdfAsync`. 용지, 방향, 여백은 설정값을 `CoreWebView2PrintSettings`로 옮긴다(용지 크기는 세로 기준, 가로는 방향 값으로). `print.css`가 탭 바와 버튼을 숨기고 본문 전체가 페이지를 따라 흐르게 하며, `base.css`의 `@media print`가 라이트 색을 강제한다. 채팅 탭을 보고 있어도 미리보기 본문을 인쇄한다 |
| HTML 클립보드 복사 | HTML 내보내기와 같은 문서에 조각 표시를 넣어 CF_HTML 형식(UTF-8 바이트)으로, Markdown 원문을 일반 텍스트로 함께 클립보드에 넣는다 |

- 내보내려면 미리보기가 열려 있고 현재 문서의 본문이 그려져 있어야 한다. 아니면 안내 메시지를 보여준다 (안내 화면은 내보내지 않는다).
- 내보낸 HTML에는 `default-src 'none'; style-src 'unsafe-inline'; img-src * data: file:` CSP를 넣는다. 패널에서 실행되지 않던 문서 안의 스크립트가 내보낸 파일에서 실행되지 않게 하려는 것이다 (module-4에서 추가).
- highlight.js 테마는 `<link>`의 `media` 값으로 고른다. 다크일 때 라이트 테마는 `print`, 다크 테마는 `screen`이 되어 PDF에는 라이트가 쓰인다.
- Viewer는 WebView2 타입을 직접 쓰지 않는다. `IWebPage`(`EvaluateAsync`, `PrintToPdfAsync`)로 요청한다.

저장 대화상자의 기본 파일 이름은 현재 문서 이름에 확장자만 바꾼 것이고, 기본 폴더는 현재 문서 폴더다.

**확장자 필터**

- `FileExtensions`가 비어 있으면 모든 파일을 렌더링한다.
- 저장 전 문서는 `IncludeNewFiles`에 따른다.
- 원본은 문자열 포함 여부로 비교해서 `md`가 `cmd`에도 맞았다. 쉼표로 나눈 뒤 정확히 일치하는지 비교한다.
- 제외된 파일이면 `viewer.notice`로 안내를 보여준다.

---

## 5. UI/UX Design

### 5.1 Screen Layout

**도킹 패널** (기본 위치: 오른쪽)

```
┌──────────────────────────────────────────┐
│ [미리보기] [채팅]            ← AI가 꺼져 있으면 이 줄 전체 숨김
├──────────────────────────────────────────┤
│  # 문서 제목                             │
│                                          │
│  본문 …                                  │
│  ┌────────────────────────────────────┐  │
│  │                      sql  [복사]   │  │ ← 마우스를 올리면 표시
│  │ SELECT * FROM t;                   │  │
│  └────────────────────────────────────┘  │
│                                          │
└──────────────────────────────────────────┘
```

**플러그인 메뉴** (플러그인 > AIMarkdownPlusPlus)

```
미리보기 열기/닫기          ✓
채팅 열기                   (AI가 꺼져 있으면 없음)
───────────────
스크롤 동기화               ✓
───────────────
HTML로 내보내기...
PDF로 내보내기...
HTML로 클립보드에 복사
───────────────
설정...
정보
```

- 기본 단축키는 지정하지 않는다. 원본의 Ctrl+Shift+M과 겹치지 않게 하려는 것이다. 사용자가 Notepad++의 단축키 설정에서 지정한다.

**설정 창** (모달, 코드로 만든 WinForms)

```
┌ 설정 ─────────────────────────────────────┐
│ [일반] [내보내기] [AI]                    │
│                                           │
│ 일반:     테마 (Notepad++ 따라가기/라이트/다크)
│           스크롤 동기화 [✓]               │
│           렌더링할 확장자 [md,markdown  ] │
│           저장 전 새 문서 포함 [✓]        │
│           사용자 CSS [여러 줄 입력]       │
│ 내보내기: PDF 방향, 용지, 여백(좌/상/우/하 mm)
│           내보낸 뒤 열기 (PDF) [ ] (HTML) [ ]
│ AI:       AI 기능 사용 [ ]                │
│           (공급자 설정은 2단계에서 추가)  │
│                         [확인] [취소]     │
└───────────────────────────────────────────┘
```

### 5.2 User Flow

```
플러그인 메뉴 > 미리보기 열기 → 도킹 패널 표시 → 현재 문서 렌더링
  → 편집: 150ms 뒤 본문만 갱신
  → 에디터 스크롤: 뷰어가 같은 줄로 이동
  → 다른 탭으로 전환: 그 문서로 다시 렌더링
  → 코드 블록에 마우스 → 복사 클릭 → "복사됨"
  → 패널 닫기(X): 메뉴 체크 해제
```

### 5.3 Component List

| Component | Location | Responsibility |
|-----------|----------|----------------|
| `PluginEntry` | 프로젝트 루트 | 네이티브 export. 모든 진입점을 `SafeCall`로 감싼다 |
| `PluginRoot` | 프로젝트 루트 | 객체 조립, 메뉴 등록, 알림을 모듈로 분배 |
| `AssemblyLoader` | Infrastructure/Hosting | `AssemblyResolve`로 플러그인 폴더의 DLL을 로드. 의존 패키지 타입을 참조하지 않는다 |
| `DockPanelForm` | Infrastructure/Docking | 도킹 등록, 표시/숨김, 닫힘 알림 |
| `WebViewHost` | Infrastructure/Web | WebView2 환경 생성, 런타임 감지, 자산 호스트 매핑, 탐색 차단 |
| `MessageRouter` | Infrastructure/Web | type별 핸들러 등록과 분배, 준비 전 메시지 큐 |
| `DocResourceHandler` | Infrastructure/Web | 문서 이미지 요청 응답 |
| `JsonSettingsStore` | Infrastructure/Settings | 설정 읽기, 저장, 변경 이벤트 |
| `SettingsDialog` | Infrastructure/Settings | 설정 창 |
| `NppHost`, `EditorGateway` | Infrastructure/NppAdapters | Notepad++와 Scintilla 호출을 인터페이스 뒤로 숨긴다 |
| `ViewerModule` | Viewer | 뷰어 기능의 진입점. 알림 처리와 `viewer.*` 핸들러 |
| `MarkdownRenderer` | Viewer | Markdig 변환, `data-line` 부착 |
| `RenderScheduler` | Viewer | 디바운스와 순번 관리 |
| `ScrollSync` | Viewer | 줄과 비율 계산 |
| `ExtensionFilter` | Viewer | 렌더링 대상 판정 |
| `ViewerExports`, `HtmlExporter`, `PdfExporter`, `CfHtml` | Viewer/Export | 내보내기 3종. `CfHtml`은 클립보드의 HTML 형식을 만든다 |
| `ChatModule` | Chat | 1단계에서는 빈 모듈 |
| `bridge.js` | assets/js | `on(type, handler)`, `post(type, payload)` |
| `app.js` | assets/js | 탭 전환, 테마 적용, 오류 보고 |
| `viewer.js` | assets/js | 본문 교체, 하이라이팅, 복사 버튼, 스크롤, 내보내기용 HTML |

**모듈 계약**

```csharp
public interface IFeatureModule
{
    string Name { get; }                               // "viewer", "chat"
    void Initialize(ModuleContext context);            // 핸들러 등록
    void OnNotification(NppNotification notification); // 정규화된 알림
    void OnWebReady();                                 // 웹 페이지가 (다시) 로드됐다
    void OnPanelVisibilityChanged(bool visible);
    void OnSettingsChanged(PluginSettings settings);
    void Shutdown();
}

public sealed class ModuleContext
{
    public INppHost Host { get; }
    public IEditorGateway Editor { get; }
    public IWebBridge Web { get; }                     // On(type, handler), Post(type, payload)
    public IWebPage Page { get; }                      // EvaluateAsync, PrintToPdfAsync (내보내기)
    public ISettingsStore Settings { get; }
    public IClipboardService Clipboard { get; }
    public IDialogService Dialogs { get; }
    public IUiDispatcher Ui { get; }                   // 타이머, UI 스레드로 넘기기
}
```

`NppNotification`은 연동 템플릿의 `ScNotification`을 `PluginRoot`가 옮겨 담은 값 객체다. 종류는 `TextChanged`, `VerticalScroll`, `BufferActivated`, `FileSaved`, `FileRenamed`, `DarkModeChanged`, `Ready`다. 종료는 알림이 아니라 `IFeatureModule.Shutdown()`으로 전한다. 로그는 정적 `Logger`를 쓴다.

### 5.4 Page UI Checklist

#### 도킹 패널: 미리보기 탭

- [ ] 탭 바: "미리보기", "채팅" 두 탭. AI가 꺼져 있으면 탭 바 전체가 보이지 않는다 **(대체됨: 탭 바가 없다. ai-workspace-chat §5.4)**
- [ ] 본문 영역: 렌더링된 Markdown. 제목, 목록, 표, 인용, 링크, 이미지, 체크박스 목록
- [ ] 코드 블록: 언어가 지정되면 하이라이팅 적용
- [ ] 코드 블록: 언어 라벨 (언어가 지정된 경우만)
- [ ] 코드 블록: "복사" 버튼. 마우스를 올리면 보이고, 클릭하면 1.5초간 "복사됨"
- [ ] 안내 화면: 확장자 필터로 제외된 파일일 때 현재 파일 이름과 설정된 확장자를 보여준다
- [ ] 링크: 클릭하면 기본 브라우저에서 열린다. 패널 안에서 이동하지 않는다
- [ ] 테마: 라이트와 다크. Notepad++ 다크모드를 따라간다

#### 도킹 패널: 채팅 탭 (1단계)

> **대체됨 (2026-12-11)**: 탭은 없어졌다. 채팅은 별도 패널이다. 이 절의 탭, `ActiveTab`, `app.config`, `app.tabChanged`는 [ai-workspace-chat 설계](ai-workspace-chat.design.md) §3.3, §4.2, §5.1을 따른다.

- [ ] "준비 중" 문구

#### 도킹 패널: 런타임 없음 화면

- [ ] WebView2 런타임이 없다는 안내문 (WinForms 라벨)
- [ ] 런타임 내려받기 페이지를 여는 링크

#### 플러그인 메뉴

- [ ] 미리보기 열기/닫기 (열려 있으면 체크)
- [ ] 채팅 열기 (AI가 켜져 있을 때만)
- [ ] 스크롤 동기화 (체크)
- [ ] HTML로 내보내기
- [ ] PDF로 내보내기
- [ ] HTML로 클립보드에 복사
- [ ] 설정
- [ ] 정보 (플러그인 이름, 버전, 원본과 라이브러리 라이선스 고지)

#### 설정 창

- [ ] 일반: 테마 선택 (3개), 스크롤 동기화, 확장자 입력, 새 문서 포함, 사용자 CSS
- [ ] 내보내기: PDF 방향 (2개), 용지 (5개), 여백 4개, 내보낸 뒤 열기 2개
- [ ] AI: AI 기능 사용 체크박스
- [ ] 확인을 누르면 저장하고 즉시 반영한다. 취소하면 바뀌지 않는다

---

## 6. Error Handling

### 6.1 실패 상황과 처리

| 상황 | 처리 | 사용자에게 보이는 것 |
|------|------|----------------------|
| export 진입점에서 예외 | `SafeCall`이 잡아 로그에 남긴다. Notepad++로 예외를 넘기지 않는다 | 없음 |
| WebView2 런타임 없음 | `GetAvailableBrowserVersionString` 실패를 잡는다 | 패널에 안내문과 내려받기 링크 |
| WebView2 초기화 실패 (권한, 손상) | 로그에 남기고 패널에 오류 요약을 보여준다 | 안내문과 로그 파일 경로 |
| WebView2 프로세스 종료 (`ProcessFailed`) | 컨트롤을 다시 만들고 현재 문서를 다시 렌더링한다. 연속 3회 실패하면 멈춘다 | 잠깐 빈 화면, 또는 안내문 |
| 의존 DLL 로드 실패 | `AssemblyLoader`가 없는 파일을 로그에 남긴다. `PluginRoot`는 의존 타입을 쓰는 초기화(`CreateServices`)를 따로 감싸고 메뉴는 그와 상관없이 등록한다. WebView2 DLL이 빠진 경우는 패널을 처음 만들 때 잡는다 | 메뉴는 보이지만 패널을 열면 안내문. 다른 메뉴 명령은 안내 창 |
| Markdown 변환 예외 | `viewer.notice`(`error`)를 보낸다 | "이 문서를 렌더링하지 못했습니다" |
| 설정 파일 손상 | 기본값으로 시작하고 `.bak`으로 옮긴다 | 없음 (로그) |
| 내보내기 실패 (쓰기 권한 등) | 메시지 상자로 원인을 알린다 | 메시지 상자 |
| 웹 쪽 스크립트 오류 | `app.error`로 호스트에 보낸다 | 없음 (로그) |
| 알 수 없는 메시지 type | 로그에 남기고 무시한다 | 없음 |

### 6.2 스레드 규칙

- Notepad++는 WinForms 메시지 루프(`Application.Run`)를 돌리지 않는다. `await` 뒤에 UI 스레드로 돌아오려면 `WindowsFormsSynchronizationContext`가 걸려 있어야 한다. `WebViewHost.InitializeAsync`가 시작할 때 이를 확인하고 없으면 건다. 이 컨텍스트는 `Control.BeginInvoke`로 동작하므로 Notepad++의 메시지 루프에서도 처리된다 (M0에서 확인: 초기화 완료가 스레드 1에서 기록됨).
- 백그라운드 스레드(`Task.Run`)에서 UI 스레드로 넘어올 때는 `DockPanelForm.BeginInvoke`로 명시해서 넘긴다.
- `CoreWebView2`의 모든 호출은 UI 스레드에서 한다.
- Scintilla 호출(`GetText` 등)은 UI 스레드에서 한다.
- Markdown 변환과 문서 이미지 읽기는 UI 스레드 밖에서 한다.
- 설정 저장과 로그 쓰기는 UI 스레드에서 동기로 한다. 둘 다 작은 로컬 파일이고 드물게 일어나며(설정은 사용자가 무언가를 바꿨을 때, 로그는 한 번에 한 줄), 백그라운드로 옮기면 종료 시점에 내용을 잃지 않게 하는 처리가 더 필요해진다.
- UI 스레드에서 `.Result`나 `.Wait()`로 비동기 작업을 기다리지 않는다.

### 6.3 로그

- `plugin.log`에 시각, 수준, 메시지, 예외를 한 줄씩 남긴다.
- 문서 본문과 클립보드 내용은 남기지 않는다. 파일 경로는 남긴다.

---

## 7. Security Considerations

Markdown 문서에는 임의의 HTML이 들어갈 수 있고, WebView2 안의 스크립트는 호스트로 메시지를 보낼 수 있다. 2단계에서 호스트가 에디터 수정과 AI 호출을 처리하게 되므로, 문서 안의 스크립트가 실행되지 않게 1단계부터 막는다.

- [ ] **CSP**: `index.html`에 `default-src 'none'; script-src https://app.aimdpp.example; style-src https://app.aimdpp.example 'unsafe-inline'; img-src https://doc.aimdpp.example https: data:; font-src https://app.aimdpp.example`를 둔다. 인라인 스크립트와 `onerror` 같은 이벤트 특성이 실행되지 않는다
- [ ] **탐색 차단**: `NavigationStarting`에서 `https://app.aimdpp.example/index.html` 이외의 이동을 취소한다. `NewWindowRequested`도 취소한다
- [ ] **링크**: `viewer.openLink`는 `http`, `https`, `mailto`만 연다. `file:`과 그 밖의 스킴은 무시한다
- [ ] **문서 이미지 응답**: 이미지 확장자만 응답한다. 요청 경로를 정규화한 뒤 파일이 실제로 있는지 확인한다
- [ ] **메시지 출처 확인**: `WebMessageReceived`에서 `Source`가 `https://app.aimdpp.example`인지 확인한다
- [ ] **WebView2 설정**: 기본 컨텍스트 메뉴, 상태 표시줄, 확대/축소 컨트롤, 자동 완성, 암호 저장을 끈다. DevTools는 `DevToolsEnabled` 설정이 켜진 경우만 허용한다
- [ ] **네트워크**: 기본 설정에서는 외부로 나가는 요청이 없다 (Plan NFR). 플러그인 코드는 네트워크 요청을 하지 않고, 문서가 가리킨 네트워크 공유에도 연결하지 않는다. 문서의 http(s) 이미지는 "원격 이미지 표시"(`AllowRemoteImages`, 기본 꺼짐)를 켰을 때만 WebView2가 요청한다. CSP의 `img-src https:`는 이 설정을 켰을 때를 위해 남겨 두고, 꺼져 있을 때는 viewer.js와 `WebViewHost`가 막는다 (`WebViewHost`는 모든 이미지 요청을 보므로 CSS의 `url()`, `srcset`, `poster`도 막힌다). viewer.js는 본문을 붙이기 전에 `link`, `meta`, `base` 요소를 뺀다. `link rel=preconnect` 같은 것은 CSP와 요청 가로채기를 거치지 않고 외부 연결을 열 수 있고, `meta refresh`는 패널을 계속 다시 로드하게 만들 수 있기 때문이다. 내보낸 HTML 파일에는 문서에 적힌 주소가 그대로 남는다 (그 파일을 여는 브라우저의 일이다)
- [ ] **비밀 정보**: 1단계에는 API 키가 없다. 2단계에서 DPAPI 저장을 추가한다

---

## 8. Test Plan

bkit 템플릿의 L1(API)·L2(Playwright)·L3(E2E) 구분은 웹 서비스 기준이다. 이 프로젝트에는 아래처럼 대응시킨다.

### 8.1 Test Scope

| Type | Target | Tool | Phase |
|------|--------|------|-------|
| L1: 단위 테스트 | Notepad++ 없이 도는 C# 로직 | xUnit (`dotnet test`) | Do |
| L2: UI 동작 확인 | 도킹 패널, 메뉴, 설정 창 | Notepad++에서 수동 확인 (README 체크리스트) | Do |
| L3: 시나리오 확인 | 원본 대체 여부, 공존, 설치 환경 | Notepad++에서 수동 확인 | Check |

JS는 1단계에서 자동 테스트를 두지 않는다. 로직을 C# 쪽에 두고 JS는 화면 조작만 하도록 얇게 유지한다.

### 8.2 L1: 단위 테스트

| # | 대상 | 테스트 | 기대 결과 |
|---|------|--------|-----------|
| 1 | `MessageRouter` | 등록된 type으로 분배 | 해당 핸들러만 한 번 호출 |
| 2 | `MessageRouter` | 같은 type 중복 등록 | 예외 |
| 3 | `MessageRouter` | 알 수 없는 type, 깨진 JSON | 예외 없이 무시, 로그 1건 |
| 4 | `MessageRouter` | 핸들러가 예외를 던짐 | 라우터 밖으로 나가지 않음 |
| 5 | `MessageRouter` | `app.ready` 전 `Post` | 큐에 쌓였다가 순서대로 전송 |
| 6 | `MarkdownRenderer` | 언어가 있는 코드 펜스 | `<code class="language-sql">` |
| 7 | `MarkdownRenderer` | 최상위 블록 | 블록마다 올바른 `data-line` |
| 8 | `MarkdownRenderer` | 표, 체크박스 목록, 각주 | 원본과 같은 확장이 적용된 HTML |
| 9 | `MarkdownRenderer` | 빈 문자열, null | 빈 HTML, 예외 없음 |
| 10 | `ExtensionFilter` | 필터 `md`, 파일 `a.cmd` | 제외 |
| 11 | `ExtensionFilter` | 필터 비어 있음 | 모든 파일 포함 |
| 12 | `ExtensionFilter` | 저장 전 문서, `IncludeNewFiles` 참/거짓 | 설정대로 |
| 13 | `ExtensionFilter` | 대소문자, 공백, 앞에 점이 붙은 입력 (`.MD, markdown`) | 정규화 후 일치 |
| 14 | `ScrollSync` | 첫 줄, 마지막 줄, 줄 수 0 | 비율 0, 1, 0. 0으로 나누지 않음 |
| 14-1 | `ViewerModule` (가짜 구현으로) | 에디터 스크롤, 동기화 꺼짐, 문서 전환 직후, 같은 줄 반복 | 전송, 전송 안 함, 새 본문 뒤에 전송, 한 번만 전송 |
| 15 | `RenderScheduler` | 연속 변경 5회 | 렌더링 1회 |
| 16 | `RenderScheduler` | 늦게 끝난 이전 순번 결과 | 버려짐 |
| 17 | `JsonSettingsStore` | 저장 후 읽기 | 모든 값 일치 |
| 18 | `JsonSettingsStore` | 파일 없음, 깨진 JSON | 기본값, `.bak` 생성 |
| 19 | `JsonSettingsStore` | 알 수 없는 필드가 있는 JSON | 무시하고 읽음 |
| 20 | `CfHtml` | 한글이 든 HTML | 헤더의 오프셋이 UTF-8 바이트 기준으로 맞음 |
| 21 | `HtmlExporter` | 본문과 CSS 조립 | 단일 파일, 외부 참조 없음, `no-export` 요소 없음 |
| 22 | `PdfExporter` | 설정 → 인쇄 설정 변환 | 용지 크기와 여백이 인치로 맞게 변환됨 |
| 22-1 | `ViewerExports` (가짜 구현으로) | 저장 위치 묻기, 취소, 본문 없음, 실패, 내보낸 뒤 열기 | 기본 이름과 폴더, 파일 없음, 안내, 오류 메시지, 설정대로 |
| 22-2 | `SettingsDialog` (화면에 띄우지 않고) | 설정 → 창 → 설정 | 모든 값 일치, 창에 없는 항목은 그대로 |
| 23 | `DocResourceHandler` | `../img/a.png`, 이미지가 아닌 확장자, 없는 파일 | 응답, 404, 404 |
| 24 | `ArchitectureTests` | `Viewer/` 소스의 `using` | `Chat`, `Core`, `Infrastructure.Npp` 없음 |
| 25 | `ArchitectureTests` | `Chat/` 소스의 `using` | `Viewer` 없음 |
| 26 | `ArchitectureTests` | `Core` 어셈블리 참조 | `System.Windows.Forms`, WebView2 없음 |

테스트 프로젝트가 export 처리된 DLL을 참조하지 못하면, 플러그인 프로젝트의 소스 파일을 링크로 포함해 컴파일한다. M0에서 확인한다.

### 8.3 L2: UI 동작 확인

| # | 위치 | 동작 | 기대 결과 |
|---|------|------|-----------|
| 1 | 메뉴 | 미리보기 열기/닫기 | 패널이 뜨고 메뉴에 체크. 다시 누르면 닫히고 체크 해제 |
| 2 | 패널 | X로 닫기 | 메뉴 체크 해제 |
| 3 | 패널 | md 파일에서 타이핑 | 깜빡임 없이 본문만 갱신, 스크롤 위치 유지 |
| 4 | 패널 | 에디터 스크롤 | 뷰어가 같은 내용 위치로 이동 |
| 5 | 패널 | 다른 문서 탭으로 전환 | 그 문서가 렌더링됨 |
| 6 | 패널 | 코드 블록에 마우스, 복사 클릭 | "복사됨" 표시, 붙여넣으면 원문과 같음 |
| 7 | 패널 | 상대경로 이미지(`./a.png`, `../img/b.png`) | 표시됨 |
| 8 | 패널 | 링크 클릭 | 기본 브라우저에서 열림, 패널은 그대로 |
| 9 | 패널 | `<img src=x onerror=alert(1)>`이 든 문서 | 경고창이 뜨지 않음 |
| 10 | 메뉴 | 스크롤 동기화 끄기 | 에디터를 스크롤해도 뷰어가 움직이지 않음 |
| 11 | 메뉴 | HTML로 내보내기 | 저장한 파일을 브라우저로 열면 하이라이팅 포함, 복사 버튼 없음 |
| 12 | 메뉴 | PDF로 내보내기 | 용지·방향·여백이 설정대로, 탭 바와 버튼 없음 |
| 13 | 메뉴 | HTML로 클립보드에 복사 | Word나 메일에 서식과 함께 붙음 |
| 14 | 설정 | 테마 변경 | 즉시 반영 |
| 15 | 설정 | 사용자 CSS 입력 | 즉시 반영 |
| 16 | 설정 | 확장자 `md` 입력 후 txt 파일 열기 | 안내 화면 |
| 17 | 설정 | AI 기능 사용 켜기 | 탭 바와 "채팅 열기" 메뉴가 나타남. 채팅 탭은 "준비 중" **(대체됨: ai-workspace-chat 설계)** |
| 18 | 설정 | AI 기능 사용 끄기 | 탭 바와 메뉴 항목이 사라짐 **(대체됨: ai-workspace-chat 설계)** |
| 19 | Notepad++ | 다크모드 전환 (테마가 "따라가기"일 때) | 뷰어 테마가 따라 바뀜 |

### 8.4 L3: 시나리오 확인

| # | 시나리오 | 절차 | 통과 조건 |
|---|----------|------|-----------|
| 1 | 공존 | 원본 MarkdownViewer++와 함께 설치하고 둘 다 연다 | 두 패널이 모두 동작 |
| 2 | 원본 대체 (SC-01) | 원본을 제거하고 평소 쓰는 md 문서 5개로 미리보기, 스크롤, HTML/PDF 내보내기 | 원본에서 되던 일이 모두 됨 |
| 3 | 코드 블록 (SC-02) | sql, bash, powershell, json, csharp, python, yaml 코드 블록이 든 문서 | 모두 하이라이팅, 복사 1클릭 |
| 4 | Program Files 설치 | `C:\Program Files\Notepad++\plugins\`에 설치 후 일반 사용자로 실행 | 권한 오류 없음, UserData가 `%APPDATA%`에 생김 |
| 5 | 런타임 없음 | WebView2 로더가 런타임을 찾지 못하게 한 상태로 실행 | Notepad++가 정상 동작, 패널에 안내문 |
| 6 | 오프라인 | 네트워크를 끊고 실행 | 모든 기능 동작, DevTools Network에 외부 요청 0건 (기본 설정. `https:` 이미지는 대체 문구로 보인다) |
| 7 | 큰 문서 | 1MB 이상 md 파일에서 타이핑 | 타이핑이 끊기지 않음 |
| 8 | 종료 | 패널을 연 채 Notepad++ 종료 후 재실행 | 오류 없음, 설정 유지 |
| 9 | 순수 뷰어 (SC-04 일부) | AI가 꺼진 기본 상태 | 채팅 관련 UI가 보이지 않음 |

### 8.5 테스트 자료

| 자료 | 내용 |
|------|------|
| `tests/samples/basic.md` | 제목, 목록, 표, 인용, 링크, 체크박스, 각주 |
| `tests/samples/code.md` | 언어별 코드 블록 7종과 언어 없는 블록 |
| `tests/samples/images.md` | `./`, `../`, `https:` 이미지 |
| `tests/samples/unsafe.md` | `<script>`, `onerror`, `javascript:` 링크 |
| `tests/samples/large.md` | 1MB 이상. 저장소에 넣지 않는다. 확인할 때 `basic.md`를 이어 붙여 만든다 |
| `tests/samples/sub/smoke.md` | `scripts/smoke-test.ps1`이 여는 문서. 표, 코드 블록, 상위 폴더 이미지, 스크롤할 수 있을 만큼의 문단 150개 |

**smoke test가 확인하는 것** (`SmokeProbe.cs`): 렌더링과 하이라이팅 → 에디터를 120줄로 스크롤 → `ExecuteScriptAsync`로 웹의 테마, 배경색, 본문 글자 간격, 뷰어 맨 위에 걸친 블록의 줄 번호를 읽는다. 뷰어 맨 위의 블록이 에디터 맨 위의 줄을 담고 있어야 통과한다. 이어서 메뉴 명령과 같은 경로로 HTML과 PDF를 설정 폴더에 내보내고, AI 설정을 뒤집었다 되돌려 "채팅 열기" 메뉴 항목이 빠지고 다시 들어가는지 로그에 남긴다. `-SettingsJson`으로 설정을 넣고 `-Expect`로 로그에 있어야 할 내용을 정규식으로 지정할 수 있다 (다크 테마, 사용자 CSS, 동기화 끄기 확인에 쓴다).

---

## 9. Clean Architecture

### 9.1 Layer Structure

| Layer | Responsibility | Location |
|-------|----------------|----------|
| **Presentation** | 화면: 웹 자산, 도킹 폼, 설정 창 | `assets/`, `Infrastructure/Docking/`, `Infrastructure/Settings/SettingsDialog.cs` |
| **Application** | 기능 흐름: 알림을 받아 렌더링·스크롤·내보내기를 조율 | `Viewer/ViewerModule.cs`, `Viewer/RenderScheduler.cs`, `Chat/ChatModule.cs`, `PluginRoot.cs` |
| **Domain** | 순수 로직과 값: 변환, 필터, 스크롤 계산, 설정 모델 | `Viewer/MarkdownRenderer.cs`, `ExtensionFilter.cs`, `ScrollSync.cs`, `Export/CfHtml.cs`, `Settings/PluginSettings.cs`, `Abstractions/` |
| **Infrastructure** | 외부 연동: Notepad++, WebView2, 파일 | `Infrastructure/Npp/`, `NppAdapters/`, `Web/`, `Hosting/`, `Settings/JsonSettingsStore.cs` |

### 9.2 Dependency Rules

```
PluginEntry ─▶ PluginRoot ─▶ ViewerModule ─┐
                    │        ChatModule ───┼─▶ Abstractions (INppHost, IEditorGateway, IWebBridge, …)
                    │                      │            ▲
                    └─▶ NppAdapters, Web, Settings ─────┘ (구현)
```

- 모듈은 추상화에만 의존한다. 구현은 `PluginRoot`가 넣어준다.
- 생성자 주입만 쓴다. DI 컨테이너는 넣지 않는다. 객체가 20개 안팎이라 `PluginRoot`에서 직접 만드는 편이 단순하다.

### 9.3 This Feature's Layer Assignment

§5.3의 Component List에 위치를 적었다.

---

## 10. Coding Convention Reference

### 10.1 Naming Conventions

| Target | Rule | Example |
|--------|------|---------|
| 네임스페이스 | `AIMarkdownPlusPlus.{영역}` | `AIMarkdownPlusPlus.Viewer` |
| 클래스, 메서드, 속성 | PascalCase | `MarkdownRenderer.Render()` |
| 인터페이스 | `I` 접두어 | `IWebBridge` |
| 비공개 필드 | `_camelCase` | `_router` |
| 비동기 메서드 | `Async` 접미어 | `InitializeAsync()` |
| 메시지 type | `{영역}.{동작}`, 소문자 camelCase | `viewer.copyCode` |
| JS 파일 | 소문자 | `viewer.js` |
| CSS 클래스 | kebab-case | `code-toolbar` |

### 10.2 This Feature's Conventions

| Item | Convention Applied |
|------|-------------------|
| 연동 템플릿 | `Infrastructure/Npp/` 아래 파일은 고치지 않는다. 필요한 상수(다크모드 메시지 등)는 `NppAdapters/`에 따로 정의한다 |
| 예외 | export 진입점, 메시지 핸들러, 타이머 콜백, 비동기 작업의 최상위에서 반드시 잡는다. 그 안쪽에서는 빈 `catch`를 쓰지 않는다. 예외는 버리는 이유를 주석으로 적은 세 곳뿐이다: 로그 쓰기 자체의 실패(`Logger`), 종료 중에 도착한 UI 작업(`UiDispatcher.Post`), 잘못된 `%` 표기의 디코딩(viewer.js) |
| 문자열 | 화면에 보이는 문구는 한국어. 로그는 영어 |
| JS | 빌드 도구와 npm을 쓰지 않는다. ES 모듈로 나눈 일반 JS다 |
| 주석 | 설계 근거가 있는 곳에 `// Design Ref: §4.3 — 이유` 형식으로 남긴다 |
| 커밋 | 한국어 + Conventional Commits 접두어. 모듈 단위로 나눈다 |

### 10.3 설정과 환경

환경 변수는 쓰지 않는다. 모든 설정은 §3.1의 `settings.json`에 있다.

---

## 11. Implementation Guide

### 11.1 File Structure

§2.4 참고.

### 11.2 Implementation Order

1. [ ] upstream 히스토리 병합 (`git merge upstream/master --allow-unrelated-histories`), 작업 브랜치 `feature/phase1-webview2` 생성
2. [ ] M0 검증: export 방식 확정, 최소 플러그인이 Notepad++에서 로드되고 WebView2가 "hello"를 표시
3. [ ] 솔루션 골격: Core, NppPlugin, Tests 프로젝트, `build/` 설정, 연동 템플릿 최신본 반입, `.gitignore`, `.editorconfig`
4. [ ] 호스트 기반: `PluginEntry`, `PluginRoot`, `AssemblyLoader`, `Logger`, 추상화와 어댑터, 설정 저장소
5. [ ] 웹 기반: `DockPanelForm`, `WebViewHost`, `MessageRouter`, `index.html`, `bridge.js`, `app.js`, 런타임 없음 화면
6. [ ] 뷰어: `MarkdownRenderer`, `RenderScheduler`, `ViewerModule`, `viewer.js`, 확장자 필터, 문서 이미지
7. [ ] 코드 블록: highlight.js 번들, 언어 라벨, 복사 버튼
8. [ ] 스크롤 동기화
9. [ ] 테마와 사용자 CSS, 다크모드 연동
10. [ ] 내보내기: HTML, PDF, HTML 클립보드 복사
11. [ ] 설정 창, 메뉴 전체, 탭 구조와 AI 토글, 정보 창
12. [ ] 원본 `MarkdownViewerPlusPlus/` 폴더 삭제, 라이선스 고지 정리, README (빌드·설치·수동 테스트 체크리스트), `scripts/install.ps1`

### 11.3 Session Guide

#### Module Map

| Module | Scope Key | Description | 구현 순서 항목 | Estimated Turns |
|--------|-----------|-------------|:--------------:|:---------------:|
| M0 검증과 골격 | `module-0` | upstream 병합, export 검증, 솔루션 골격 | 1~3 | 30-40 |
| 호스트와 웹 기반 | `module-1` | 진입점, 조립, 설정 저장소, 도킹 패널, WebView2 호스트, 라우터 | 4~5 | 40-50 |
| 뷰어 핵심 | `module-2` | 렌더링, 갱신 예약, 확장자 필터, 문서 이미지, 코드 블록 | 6~7 | 40-50 |
| 동기화와 테마 | `module-3` | 스크롤 동기화, 테마, 사용자 CSS, 다크모드 | 8~9 | 25-35 |
| 내보내기와 설정 | `module-4` | 내보내기 3종, 설정 창, 메뉴, 탭과 AI 토글 | 10~11 | 35-45 |
| 정리 | `module-5` | 원본 폴더 삭제, 라이선스, README, 설치 스크립트 | 12 | 15-20 |

#### Recommended Session Plan

| Session | Phase | Scope | Turns |
|---------|-------|-------|:-----:|
| Session 1 | Plan + Design | 전체 (완료) | - |
| Session 2 | Do | `--scope module-0` | 30-40 |
| Session 3 | Do | `--scope module-1` | 40-50 |
| Session 4 | Do | `--scope module-2` | 40-50 |
| Session 5 | Do | `--scope module-3,module-4` | 60-80 |
| Session 6 | Do + Check | `--scope module-5`, 이후 `/pdca analyze` | 40-50 |

`module-0`의 M0 검증이 실패하면 §2.5의 다음 후보로 넘어간다. 세 후보가 모두 실패하면 구현을 멈추고 export 방식을 다시 정한다.

---

## 12. 열린 항목

| 항목 | 확인 시점 |
|------|-----------|
| ~~export 방식 확정~~ | 해결 (module-0): IL 왕복 방식. §2.5 |
| ~~최신 연동 템플릿의 출처와 버전, 라이선스 확인~~ | 해결 (module-0): NppCSharpPluginPack, Apache-2.0. §2.5 |
| ~~테스트 프로젝트가 export 처리된 DLL을 참조할 수 있는지~~ | 해결 (module-0): export는 `dist/`에만 하고 테스트는 `bin/`의 관리 DLL을 참조한다 |
| ~~`.example` 가상 호스트 이름에서 첫 로드 지연이 없는지~~ | 해결 (module-0): WebView2 준비부터 `app.ready` 수신까지 약 0.2초 |
| ~~`Markdig.Signed` 1.6과 그 의존 DLL 4개가 `AssemblyResolve`로 버전 불일치 없이 로드되는지~~ | 해결 (module-2): 포터블 Notepad++에서 렌더링까지 확인. 원본 플러그인을 함께 설치한 상태에서도 통과했다. 단, 원본의 패널을 실제로 연 상태(원본의 Markdig가 올라온 상태)는 §8.4의 1번에서 직접 확인한다 |
| 도킹 패널 안의 WebView2에서 키 입력과 포커스가 정상인지 (2단계 채팅 입력창에 중요) | 미확인. 설정 창은 WebView2가 아니라 WinForms 창으로 만들어서 module-4에서도 확인할 기회가 없었다. 1단계의 패널에는 입력 요소가 없다. §8.3의 수동 확인 때 코드 블록의 "복사" 버튼을 Tab과 Enter로 눌러 보는 것으로 확인한다 |
| ~~원본 `README.md`, `appveyor.yml`, `_config.yml`, `licenses/`(원본 의존 라이브러리 라이선스)의 정리~~ | 해결 (module-5): 원본의 빌드 설정을 지우고 README를 새로 썼다. `licenses/`는 지금 쓰는 라이브러리의 것으로 바꿨다 |
| 회사 PC의 Notepad++ 버전과 WebView2 런타임 설치 여부 | 미확인. 회사 PC에서 직접 확인해야 한다 |
| §8.3, §8.4의 수동 확인 | 미실시. README의 "직접 눌러 봐야 하는 것"에 체크리스트로 옮겼다. `/pdca analyze` 전에 한다 |

---

## Version History

| Version | Date | Changes | Author |
|---------|------|---------|--------|
| 0.1 | 2026-12-10 | 1단계 설계 초안. Option B(전면 재작성) 선택, 원본 분석과 개발 환경 확인 결과 반영 | tawool83 |
| 0.2 | 2026-12-10 | module-0 결과 반영: export 방식 확정(IL 왕복), 연동 템플릿 출처, 스레드 규칙 구체화, 열린 항목 4건 해결 | tawool83 |
| 0.3 | 2026-12-10 | module-1 결과 반영: `app.initialized` 메시지 추가, 키 입력·포커스 확인을 module-4로 미룸 | tawool83 |
| 0.4 | 2026-12-10 | module-2 결과 반영: `viewer.rendered`·`viewer.imageFailed` 메시지 추가, 문서 이미지 주소 형식 확정, highlight.js 번들 구성, Markdig 로드 확인 | tawool83 |
| 0.5 | 2026-12-10 | module-3 결과 반영: `viewer.render`의 `firstLine`을 `scroll`로 교체, `viewer.scrollTo`에 `lineCount` 추가, 스크롤 동기화 세부 규칙, CSS 파일 구성, smoke test 확인 범위 | tawool83 |
| 0.6 | 2026-12-10 | module-4 결과 반영: `IWebPage` 추가, 내보내기 세부(스냅샷, CSS 구성, 내보낸 HTML의 CSP, 클립보드의 일반 텍스트), 메뉴 항목 숨기기 방식, CSS 파일 구성, smoke test 확인 범위 | tawool83 |
| 0.7 | 2026-12-10 | module-5 결과 반영: 원본 폴더와 빌드 설정 삭제, 라이선스 폴더 구성, 설치 스크립트, 열린 항목 정리 | tawool83 |
| 0.8 | 2026-12-10 | 분석(Check) 결과 반영: 원격 이미지 설정(`AllowRemoteImages`, 기본 꺼짐), 네트워크 공유 이미지 거부와 백그라운드 읽기, 의존 DLL 로드 실패 처리, 스레드 규칙과 빈 catch 규칙을 실제에 맞춤, §2.4·§5.3의 이름 정정 | tawool83 |
| 0.9 | 2026-12-10 | 재확인 결과 반영: 본문의 `link`·`meta`·`base` 제거, §1.2의 스레드 문구를 §6.2와 맞춤 | tawool83 |
| 0.10 | 2026-12-11 | 스크롤 동기화를 양방향으로 (§4.3, `viewer.scrolled`) | tawool83 |
