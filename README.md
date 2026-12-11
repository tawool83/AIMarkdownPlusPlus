# AIMarkdownPlusPlus

Notepad++ 안에서 Markdown을 미리 보고, 작업 폴더의 문서를 AI 채팅으로 다루기 위한 플러그인이다.
[MarkdownViewer++](https://github.com/nea/MarkdownViewerPlusPlus)에서 출발해 렌더링을 WebView2로 다시 작성했다.

현재 구현된 것은 뷰어, 별도 패널로 뜨는 채팅 화면, 작업 폴더 지정까지다.
**AI와 대화하는 기능은 아직 없다.** 채팅 패널에는 입력창이 있지만 보내기 버튼은 꺼져 있다.
AI 공급자 연결, 폴더 검색, 파일 작업은 [계획 문서](docs/01-plan/features/ai-workspace-chat.plan.md)의 다음 단계다.

## 기능

- 도킹 패널에 현재 문서를 실시간으로 렌더링한다. 편집 중에는 본문만 바뀌고 보던 위치가 유지된다.
- 코드 블록: 언어 라벨, 하이라이팅(highlight.js), 클릭 한 번으로 원문 복사.
- 에디터를 스크롤하면 미리보기가 같은 줄로 따라간다.
- 문서 기준 상대경로 이미지(`./a.png`, `../img/b.png`)를 표시한다.
- 라이트/다크 테마. Notepad++의 다크 모드를 따라갈 수 있다. 사용자 CSS를 넣을 수 있다.
- HTML 파일, PDF 파일, 서식 있는 클립보드 복사로 내보낸다.
- 확장자 필터로 미리보기할 파일을 고른다.
- 기본 설정에서는 외부 네트워크를 쓰지 않는다. 문서의 `http(s)` 이미지는 설정에서 "원격 이미지 표시"를 켰을 때만 받아 온다. 문서가 가리킨 네트워크 공유(`\\host\share`)의 이미지는 열지 않는다.
- 문서에 들어 있는 스크립트는 실행되지 않는다.

"AI 기능 사용"을 켜면(기본값은 꺼짐) 다음이 더해진다.

- 채팅 패널이 미리보기와 따로 뜬다. 처음에는 아래쪽에 붙고, 끌어서 옮기면 Notepad++가 그 자리를 기억한다.
- 작업 폴더를 하나 지정한다. 메뉴의 **작업 폴더 지정...**, **현재 문서의 폴더를 작업 폴더로**, 또는 설정 창에서 정한다.
- 지정한 폴더는 Notepad++의 "폴더를 작업 영역으로" 창에 열리고, 채팅 패널에 폴더 이름과 문서 수(md, markdown, txt)가 나온다.
- 드라이브 전체, 사용자 폴더 전체, 네트워크 경로는 작업 폴더로 쓸 수 없다. `.git` 같은 점 폴더, 숨김 항목, 링크(심볼릭 링크, 정션)는 세지 않는다.

폴더 창에 자동으로 열리지 않는 경우가 있다. Notepad++ 환경 설정에서 "폴더를 끌어다 놓으면 폴더 안의 파일을 모두 연다"를
켜 둔 경우다. 이때는 채팅 패널에 안내가 나오고, **보기 > 폴더를 작업 영역으로**에서 직접 추가하면 된다.
작업 폴더를 바꿔도 이전 폴더는 폴더 창에 남는다. 필요 없으면 폴더 창에서 직접 제거한다.

원본에 있던 인쇄와 Outlook 메일 보내기는 없다. 원본의 설정(INI)은 가져오지 않는다.

## 요구 사항

| 항목 | 조건 |
|------|------|
| Notepad++ | x64. 8.5.7에서 확인했다. 다크 모드 따라가기는 8.4.1 이상 |
| Windows | 10 또는 11 |
| .NET Framework | 4.8 |
| WebView2 런타임 | 필요. Windows 11과 최신 Windows 10에는 들어 있다. 없으면 패널에 내려받기 안내가 나온다 |

원본 MarkdownViewer++와 함께 설치해도 된다. 이름, 메뉴, 설정 폴더가 모두 다르다.

## 빌드

.NET SDK 9 이상만 있으면 된다. Visual Studio는 필요 없다.

```powershell
dotnet build AIMarkdownPlusPlus.sln -c Release
dotnet test AIMarkdownPlusPlus.sln -c Release --no-build
```

빌드가 끝나면 `dist\AIMarkdownPlusPlus\`에 배포 폴더가 만들어진다.
솔루션 파일 이름을 꼭 적는다. 폴더만 지정하면 빌드 대상을 찾지 못할 수 있다.

## 설치

Notepad++를 닫고 실행한다. `C:\Program Files` 아래에 설치하려면 관리자 PowerShell이 필요하다.

```powershell
.\scripts\install.ps1                               # C:\Program Files\Notepad++
.\scripts\install.ps1 -NppDir D:\tools\npp          # 다른 위치나 포터블 버전
.\scripts\install.ps1 -Uninstall                    # 제거 (설정과 로그는 남는다)
```

직접 하려면 `dist\AIMarkdownPlusPlus` 폴더를 통째로 Notepad++의 `plugins` 폴더에 복사한다.

설치한 뒤 Notepad++의 **플러그인 > AIMarkdownPlusPlus > 미리보기 열기/닫기**로 연다.
기본 단축키는 없다. 필요하면 Notepad++의 단축키 설정에서 지정한다.

## 설정과 로그

| 파일 | 위치 |
|------|------|
| 설정 | `%APPDATA%\Notepad++\plugins\config\AIMarkdownPlusPlus\settings.json` |
| 로그 | 같은 폴더의 `plugin.log` (1MB를 넘으면 `plugin.log.1`로 한 번 넘긴다) |
| WebView2 프로필 | 같은 폴더의 `WebView2\` |

포터블 Notepad++에서는 `<Notepad++ 폴더>\plugins\Config\AIMarkdownPlusPlus\`다.
설정은 메뉴의 **설정...** 에서 바꾼다. 개발자 도구(`DevToolsEnabled`)만 `settings.json`을 직접 고쳐서 켠다.

## 확인

### 자동

```powershell
.\scripts\smoke-test.ps1 -NppDir <포터블 Notepad++ 폴더>
```

포터블 Notepad++에 플러그인을 넣고 실행해서 다음을 확인한 뒤 스스로 닫는다:
플러그인 로드, 패널 안의 WebView2, 렌더링과 하이라이팅, 문서 이미지, 스크롤 동기화,
HTML과 PDF 내보내기, AI 메뉴 항목 숨기기. 설치된 Notepad++는 건드리지 않는다
(`doLocalConf.xml`이 없는 폴더는 거부한다).

설정을 주면 채팅 패널까지 확인한다.

```powershell
# 작업 폴더가 있을 때: 채팅 패널이 문서 수를 보여준다 (경로의 \ 는 JSON이므로 \\ 로 쓴다)
.\scripts\smoke-test.ps1 -NppDir <폴더> `
    -SettingsJson '{"AiEnabled":true,"WorkFolder":"<저장소 경로>\\tests\\samples"}' `
    -Expect 'Chat rendered: state=ok, scanning=False, documents=[1-9]'

# 작업 폴더가 없어졌을 때
.\scripts\smoke-test.ps1 -NppDir <폴더> `
    -SettingsJson '{"AiEnabled":true,"WorkFolder":"C:\\no-such-folder\\x"}' -Expect 'Chat rendered: state=missing'
```

화면을 직접 보려면 환경 변수 `AIMDPP_SMOKE=1`, `AIMDPP_SMOKE_HOLD=1`을 주고 포터블 Notepad++를 `-multiInst`로 띄운다.
확인이 끝나도 닫히지 않는다. `AIMDPP_SMOKE_COMMAND=chat.useCurrentFolder`를 더하면 그 명령까지 실행한다.
포터블 Notepad++는 항상 `-multiInst`로 띄운다. 빼면 명령이 사용 중인 Notepad++ 창으로 넘어간다.

### 직접 눌러 봐야 하는 것

자동으로 확인할 수 없는 항목이다. `tests\samples\`의 문서를 쓴다.

**패널**

- [ ] md 파일에서 타이핑하면 깜빡임 없이 본문만 바뀌고 보던 위치가 유지된다
- [ ] 다른 문서 탭으로 바꾸면 그 문서가 렌더링된다
- [ ] 패널을 X로 닫으면 메뉴의 체크가 풀린다
- [ ] 코드 블록에 마우스를 올리고 "복사"를 누르면 "복사됨"이 뜨고, 붙여넣으면 원문과 같다 (`code.md`)
- [ ] "복사" 버튼을 Tab으로 찾아가 Enter로 누를 수 있다 (패널 안의 키 입력과 포커스)
- [ ] 링크를 누르면 기본 브라우저에서 열리고 패널은 그대로다 (`basic.md`)
- [ ] `unsafe.md`를 열어도 경고창이 뜨지 않는다
- [ ] `https:` 이미지가 있는 문서: 기본 설정에서는 대체 문구만 보이고, "원격 이미지 표시"를 켜면 이미지가 보인다
- [ ] 줄 바꿈(word wrap)을 켜거나 줄을 접은 상태에서도 스크롤이 맞는다

**메뉴와 설정**

- [ ] 스크롤 동기화를 끄면 에디터를 스크롤해도 미리보기가 움직이지 않는다
- [ ] HTML로 내보내기, PDF로 내보내기: 저장 위치를 묻고, 기본 이름이 문서 이름이다
- [ ] HTML로 클립보드에 복사한 뒤 Word나 메일에 붙이면 서식이 따라온다
- [ ] 설정 창의 배치가 어긋나지 않고, 확인을 누르면 바로 반영된다 (테마, 사용자 CSS, 확장자 필터)
- [ ] 확장자 필터에 `md`를 넣고 txt 파일을 열면 파일 이름과 확장자 목록이 있는 안내가 나온다
- [ ] AI 기능 사용을 켜면 메뉴에 "채팅 열기/닫기"와 작업 폴더 명령 둘이 나타나고, 끄면 사라진다
- [ ] Notepad++의 다크 모드를 바꾸면 미리보기 테마가 따라 바뀐다 (테마가 "Notepad++ 따라가기"일 때)

**채팅 패널과 작업 폴더** (AI 기능 사용을 켠 상태. 아직 사람이 확인하지 않은 항목이다)

- [ ] 미리보기와 채팅을 둘 다 열어 나란히 둔다. Notepad++를 껐다 켜면 둘 다 같은 자리에 돌아온다
- [ ] 채팅을 연 채 끄고, `settings.json`에서 `AiEnabled`를 `false`로 바꾼 뒤 켠다. 채팅 패널도 안내 창도 뜨지 않고 메뉴에 채팅이 없다
- [ ] 입력창에 한글을 넣는다. 조합 중인 글자가 깨지거나 두 번 들어가지 않는다 (조합 중 Enter 포함)
- [ ] 입력창에서 Enter, Shift+Enter, Tab, 방향키, Backspace, Delete가 동작하고 에디터로 새지 않는다
- [ ] 입력창에서 Ctrl+C / X / V / A / Z가 입력창에 적용되고 에디터의 문서는 바뀌지 않는다
- [ ] 입력창에 포커스가 있을 때 Ctrl+S, Ctrl+N, F3이 어떻게 되는지 적어 둔다 (동작하지 않아도 결함은 아니다)
- [ ] 패널을 클릭하면 포커스가 오고 에디터를 클릭하면 돌아간다. 패널을 떼어 띄운 상태에서도 같다
- [ ] **작업 폴더 지정...**: 폴더 선택 창이 뜨고, 고르면 폴더 창에 뜨고 채팅 패널에 문서 수가 나온다
- [ ] 드라이브 루트(`C:\`)를 고르면 이유와 함께 거절된다
- [ ] 설정 창의 작업 폴더: "찾아보기"가 동작하고, 잘못된 경로로 확인을 누르면 창이 닫히지 않고 이유가 나온다
- [ ] Notepad++를 껐다 켠다. 폴더 창에 작업 폴더가 그대로 있다
- [ ] 작업 폴더의 이름을 탐색기에서 바꾼 뒤 채팅 패널을 닫았다 연다. "폴더를 찾을 수 없습니다"와 "다시 지정"이 나온다
- [ ] OneDrive 안의 폴더를 작업 폴더로 지정한다. 문서 수가 0이 아니다
- [ ] 채팅 패널을 오른쪽으로 옮겨 폭을 200px쯤으로 줄인다. 버튼과 글자가 겹치지 않는다
- [ ] 다크 모드를 바꾸면 두 패널이 함께 바뀐다
- [ ] 이전 버전의 `settings.json`(탭이 있던 때의 것)으로 시작한다. 설정이 유지되고 미리보기 패널이 원래 자리에 뜬다

**환경**

- [ ] 원본 MarkdownViewer++와 함께 설치하고 두 패널을 모두 연다
- [ ] `C:\Program Files\Notepad++`에 설치해 일반 사용자로 실행한다 (권한 오류가 없어야 한다)
- [ ] 네트워크를 끊고 실행한다
- [ ] 1MB가 넘는 md 파일에서 타이핑이 끊기지 않는다 (`basic.md`를 이어 붙여 만든다)
- [ ] 패널을 연 채 Notepad++를 닫았다가 다시 켠다

## 구조

```
src/AIMarkdownPlusPlus.NppPlugin/   플러그인 (.NET Framework 4.8, x64)
  PluginEntry.cs, PluginRoot.cs     Notepad++ 진입점과 조립 지점
  Infrastructure/                   Notepad++ 연동, WebView2 호스트, 패널, 메시지 라우터, 설정
  Viewer/                           미리보기 패널: 렌더링, 스크롤 동기화, 내보내기
  Chat/                             채팅 패널: 작업 폴더의 상태와 지정 흐름
  assets/                           패널에 뜨는 웹 페이지 (index.html, chat.html, CSS, JS, highlight.js)
src/AIMarkdownPlusPlus.Core/        작업 폴더의 경로 검사와 파일 세기. AI 공급자가 여기에 들어온다
tests/                              단위 테스트와 샘플 문서
build/                              배포 폴더 구성, 네이티브 export 처리
scripts/                            install.ps1, smoke-test.ps1
docs/                               계획과 설계 문서
```

`Viewer`와 `Chat`은 서로를 참조하지 않고 Notepad++ 연동 코드도 직접 쓰지 않는다. 각자 자기 패널과 메뉴 명령을 선언한다.
"이 경로가 작업 폴더 안인가"는 `Core`의 `WorkspacePath` 한 곳에서만 판단한다.
이 규칙들은 테스트(`ArchitectureTests`)가 검사한다. 자세한 내용은 설계 문서에 있다:
[뷰어](docs/02-design/features/ai-markdown-plusplus.design.md),
[채팅 패널과 작업 폴더](docs/02-design/features/ai-workspace-chat.design.md).

## 라이선스

MIT. [LICENSE](LICENSE) 참고.

MarkdownViewer++(Savas Ziplies, MIT)에서 출발했다. 함께 배포하는 라이브러리의 라이선스는
[licenses/](licenses/README.md)에 있다.
