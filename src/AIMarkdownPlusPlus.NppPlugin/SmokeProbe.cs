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

        // 맨 위에 걸친 블록의 줄 번호와 그 다음 블록의 줄 번호를 구한다. 페이지의 모듈 변수에 기대지 않는다.
        private const string Script = @"(function () {
  var scroller = document.getElementById('tab-viewer');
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
    viewerHidden: scroller.hidden,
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
        private IUiTimer _timer;
        private string _renderProblem;

        public SmokeProbe(
            IUiDispatcher ui, IEditorGateway editor, IWebPage page, ViewerModule viewer,
            ISettingsStore settings, string outputDirectory)
        {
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
                bool viewerHidden = (bool)state["viewerHidden"];

                Logger.Info("Smoke probe: theme=" + (string)state["theme"] +
                            ", background=" + (string)state["background"] +
                            ", letterSpacing=" + (string)state["letterSpacing"] +
                            ", syncScroll=" + sync +
                            ", editorLine=" + editorLine +
                            ", viewerLine=" + viewerLine +
                            ", nextLine=" + nextLine +
                            ", scrollTop=" + scrollTop +
                            ", viewerHidden=" + viewerHidden);

                // 채팅 탭을 보고 있으면 미리보기의 위치를 잴 수 없다. 그때는 스크롤 확인을 건너뛴다.
                string scrollProblem = viewerHidden
                    ? null
                    : ScrollProblem(sync, editorLine, viewerLine, nextLine, scrollTop);
                string exportProblem = await ExportAsync();
                ToggleAi();

                Finish(_renderProblem ?? scrollProblem ?? exportProblem);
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

        /// <summary>
        /// AI 설정을 뒤집었다가 되돌린다. "채팅 열기" 메뉴 항목이 빠지고 다시 들어가는 것이 로그에 남는다.
        /// </summary>
        private void ToggleAi()
        {
            _settings.Update(settings => settings.AiEnabled = !settings.AiEnabled);
            _settings.Update(settings => settings.AiEnabled = !settings.AiEnabled);
        }

        private static void Finish(string problem)
        {
            Logger.Info(problem == null ? "SMOKE PASS" : "SMOKE FAIL: " + problem);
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
