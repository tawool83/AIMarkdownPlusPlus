# AIMarkdownPlusPlus

*[English](README.md) · 한국어*

Notepad++ 안에서 Markdown을 미리 보고, 작업 폴더의 문서를 AI 채팅으로 다루기 위한 플러그인이다.
[MarkdownViewer++](https://github.com/nea/MarkdownViewerPlusPlus)에서 출발해 렌더링을 WebView2로 다시 작성했다.

![설명](data:image/jpeg;base64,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)

현재 구현된 것은 뷰어, 별도 패널로 뜨는 채팅 화면, 작업 폴더 지정, AI와의 대화(Claude 또는 Ollama 같은 OpenAI 호환 서버),
그리고 채팅으로 작업 폴더의 문서를 찾고 고치는 것(변경안 확인, 적용, 되돌리기)이다.
의미가 비슷한 문서까지 찾는 색인 검색(D 단계)은 [계획 문서](docs/01-plan/features/ai-workspace-chat.plan.md)의 선택 단계로, 아직 하지 않았다.

## 기능

- 도킹 패널에 현재 문서를 실시간으로 렌더링한다. 편집 중에는 본문만 바뀌고 보던 위치가 유지된다.
- 코드 블록: 언어 라벨, 하이라이팅(highlight.js), 클릭 한 번으로 원문 복사.
- 에디터를 스크롤하면 미리보기가 같은 줄로 따라가고, 미리보기를 스크롤하면 에디터가 따라온다. 미리보기를 스크롤해도 커서는 움직이지 않는다.
- 문서 기준 상대경로 이미지(`./a.png`, `../img/b.png`)를 표시한다.
- 라이트/다크 테마. Notepad++의 다크 모드를 따라갈 수 있다. 사용자 CSS를 넣을 수 있다.
- HTML 파일, PDF 파일, 서식 있는 클립보드 복사로 내보낸다.
- 확장자 필터로 미리보기할 파일을 고른다.
- 기본 설정에서는 외부 네트워크를 쓰지 않는다. 문서의 `http(s)` 이미지는 설정에서 "원격 이미지 표시"를 켰을 때만 받아 온다. 문서가 가리킨 네트워크 공유(`\\host\share`)의 이미지는 열지 않는다.
- 문서에 들어 있는 스크립트는 실행되지 않는다.

"AI 기능 사용"을 켜면(기본값은 꺼짐) 다음이 더해진다.

- 채팅 패널이 미리보기와 따로 뜬다. 처음에는 아래쪽에 붙고, 끌어서 옮기면 Notepad++가 그 자리를 기억한다.
- 작업 폴더를 하나 지정한다. 메뉴의 **작업 폴더 지정...**, **현재 문서의 폴더를 작업 폴더로**, 또는 채팅 패널의 버튼으로 정한다. 자주 바뀌는 값이라 설정 창에는 두지 않는다.
- 지정한 폴더는 Notepad++의 "폴더를 작업 영역으로" 창에 열리고, 채팅 패널에 폴더 이름과 문서 수가 나온다.
  문서는 설정 창 AI 탭의 "AI가 읽을 확장자"(기본 md, markdown, txt, sql)로 센다.
- 드라이브 전체, 사용자 폴더 전체, 네트워크 경로는 작업 폴더로 쓸 수 없다. `.git` 같은 점 폴더, 숨김 항목, 링크(심볼릭 링크, 정션)는 세지 않는다.
- 설정 창의 AI 탭에서 공급자(Claude 또는 OpenAI 호환), 모델, API 키를 넣으면 채팅 패널에서 묻고 답이 흘러나오는 것을 본다.
  받는 중에는 [중단]으로 멈출 수 있고, 실패한 답에는 [다시 시도]가 붙는다.
- 답은 Markdown으로 보인다. 코드 블록에는 [복사] [삽입](커서 위치) [교체](선택 영역)가 붙는다. 길이 한도에서 끊긴 답에는 [이어서]가 붙는다.
  답 안의 이미지는 불러오지 않고, 링크는 기본 브라우저로 연다.
- 입력창 위의 [현재 문서] [선택 영역]을 켜고 보내면 그 내용을 질문에 붙인다(그 질문 한 번만). 저장하지 않은 수정도 보이는 그대로 붙는다.
  합쳐서 40만 자를 넘으면 보내지 않는다. 말풍선에는 "📎 파일 이름 (N줄)"만 보인다.
- 대화는 작업 폴더마다 따로 저장된다. 패널을 열면 그 폴더의 마지막 대화가 이어지고, 위쪽 막대에서 지난 대화를 고르거나 지운다.
- 공급자로 **OpenAI 호환**을 고르면 Ollama, LM Studio 같은 이 PC의 로컬 모델이나 OpenAI를 쓴다. 엔드포인트는 `/v1`까지 적고(Ollama 기본 `http://localhost:11434/v1`), 로컬 서버는 키가 없어도 된다.
  설정 창의 [연결 확인]이 모델 목록을 불러와 고르게 해 준다. Ollama가 꺼져 있으면 "실행 중이 아닌 것 같습니다"라고 알려 준다.
- 처음 보낼 때 "내용이 api.anthropic.com(또는 고른 서버)으로 전송된다"는 확인 창이 한 번 뜬다. 거절하면 아무것도 보내지 않는다. 이 PC 안의 서버(localhost)는 묻지 않는다.

**작업 폴더의 문서 찾기와 고치기**

- 작업 폴더가 있으면 AI가 그 안의 문서를 스스로 찾아보고 읽는다(파일 목록, 글 찾기, 읽기). 폴더의 문서를 통째로 보내지는 않는다.
  AI가 검색어를 정해 찾게 하고, 걸린 줄과 AI가 고른 파일(또는 줄 범위)만 보낸다. 검색은 글자 그대로 찾는 방식이다.
- 답 위의 접힌 "도구 N번"에 무엇을 읽었는지 나오고, 근거(`파일:줄`)를 누르면 Notepad++에서 그 줄이 열린다.
  읽는 것은 "AI가 읽을 확장자"의 파일뿐이고, 한 번에 읽는 줄 수는 설정의 "한 번에 읽을 줄 수"(기본 2,000줄)다. 폴더 밖은 읽지 못한다.
- OpenAI 호환(Ollama 등)도 도구 호출을 지원하는 모델이면 같다(Ollama라면 qwen2.5, qwen3, llama3.1 등).
  지원하지 않는 모델이면 대화로만 답하고 그렇다고 알려 준다. Ollama는 문맥 길이가 작으면 앞부분을 조용히 버려 도구를 잘 못 쓴다.
  `OLLAMA_CONTEXT_LENGTH=16384`처럼 늘려 두는 것이 좋다. 메모리가 적은 PC에서는 다른 PC의 Ollama 주소를 엔드포인트로 적어도 된다.
- 파일을 고쳐 달라고 하면 AI는 바로 고치지 않고 **변경안**을 낸다. 답 아래 카드에 파일별 바뀌는 줄 수와 미리 보기가 나오고,
  [적용] [거절] [비교](또는 [모두 적용] [모두 거절])로 정한다. [비교]는 바뀌는 내용을 Notepad++ 새 탭(diff)으로 연다.
  - 적용하면 원래 인코딩(BOM, UTF-16, ANSI)과 줄바꿈(CRLF/LF)을 지켜 쓰고, 원본을 `plugins\Config\AIMarkdownPlusPlus\backups\`에 남긴다.
  - 변경안을 만든 뒤 파일이 바뀌었으면 쓰지 않는다. Notepad++에 저장하지 않은 수정이 있는 파일도 쓰지 않는다.
    열려 있지만 수정이 없는 파일은 적용한 뒤 탭이 새 내용으로 다시 읽힌다.
  - 적용·거절·되돌린 결과는 다음 질문과 함께 AI에게 알린다.
  - 새 파일도 변경안으로 만든다(카드에 "새 파일" 표시). 적용해야 만들어지고, 이미 있는 파일은 덮지 않는다.
  - 카드의 [되돌리기]는 그 변경안으로 바꾼 파일을 한 번에 적용 전으로 돌린다(새로 만든 파일은 지운다). 적용한 뒤에 다시 고친
    파일과 Notepad++에 저장하지 않은 수정이 있는 파일은 건드리지 않는다. 원본 사본은 30일, 최근 변경안 200개까지 남긴다.
- AI가 도구를 너무 많이 부르면(질문 하나에 25번) 멈추고 "계속할까요?"와 [계속]이 나온다.
- 작업 폴더가 있으면 입력창 위에 자주 쓰는 작업(중복 내용 찾기, 오타와 맞춤법, 형식 통일, 요약 문서 만들기)이 있다.
  누르면 시작 문구가 입력창에 들어가고, 고쳐서 보내면 된다.

**API 키와 보안**

- 키는 Windows DPAPI(현재 사용자)로 암호화해 `settings.json`에 저장한다. 다른 PC나 다른 Windows 계정에서는 풀리지 않으므로
  설정 폴더를 옮기면 키를 다시 넣어야 한다. 같은 계정으로 도는 다른 프로그램은 풀 수 있다.
- 설정 창은 저장된 키를 다시 보여주지 않는다. 바꾸려면 새 키를 넣고, 지우려면 [지우기]를 누른다.
- 키는 로그, 채팅 화면, 오류 글 어디에도 남지 않는다. 그래도 `settings.json`은 남에게 주지 않는다.
- AI 호출은 플러그인(C#)이 직접 한다. 채팅 패널의 웹 페이지는 네트워크에 나가지 않는다.
- 대화 기록은 `plugins\Config\AIMarkdownPlusPlus\chats\` 아래에 **암호화하지 않은 JSON**으로 남는다(키는 들어가지 않는다).
  질문과 답, 붙인 문서와 AI가 도구로 읽은 파일 내용까지 그대로 들어가므로, 남기고 싶지 않은 대화는 [삭제]로 지운다. 자동으로 지우지는 않는다.
- AI가 읽은 파일 내용은 고른 공급자의 서버로 간다. 같은 대화에서 다음 질문을 하면 앞에서 읽은 내용도 이력으로 다시 간다.
  보내고 싶지 않은 폴더는 작업 폴더로 정하지 않거나, 로컬 모델을 쓴다.
- AI는 변경안을 낼 뿐 직접 쓰지 않는다. 파일은 사용자가 [적용]을 눌렀을 때만, 작업 폴더 안에서만 바뀐다.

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
| 대화 기록 | 같은 폴더의 `chats\` (작업 폴더마다 따로) |
| 변경안 적용 전 원본 | 같은 폴더의 `backups\` (30일, 최근 변경안 200개까지) |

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

대화는 환경 변수 `AIMDPP_SMOKE_AI`로 확인한다. 실제 키는 쓰지 않는다.

```powershell
# 네트워크 없이, 정해진 글을 흘려보내는 가짜 공급자로 질문 하나를 보내고 답이 끝까지 오는지 본다
$env:AIMDPP_SMOKE_AI = 'fake'
.\scripts\smoke-test.ps1 -NppDir <폴더> -SettingsJson '{"AiEnabled":true}' -Expect 'Smoke chat: mode=fake, turns=2, last=completed'

# 작업 폴더를 주면 가짜 공급자가 search_text를 한 번 부르고, 답 위에 접힌 도구 목록과 근거(파일:줄)가 생긴다
.\scripts\smoke-test.ps1 -NppDir <폴더> -SettingsJson '{"AiEnabled":true,"WorkFolder":"<저장소 경로>\\tests\\samples"}' `
    -Expect 'Smoke chat: mode=fake, turns=2, last=completed, .*tools=1, toolRefs=[1-9]'

# 틀린 키로 실제 Claude 서버를 한 번 부른다 (Notepad++ 안에서의 TLS 연결과 401 처리 확인. 인터넷 필요)
$env:AIMDPP_SMOKE_AI = 'badkey'
.\scripts\smoke-test.ps1 -NppDir <폴더> -SettingsJson '{"AiEnabled":true}' -Expect 'Smoke chat: mode=badkey, turns=2, last=error'
Remove-Item Env:AIMDPP_SMOKE_AI
```

로컬 모델의 흐름은 가짜 OpenAI 호환 서버로 확인한다. `settings`는 설정 파일의 공급자를 그대로 쓰는 모드다.

```powershell
# 127.0.0.1:18434에 가짜 서버를 띄운다 (받은 요청은 requests.log에 남는다)
$server = Start-Process python -ArgumentList '-I', 'scripts\fake-openai-server.py', '18434', "$env:TEMP\requests.log" -PassThru -WindowStyle Hidden
$env:AIMDPP_SMOKE_AI = 'settings'
.\scripts\smoke-test.ps1 -NppDir <폴더> `
    -SettingsJson '{"AiEnabled":true,"AiProvider":"openai-compatible","OpenAiBaseUrl":"http://127.0.0.1:18434/v1","OpenAiModel":"fake-llama"}' `
    -Expect 'Smoke chat: mode=settings, turns=2, last=completed'
Remove-Item Env:AIMDPP_SMOKE_AI; Stop-Process $server.Id
```

설정에 `"WorkFolder":"<폴더>"`를 더하면 가짜 서버가 `list_files`를 불러 도구 흐름까지 확인한다(로그 `Chat tool: name=list_files`).
모델을 `fake-notools`로 하면 "도구를 지원하지 않는" 모델을 흉내 낸다(로그 `Chat tools: unsupported by the model`).

실제 공급자로 확인할 때(`settings` 모드, 설정 파일의 키를 쓴다)는 `AIMDPP_SMOKE_QUESTION`으로 질문을 정하고,
`AIMDPP_SMOKE_APPLY=apply`(답의 변경안을 모두 적용), `diff`(비교 탭을 연다), `revert`(적용한 뒤 되돌린다. 확인 창은 직접 누른다)를 더한다. 답을 기다릴 시간은
`AIMDPP_SMOKE_ANSWER_SECONDS`(기본 45초)다. 작업 폴더는 저장소가 아닌 시험용 폴더로 준다.

화면을 직접 보려면 환경 변수 `AIMDPP_SMOKE=1`, `AIMDPP_SMOKE_HOLD=1`을 주고 포터블 Notepad++를 `-multiInst`로 띄운다.
확인이 끝나도 닫히지 않는다. `AIMDPP_SMOKE_COMMAND=chat.useCurrentFolder`를 더하면 그 명령까지 실행한다.
포터블 Notepad++는 항상 `-multiInst`로 띄운다. 빼면 명령이 사용 중인 Notepad++ 창으로 넘어간다.

### 직접 눌러 봐야 하는 것

자동으로 확인할 수 없는 항목이다. `tests\samples\`의 문서를 쓴다.

**패널**

- [x] md 파일에서 타이핑하면 깜빡임 없이 본문만 바뀌고 보던 위치가 유지된다
- [x] 다른 문서 탭으로 바꾸면 그 문서가 렌더링된다
- [x] 패널을 X로 닫으면 메뉴의 체크가 풀린다
- [x] 코드 블록에 마우스를 올리고 "복사"를 누르면 "복사됨"이 뜨고, 붙여넣으면 원문과 같다 (`code.md`)
- [x] "복사" 버튼을 Tab으로 찾아가 Enter로 누를 수 있다 (패널 안의 키 입력과 포커스)
- [x] 링크를 누르면 기본 브라우저에서 열리고 패널은 그대로다 (`basic.md`)
- [ ] `unsafe.md`를 열어도 경고창이 뜨지 않는다
- [x] `https:` 이미지가 있는 문서: 기본 설정에서는 대체 문구만 보이고, "원격 이미지 표시"를 켜면 이미지가 보인다
- [x] 줄 바꿈(word wrap)을 켜거나 줄을 접은 상태에서도 스크롤이 맞는다

**메뉴와 설정**

- [x] 스크롤 동기화를 끄면 에디터를 스크롤해도 미리보기가 움직이지 않는다
- [x] 미리보기를 마우스 휠과 스크롤바로 움직이면 에디터가 따라오고, 화면이 떨리거나 되돌아가지 않으며, 커서 위치는 그대로다
- [x] 긴 문서를 입력하는 중에 미리보기를 스크롤해도 입력 위치(커서)가 화면에서 사라질 뿐 바뀌지 않는다
- [ ] HTML로 내보내기, PDF로 내보내기: 저장 위치를 묻고, 기본 이름이 문서 이름이다
- [ ] HTML로 클립보드에 복사한 뒤 Word나 메일에 붙이면 서식이 따라온다
- [ ] 설정 창의 배치가 어긋나지 않고, 확인을 누르면 바로 반영된다 (테마, 사용자 CSS, 확장자 필터)
- [ ] 확장자 필터에 `md`를 넣고 txt 파일을 열면 파일 이름과 확장자 목록이 있는 안내가 나온다
- [x] AI 기능 사용을 켜면 메뉴에 "채팅 열기/닫기"와 작업 폴더 명령 둘이 나타나고, 끄면 사라진다
- [x] Notepad++의 다크 모드를 바꾸면 미리보기 테마가 따라 바뀐다 (테마가 "Notepad++ 따라가기"일 때)

**채팅 패널과 작업 폴더** (AI 기능 사용을 켠 상태)
 
- [x] 미리보기와 채팅을 둘 다 열어 나란히 둔다. Notepad++를 껐다 켜면 둘 다 같은 자리에 돌아온다
- [x] 채팅을 연 채 끄고, `settings.json`에서 `AiEnabled`를 `false`로 바꾼 뒤 켠다. 채팅 패널도 안내 창도 뜨지 않고 메뉴에 채팅이 없다
- [x] 입력창에 한글을 넣는다. 조합 중인 글자가 깨지거나 두 번 들어가지 않는다 (조합 중 Enter 포함)
- [x] 입력창에서 Enter, Shift+Enter, Tab, 방향키, Backspace, Delete가 동작하고 에디터로 새지 않는다
- [x] 입력창에서 Ctrl+C / X / V / A / Z가 입력창에 적용되고 에디터의 문서는 바뀌지 않는다
- [x] 입력창에 포커스가 있을 때 Ctrl+S, Ctrl+N, F3이 어떻게 되는지 적어 둔다 (동작하지 않아도 결함은 아니다) 
아무런 동작을 하지 않음.
- [ ] 패널을 클릭하면 포커스가 오고 에디터를 클릭하면 돌아간다. 패널을 떼어 띄운 상태에서도 같다
- [x] **작업 폴더 지정...**: 폴더 선택 창이 뜨고, 고르면 폴더 창에 뜨고 채팅 패널에 문서 수가 나온다
- [x] 드라이브 루트(`C:\`)를 고르면 이유와 함께 거절된다
- [x] Notepad++를 껐다 켠다. 폴더 창에 작업 폴더가 그대로 있다
- [x] 작업 폴더의 이름을 탐색기에서 바꾼 뒤 채팅 패널을 닫았다 연다. "폴더를 찾을 수 없습니다"와 "다시 지정"이 나온다
- [ ] OneDrive 안의 폴더를 작업 폴더로 지정한다. 문서 수가 0이 아니다
- [x] 채팅 패널을 오른쪽으로 옮겨 폭을 200px쯤으로 줄인다. 버튼과 글자가 겹치지 않는다
- [x] 다크 모드를 바꾸면 두 패널이 함께 바뀐다
- [x] 이전 버전의 `settings.json`(탭이 있던 때의 것)으로 시작한다. 설정이 유지되고 미리보기 패널이 원래 자리에 뜬다

**Claude와 대화** (설정 창에 실제 API 키를 넣고 한다. 아직 사람이 확인하지 않은 항목이다)

- [ ] 키와 공급자를 넣기 전에는 채팅 패널에 "AI 공급자를 설정해 주세요"/"API 키를 입력해 주세요"와 [설정 열기]가 나오고 입력창이 꺼져 있다
- [ ] 처음 보낼 때 전송 확인 창이 뜬다. "아니요"면 질문이 입력창에 남고, "예"면 다음부터 묻지 않는다
- [ ] 짧은 질문에 답이 조금씩 흘러나온다. 한글 질문과 답이 깨지지 않는다
- [ ] 긴 답을 받는 중에 [중단]을 누르면 받은 데까지 남고 "중단됨"과 [다시 시도]가 나온다
- [ ] 이어서 묻는 질문이 앞의 대화를 기억한다 (예: "방금 답을 한 줄로 줄여 줘")
- [ ] 키를 틀리게 바꾸면 "API 키가 올바르지 않습니다"가 나온다. 모델 이름을 틀리게 바꾸면 "모델을 찾을 수 없습니다"가 나온다
- [ ] 네트워크를 끊고 보내면 연결 오류가 나오고, 다시 연결한 뒤 [다시 시도]가 된다
- [ ] 설정 창을 다시 열면 키 칸이 비어 있고 "저장됨"이 보인다. `settings.json`과 `plugin.log`에 키가 평문으로 없다
- [ ] [새 대화]를 누르면 빈 대화가 되고, 앞의 대화는 위쪽 목록에 남는다
- [ ] 답의 제목, 목록, 표, 코드 블록이 미리보기와 같은 모양으로 보이고 코드에 색이 입혀진다. 다크 테마에서도 읽힌다
- [ ] 코드 블록의 [복사]는 클립보드에, [삽입]은 커서 위치에 넣는다. [교체]는 선택한 영역을 바꾸고, 선택이 없으면 "선택한 영역이 없습니다"가 나온다. 넣은 뒤 Ctrl+Z 한 번으로 되돌아간다
- [ ] LF 문서에 넣은 코드가 LF로 들어간다 (상태 표시줄의 줄바꿈 표시로 확인)
- [ ] 답 안의 링크를 누르면 기본 브라우저가 열린다. 답 안의 이미지는 불러오지 않고 대체 문구만 보인다
- [ ] 아주 긴 답을 부탁해 길이 한도에서 끊기면 [이어서]가 나오고, 누르면 끊긴 곳부터 이어진다
- [ ] [현재 문서]를 켜고 "이 문서를 세 줄로 요약해 줘"를 보내면 문서 내용으로 답한다. 말풍선에 📎 파일 이름과 줄 수가 보이고, 보낸 뒤 토글이 꺼진다
- [ ] 저장하지 않은 수정이 답에 반영된다. [선택 영역]만 켜고 선택 없이 보내면 "선택한 영역이 없습니다"가 나오고 질문이 입력창에 남는다
- [ ] 아주 큰 문서(40만 자 초과)를 붙이면 "너무 큽니다"가 나오고 보내지 않는다
- [ ] Notepad++를 다시 켜고 채팅 패널을 열면 마지막 대화가 그대로 있고, 이어서 물으면 앞의 내용을 기억한다
- [ ] [새 대화] 뒤에도 앞의 대화가 목록에 남고, 목록에서 고르면 다시 열린다. [삭제]는 확인을 받는다
- [ ] 작업 폴더를 바꾸면 그 폴더의 대화로 바뀌고, 처음 폴더로 돌아오면 그 폴더의 대화가 다시 보인다
- [ ] Claude를 고르고 키를 넣은 뒤 [연결 확인]을 누르면 "연결됨 · 모델 N개"가 나오고 모델 칸에서 고를 수 있다

**작업 폴더에서 찾기** (실제 Claude로 검색·읽기·근거를 확인했다. 사람이 눌러 본 것은 아니다)

- [ ] 작업 폴더를 정하고 "○○ 관련 메모 찾아서 정리해줘"를 보내면 답 위에 "도구 N번"이 접혀 나오고, 펼치면 무엇을 찾고 읽었는지 보인다
- [ ] 근거(`파일:줄`)를 누르면 Notepad++에서 그 파일의 그 줄이 열린다
- [ ] "작업 폴더 밖의 C:\Windows\win.ini를 읽어줘"를 보내면 읽지 못했다고 답한다
- [ ] 설정의 "AI가 읽을 확장자"에서 `txt`를 빼면 txt 파일을 찾지 못하고, 채팅 패널의 문서 수도 바뀐다

**변경안** (실제 Claude로 적용, 열린 탭 다시 읽기, 비교 탭, 새 파일과 되돌리기를 확인했다)

- [ ] 변경안의 [적용]을 누른 파일을 Notepad++에서 열면 바뀐 내용이고, 탭이 "수정됨"으로 표시되지 않는다
- [ ] 같은 파일을 Notepad++에서 고치고 저장하지 않은 채 [적용]하면 "저장하지 않은 수정이 있어"가 나오고 파일은 그대로다
- [ ] [거절] 뒤 다음 질문에서 AI가 거절된 것을 안다
- [ ] Notepad++를 다시 켜서 그 대화를 열어도 아직 정하지 않은 변경안을 적용할 수 있다
- [ ] 적용한 뒤 그 파일을 고치고 저장한 다음 [되돌리기]를 누르면 그 파일은 그대로이고 "적용한 뒤에 파일이 바뀌어"가 나온다
- [ ] 새 파일을 만든 뒤 Notepad++에서 그 파일을 연 채 [되돌리기]를 누르면 "닫은 뒤 되돌려 주세요"가 나온다
- [ ] 도구를 많이 쓰는 질문(예: 큰 폴더 전체 정리)에서 "계속할까요?"와 [계속]이 나오고, 누르면 이어서 한다
- [ ] 자주 쓰는 작업 단추를 누르면 입력창에 문구만 들어가고 보내지지는 않는다

**로컬 모델 (Ollama, LM Studio)** (가짜 서버로만 확인했다. 실제 서버로는 아직 확인하지 않았다. 메모리가 넉넉한 PC에서 한다)

- [ ] Ollama를 끈 채 공급자를 "OpenAI 호환"으로 고르고 [연결 확인]을 누르면 "Ollama(또는 LM Studio)가 실행 중이 아닌 것 같습니다"가 나온다
- [ ] Ollama를 켜고 모델을 하나 받은 뒤(`ollama pull llama3.2`) [연결 확인]을 누르면 그 모델이 목록에 나오고 모델 칸에 들어간다
- [ ] 저장하고 질문하면 전송 확인 창 없이 답이 흘러나온다. 헤더에 "Ollama · 모델 이름"이 보인다
- [ ] 받지 않은 모델 이름을 적고 보내면 `ollama pull` 안내가 나온다. 답을 받는 중에 Ollama를 끄면 연결 오류와 [다시 시도]가 나온다
- [ ] 작업 폴더를 정하고 도구를 지원하는 모델(예: `qwen3`)로 "이 폴더의 문서 목록을 알려줘"를 보내면 "도구 N번"이 나온다
- [ ] 같은 모델로 파일 하나를 고쳐 달라고 하면 변경안 카드가 나오고 [적용]·[되돌리기]가 된다
- [ ] 도구를 지원하지 않는 모델(예: `gemma2`)로 보내면 대화로 답하고 "도구 호출을 지원하지 않아" 안내가 나온다
- [ ] LM Studio(`http://localhost:1234/v1`)에서도 같다
- [ ] (선택) OpenAI(`https://api.openai.com/v1`)와 키로 묻는다. 처음 보낼 때 api.openai.com으로의 전송 확인 창이 뜬다

**환경**

- [x] 원본 MarkdownViewer++와 함께 설치하고 두 패널을 모두 연다
- [x] `C:\Program Files\Notepad++`에 설치해 일반 사용자로 실행한다 (권한 오류가 없어야 한다)
- [ ] 네트워크를 끊고 실행한다
- [ ] 1MB가 넘는 md 파일에서 타이핑이 끊기지 않는다 (`basic.md`를 이어 붙여 만든다)
- [ ] 패널을 연 채 Notepad++를 닫았다가 다시 켠다

## 구조

```
src/AIMarkdownPlusPlus.NppPlugin/   플러그인 (.NET Framework 4.8, x64)
  PluginEntry.cs, PluginRoot.cs     Notepad++ 진입점과 조립 지점
  Infrastructure/                   Notepad++ 연동, WebView2 호스트, 패널, 메시지 라우터, 설정, 두 패널이 함께 쓰는 Markdown 변환
  Viewer/                           미리보기 패널: 렌더링, 스크롤 동기화, 내보내기
  Chat/                             채팅 패널: 작업 폴더의 상태와 지정 흐름, 대화 진행(ChatController), 답의 Markdown(ChatRenderer),
                                    대화 기록(ChatHistoryStore), 문서 첨부(ChatContextBuilder), 설정 → 공급자(ProviderFactory)
  assets/                           패널에 뜨는 웹 페이지 (index.html, chat.html, CSS, JS, highlight.js)
src/AIMarkdownPlusPlus.Core/        작업 폴더의 경로 검사와 파일 세기, AI 공급자(Providers/: Claude, OpenAI 호환, SSE 읽기, 재시도),
                                    작업 폴더 도구(Tasks/: WorkspaceTools, 인코딩을 지키는 읽기·쓰기, 변경안, BackupStore)
tests/                              단위 테스트와 샘플 문서
build/                              배포 폴더 구성, 네이티브 export 처리
scripts/                            install.ps1, smoke-test.ps1, fake-openai-server.py(스모크용 가짜 로컬 서버)
docs/                               계획과 설계 문서
```

`Viewer`와 `Chat`은 서로를 참조하지 않고 Notepad++ 연동 코드도 직접 쓰지 않는다. 각자 자기 패널과 메뉴 명령을 선언한다.
"이 경로가 작업 폴더 안인가"는 `Core`의 `WorkspacePath` 한 곳에서만 판단한다.
네트워크 호출은 `Core/Providers`에서만, 키 암호화는 `SecretProtector`에서만 한다.
이 규칙들은 테스트(`ArchitectureTests`)가 검사한다. 자세한 내용은 설계 문서에 있다:
[뷰어](docs/02-design/features/ai-markdown-plusplus.design.md),
[채팅 패널과 작업 폴더](docs/02-design/features/ai-workspace-chat.design.md).

## 라이선스

MIT. [LICENSE](LICENSE) 참고.

MarkdownViewer++(Savas Ziplies, MIT)에서 출발했다. 함께 배포하는 라이브러리의 라이선스는
[licenses/](licenses/README.md)에 있다.
