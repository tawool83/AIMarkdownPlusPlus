using System;
using System.IO;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.NppAdapters;
using AIMarkdownPlusPlus.Viewer;
using Kbg.NppPluginNET.PluginInfrastructure;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus
{
    /// <summary>
    /// scripts/smoke-test.ps1이 쓰는 자동 확인. 환경 변수 AIMDPP_SMOKE=1일 때만 만들어진다.
    ///
    /// 순서: 첫 렌더링 보고를 받는다 → 에디터를 문서 중간으로 스크롤한다 →
    /// 웹 페이지의 상태(테마, 사용자 CSS, 뷰어의 스크롤 위치)를 읽어 로그에 남긴다 →
    /// 설정 폴더에 smoke-export.html과 smoke-export.pdf를 내보낸다 → Notepad++를 닫는다.
    /// 결과는 로그의 "SMOKE PASS" 또는 "SMOKE FAIL: 이유" 한 줄이다.
    /// </summary>
    internal sealed class SmokeProbe
    {
        private const int SettleMs = 1500;
        private const int ScrollSettleMs = 700;
        private const int TargetLine = 120;
        private const int ChatTimeoutMs = 15000;
        private const int AnswerTimeoutMs = 45000;

        /// <summary>
        /// 채팅에 질문을 보내 볼지와 그 방식. ProviderFactory가 같은 변수를 읽는다.
        /// "fake"면 답이 끝까지 와야 하고, "badkey"면 인증 오류로 끝나야 한다.
        /// </summary>
        private const string AiVariable = "AIMDPP_SMOKE_AI";

        /// <summary>이 환경 변수가 1이면 확인을 마친 뒤 Notepad++를 닫지 않는다. 화면을 직접 볼 때 쓴다.</summary>
        private const string HoldVariable = "AIMDPP_SMOKE_HOLD";

        /// <summary>채팅 패널 확인 뒤에 실행할 명령. "chat.useCurrentFolder"처럼 쓴다.</summary>
        private const string CommandVariable = "AIMDPP_SMOKE_COMMAND";

        // 사람이 실제 공급자로 확인할 때만 쓴다. 자동 스모크 테스트는 주지 않는다. Design Ref: workspace-chat §15.6
        // QUESTION: 보낼 질문(없으면 "ping"과 현재 문서). APPLY=apply|diff|revert: 답의 변경안을 모두 적용하거나 비교 탭을 열거나,
        // 적용한 뒤 되돌린다(revert는 확인 창이 뜬다. 사람이나 스크립트가 눌러야 한다).
        // ANSWER_SECONDS: 답을 기다릴 시간.
        private const string QuestionVariable = "AIMDPP_SMOKE_QUESTION";
        private const string ApplyVariable = "AIMDPP_SMOKE_APPLY";
        private const string AnswerSecondsVariable = "AIMDPP_SMOKE_ANSWER_SECONDS";

        // 맨 위에 걸친 블록의 줄 번호와 그 다음 블록의 줄 번호를 구한다. 페이지의 모듈 변수에 기대지 않는다.
        private const string Script = @"(function () {
  var scroller = document.getElementById('viewer');
  var content = document.getElementById('content');
  var blocks = content.querySelectorAll('[data-line]');
  var origin = scroller.getBoundingClientRect().top;
  var line = -1, next = -1;
  for (var i = 0; i < blocks.length; i++) {
    var element = blocks[i].closest('.code-block') || blocks[i];
    if (element.getBoundingClientRect().top - origin > 1) break;
    line = Number(blocks[i].dataset.line);
    next = i + 1 < blocks.length ? Number(blocks[i + 1].dataset.line) : -1;
  }
  return {
    theme: document.documentElement.dataset.theme,
    background: getComputedStyle(document.body).backgroundColor,
    letterSpacing: getComputedStyle(content).letterSpacing,
    tabBar: document.getElementById('tab-bar') !== null,
    scrollTop: Math.round(scroller.scrollTop),
    line: line,
    next: next
  };
})()";

        public const string ExportBaseName = "smoke-export";

        private readonly IUiDispatcher _ui;
        private readonly IEditorGateway _editor;
        private readonly IWebPage _page;
        private readonly ViewerModule _viewer;
        private readonly ISettingsStore _settings;
        private readonly string _outputDirectory;
        private readonly Action<string, string> _runCommand;
        private readonly Action<string, bool> _ask;
        private readonly Func<string, int> _actOnProposals;
        private bool _asked;
        private bool _applied;
        private bool _reverted;
        private IUiTimer _timer;
        private string _renderProblem;
        private string _viewerProblem;
        private bool _waitingForChat;

        public SmokeProbe(
            IUiDispatcher ui, IEditorGateway editor, IWebPage page, ViewerModule viewer,
            ISettingsStore settings, string outputDirectory, Action<string, string> runCommand, Action<string, bool> ask,
            Func<string, int> actOnProposals = null)
        {
            _runCommand = runCommand;
            _ask = ask;
            _actOnProposals = actOnProposals;
            _ui = ui;
            _editor = editor;
            _page = page;
            _viewer = viewer;
            _settings = settings;
            _outputDirectory = outputDirectory;
        }

        /// <summary>웹이 본문을 그렸다. 첫 보고에서만 확인을 시작한다.</summary>
        public void OnViewerRendered(JObject payload)
        {
            if (_timer != null) return;

            int codeBlocks = (int?)payload["codeBlocks"] ?? 0;
            int highlighted = (int?)payload["highlighted"] ?? 0;

            Logger.Info("Viewer rendered: seq=" + (string)payload["seq"] +
                        ", blocks=" + (string)payload["blocks"] +
                        ", codeBlocks=" + codeBlocks +
                        ", highlighted=" + highlighted +
                        ", images=" + (string)payload["images"]);

            if (codeBlocks == 0 || highlighted == 0) _renderProblem = "no highlighted code block";

            // 이미지 로드 실패는 조금 뒤에 따로 보고되므로 잠깐 기다린다.
            _timer = _ui.CreateTimer();
            _timer.Start(SettleMs, ScrollEditor);
        }

        private void ScrollEditor()
        {
            Win32.SendMessage(CurrentScintilla(), (uint)SciMsg.SCI_SETFIRSTVISIBLELINE, new IntPtr(TargetLine), IntPtr.Zero);
            _timer.Start(ScrollSettleMs, Probe);
        }

        private async void Probe()
        {
            try
            {
                // 객체를 돌려주면 그 JSON 문자열이 온다.
                string json = await _page.EvaluateAsync(Script);
                if (json == null)
                {
                    Finish("the web view is not ready");
                    return;
                }
                JObject state = JObject.Parse(json);

                bool sync = _settings.Current.SyncScroll;
                int editorLine = _editor.GetFirstVisibleDocLine();
                int viewerLine = (int)state["line"];
                int nextLine = (int)state["next"];
                int scrollTop = (int)state["scrollTop"];
                bool tabBar = (bool)state["tabBar"];

                Logger.Info("Smoke probe: theme=" + (string)state["theme"] +
                            ", background=" + (string)state["background"] +
                            ", letterSpacing=" + (string)state["letterSpacing"] +
                            ", syncScroll=" + sync +
                            ", editorLine=" + editorLine +
                            ", viewerLine=" + viewerLine +
                            ", nextLine=" + nextLine +
                            ", scrollTop=" + scrollTop +
                            ", tabBar=" + tabBar);

                string tabProblem = tabBar ? "the viewer page still has a tab bar" : null;
                string scrollProblem = ScrollProblem(sync, editorLine, viewerLine, nextLine, scrollTop);
                if (scrollProblem == null) scrollProblem = await ViewerScrollProblemAsync(sync, editorLine);
                string exportProblem = await ExportAsync();
                ToggleAi();

                _viewerProblem = _renderProblem ?? tabProblem ?? scrollProblem ?? exportProblem;
                if (_viewerProblem != null || !_settings.Current.AiEnabled)
                {
                    Finish(_viewerProblem);
                    return;
                }

                // AI가 켜져 있으면 채팅 패널도 열어 본다. Design Ref: workspace-chat §8.3
                _waitingForChat = true;
                _timer.Start(ChatTimeoutMs, () =>
                {
                    if (!_waitingForChat) return;
                    _waitingForChat = false;
                    Finish("the chat panel did not render");
                });
                _runCommand("chat", "toggle");
            }
            catch (Exception ex)
            {
                Logger.Error("Smoke probe failed", ex);
                Finish("the probe threw an exception");
            }
        }

        /// <summary>
        /// 동기화가 켜져 있으면 뷰어 맨 위에 걸친 블록이 에디터 맨 위의 줄을 담고 있어야 한다.
        /// 꺼져 있으면 뷰어가 움직이지 않아야 한다.
        /// </summary>
        private static string ScrollProblem(bool sync, int editorLine, int viewerLine, int nextLine, int scrollTop)
        {
            if (!sync) return scrollTop == 0 ? null : "the viewer scrolled although scroll sync is off";

            if (editorLine < TargetLine / 2) return "the editor did not scroll";
            if (scrollTop == 0) return "the viewer did not scroll";

            bool contains = viewerLine <= editorLine && (nextLine < 0 || editorLine < nextLine);
            return contains ? null : "the viewer is not at the editor's line";
        }

        /// <summary>
        /// 반대 방향: 뷰어를 맨 위로 스크롤하면 에디터가 따라와야 하고, 그 뒤 뷰어가 다시 밀려나면 안 된다.
        /// 동기화가 꺼져 있으면 에디터가 움직이지 않아야 한다.
        /// </summary>
        private async Task<string> ViewerScrollProblemAsync(bool sync, int editorLineBefore)
        {
            await _page.EvaluateAsync("document.getElementById('viewer').scrollTop = 0");
            await Task.Delay(ScrollSettleMs);

            int editorLine = _editor.GetFirstVisibleDocLine();
            string scrollTop = await _page.EvaluateAsync("Math.round(document.getElementById('viewer').scrollTop)");
            Logger.Info("Smoke probe: viewer scrolled to top, editorLine=" + editorLine + ", scrollTop=" + scrollTop);

            if (!sync) return editorLine == editorLineBefore ? null : "the editor scrolled although scroll sync is off";

            if (editorLine > 2) return "the editor did not follow the viewer";
            return scrollTop == "0" ? null : "the viewer moved again after the editor followed it";
        }

        /// <summary>메뉴 명령과 같은 경로로 HTML과 PDF를 내보낸다. 저장 위치만 묻지 않고 정해 준다.</summary>
        private async Task<string> ExportAsync()
        {
            string html = Path.Combine(_outputDirectory, ExportBaseName + ".html");
            string pdf = Path.Combine(_outputDirectory, ExportBaseName + ".pdf");
            File.Delete(html);
            File.Delete(pdf);

            await _viewer.ExportHtmlAsync(html);
            await _viewer.ExportPdfAsync(pdf);

            long htmlBytes = File.Exists(html) ? new FileInfo(html).Length : 0;
            long pdfBytes = File.Exists(pdf) ? new FileInfo(pdf).Length : 0;
            Logger.Info("Smoke export: html=" + htmlBytes + " bytes, pdf=" + pdfBytes + " bytes");

            if (htmlBytes == 0) return "the HTML export wrote nothing";
            if (pdfBytes == 0) return "the PDF export wrote nothing";
            return null;
        }

        /// <summary>채팅 패널이 작업 폴더나 대화의 상태를 그렸다.</summary>
        public void OnChatRendered(JObject payload)
        {
            if (!_waitingForChat) return;

            // 파일을 세는 중이면 끝난 뒤의 보고를 기다린다.
            if ((bool?)payload["scanning"] == true) return;

            string mode = Environment.GetEnvironmentVariable(AiVariable);
            if (string.IsNullOrEmpty(mode))
            {
                _waitingForChat = false;
                _timer.Stop();
                RunExtraCommand();
                Finish(null);
                return;
            }

            // 질문을 하나 보내고 답이 끝날 때까지의 보고를 기다린다. Design Ref: workspace-chat §14.14
            if (!_asked)
            {
                // 대화 상태(chat.state)가 화면에 반영된 뒤에 보낸다.
                if (payload["ready"] == null || payload["ready"].Type == JTokenType.Null) return;

                _asked = true;
                int seconds;
                int answerTimeout = int.TryParse(Environment.GetEnvironmentVariable(AnswerSecondsVariable), out seconds) && seconds > 0
                    ? seconds * 1000
                    : AnswerTimeoutMs;
                _timer.Start(answerTimeout, () =>
                {
                    if (!_waitingForChat) return;
                    _waitingForChat = false;
                    Finish("the chat did not finish answering");
                });
                string question = Environment.GetEnvironmentVariable(QuestionVariable);
                if (string.IsNullOrWhiteSpace(question)) _ask("ping", true);   // 현재 문서(smoke.md)를 붙인다
                else _ask(question, false);
                return;
            }

            int turns = (int?)payload["turns"] ?? 0;
            string last = (string)payload["lastState"];
            if ((bool?)payload["busy"] == true || turns < 2 || last == null || last == "streaming") return;

            // 변경안을 적용해 볼 때는 한 번 누르고, 다시 그린 뒤의 보고를 기다린다.
            string action = Environment.GetEnvironmentVariable(ApplyVariable);
            if ((action == "apply" || action == "diff" || action == "revert") && !_applied && _actOnProposals != null &&
                ((int?)payload["proposalFiles"] ?? 0) > 0)
            {
                _applied = true;
                string first = action == "diff" ? "diff" : "apply";
                // 웹 메시지 처리 안에서 Notepad++를 건드리지 않도록 버튼처럼 UI 큐에 넣는다(ChatModule과 같다).
                _ui.Post(() => Logger.Info("Smoke chat: proposal action=" + first + ", proposals=" + _actOnProposals(first)));
                if (action != "diff") return;   // 적용은 다시 그린 뒤의 보고를 기다린다
            }
            if (action == "revert" && _applied && !_reverted && ((int?)payload["appliedFiles"] ?? 0) > 0)
            {
                _reverted = true;
                Logger.Info("Smoke chat: requesting revert");
                _ui.Post(() => Logger.Info("Smoke chat: proposal action=revert, proposals=" + _actOnProposals("revert")));
                return;
            }

            _waitingForChat = false;
            _timer.Stop();
            Logger.Info("Smoke chat: mode=" + mode + ", turns=" + turns + ", last=" + last +
                        ", answerChars=" + (string)payload["lastChars"] +
                        ", codeBlocks=" + (string)payload["lastCodeBlocks"] +
                        ", highlighted=" + (string)payload["lastHighlighted"] +
                        ", scripts=" + (string)payload["lastScripts"] +
                        ", conversations=" + (string)payload["conversations"] +
                        ", attachments=" + (string)payload["attachments"] +
                        ", tools=" + (string)payload["tools"] + ", toolRefs=" + (string)payload["toolRefs"] +
                        ", proposalFiles=" + (string)payload["proposalFiles"] + ", appliedFiles=" + (string)payload["appliedFiles"] +
                        ", quickTasks=" + (string)payload["quickTasks"]);

            string expected = mode == "badkey" ? "error" : "completed";
            Finish(last == expected ? null : "the chat ended as '" + last + "', expected '" + expected + "'");
        }

        /// <summary>
        /// 환경 변수로 받은 명령("모듈.명령")을 한 번 실행한다. 사람이 화면을 보며 확인할 때만 쓴다
        /// (예: chat.useCurrentFolder로 폴더 창 연동을 본다). 자동 스모크 테스트는 이 변수를 주지 않는다.
        /// </summary>
        private void RunExtraCommand()
        {
            string command = Environment.GetEnvironmentVariable(CommandVariable);
            int dot = string.IsNullOrEmpty(command) ? -1 : command.IndexOf('.');
            if (dot <= 0) return;

            Logger.Info("Smoke command: " + command);
            _runCommand(command.Substring(0, dot), command.Substring(dot + 1));
        }

        /// <summary>
        /// AI 설정을 뒤집었다가 되돌린다. AI 모듈의 메뉴 항목이 빠지고 다시 들어가는 것이 로그에 남는다.
        /// </summary>
        private void ToggleAi()
        {
            _settings.Update(settings => settings.AiEnabled = !settings.AiEnabled);
            _settings.Update(settings => settings.AiEnabled = !settings.AiEnabled);
        }

        private static void Finish(string problem)
        {
            Logger.Info(problem == null ? "SMOKE PASS" : "SMOKE FAIL: " + problem);
            if (Environment.GetEnvironmentVariable(HoldVariable) == "1") return;
            NppSession.RequestClose();
        }

        private static IntPtr CurrentScintilla()
        {
            int which;
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETCURRENTSCINTILLA, 0, out which);
            return which == 0 ? NppSession.Data._scintillaMainHandle : NppSession.Data._scintillaSecondHandle;
        }
    }
}
