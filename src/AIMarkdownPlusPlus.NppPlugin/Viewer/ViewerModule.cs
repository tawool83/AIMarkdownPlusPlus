using System;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Markdown;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using AIMarkdownPlusPlus.Viewer.Export;
using Newtonsoft.Json.Linq;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Viewer
{
    /// <summary>
    /// Markdown 미리보기 모듈. Design Ref: §2.2, §4.3, §5.3
    ///
    /// Notepad++ 알림을 받아 렌더링을 예약하고 결과를 웹으로 보낸다.
    /// 코드 복사와 링크 열기 요청을 처리한다.
    /// 에디터가 스크롤되면 뷰어를 같은 줄로 옮긴다. 내보내기는 Export/ViewerExports가 맡는다.
    /// </summary>
    public sealed class ViewerModule : IFeatureModule
    {
        private const int DebounceMs = 150;
        private const int LargeDocumentDebounceMs = 500;
        private const long LargeDocumentBytes = 1024 * 1024;

        private readonly MarkdownRenderer _renderer = new MarkdownRenderer();
        private readonly Action<Action> _runBackground;
        private ModuleContext _context;
        private RenderScheduler _scheduler;
        private ViewerExports _exports;
        private bool _panelVisible;
        private string _lastDocKey;
        private string _lastHtml;
        private string _lastNotice;

        // 화면의 본문이 현재 문서의 것이 아닌 동안(문서 전환 직후, 안내 화면)에는 스크롤을 보내지 않는다.
        private bool _scrollSuspended = true;
        private int _lastScrollLine = -1;

        public ViewerModule()
            : this(null)
        {
        }

        /// <param name="runBackground">변환을 돌릴 실행기. 테스트에서 바꿔 끼운다.</param>
        internal ViewerModule(Action<Action> runBackground)
        {
            _runBackground = runBackground;
        }

        public string Name => "viewer";

        /// <summary>웹이 본문 교체를 마쳤다. 진단과 smoke test에 쓴다.</summary>
        public event Action<JObject> Rendered;

        public void Initialize(ModuleContext context)
        {
            _context = context;
            _scheduler = new RenderScheduler(
                context.Ui.CreateTimer(), context.Ui, Capture, _renderer.Render, Deliver, _runBackground);

            // 안내 화면이 아니라 현재 문서의 본문이 그려져 있을 때만 내보낸다.
            _exports = new ViewerExports(context, () => _panelVisible && context.Web.IsReady && !_scrollSuspended);

            context.Web.On("viewer.copyCode", OnCopyCode);
            context.Web.On("viewer.openLink", OnOpenLink);
            context.Web.On("viewer.rendered", OnRendered);
            context.Web.On("viewer.scrolled", OnViewerScrolled);
            context.Web.On("viewer.imageFailed", OnImageFailed);

            context.Menu.SetChecked(ViewerManifest.SyncScroll, context.Settings.Current.SyncScroll);
        }

        public void Execute(string commandKey)
        {
            switch (commandKey)
            {
                case ViewerManifest.SyncScroll:
                    _context.Settings.Update(settings => settings.SyncScroll = !settings.SyncScroll);
                    break;
                case ViewerManifest.ExportHtml:
                    RunExport(commandKey, ExportHtmlAsync());
                    break;
                case ViewerManifest.ExportPdf:
                    RunExport(commandKey, ExportPdfAsync());
                    break;
                case ViewerManifest.CopyHtml:
                    RunExport(commandKey, CopyHtmlAsync());
                    break;
                default:
                    Logger.Warn("Viewer: unknown command " + commandKey);
                    break;
            }
        }

        /// <summary>
        /// 내보내기는 비동기로 돈다. 결과와 실패는 ViewerExports가 사용자에게 알리므로 여기서는
        /// 놓친 예외만 로그에 남긴다.
        /// </summary>
        private static void RunExport(string name, Task task)
        {
            task.ContinueWith(
                finished => Logger.Error("Export task failed: " + name, finished.Exception),
                TaskContinuationOptions.OnlyOnFaulted);
        }

        public void OnNotification(NppNotification notification)
        {
            if (!_panelVisible) return;

            switch (notification.Kind)
            {
                case NppNotificationKind.TextChanged:
                    // Plan SC-01: 타이핑 중에는 모아서 한 번만 렌더링한다. 큰 문서는 더 길게 기다린다.
                    bool large = _context.Editor.GetTextLength() > LargeDocumentBytes;
                    _scheduler.Request(large ? LargeDocumentDebounceMs : DebounceMs);
                    break;

                case NppNotificationKind.VerticalScroll:
                    PostScroll(false);
                    break;

                case NppNotificationKind.BufferActivated:
                    // 새 문서의 본문이 그려질 때까지는 이전 문서의 본문이 화면에 있다.
                    _scrollSuspended = true;
                    RenderNow(true);
                    break;

                case NppNotificationKind.FileSaved:
                case NppNotificationKind.FileRenamed:
                    // 문서가 바뀌었거나 이름(확장자, 폴더)이 바뀌었다. 필터와 이미지 기준 폴더가 달라질 수 있다.
                    RenderNow(true);
                    break;
            }
        }

        public void OnPanelVisibilityChanged(bool visible)
        {
            _panelVisible = visible;
            if (visible)
            {
                // 웹이 아직 준비되지 않았으면 OnWebReady에서 렌더링한다. 여기서도 하면 두 번 그리게 된다.
                if (!_context.Web.IsReady) return;

                RenderNow(true);
                // 패널이 닫혀 있는 동안 에디터가 스크롤됐을 수 있다.
                PostScroll(true);
            }
            else
            {
                _scheduler.Cancel();
            }
        }

        public void OnWebReady()
        {
            // 새로 로드된 페이지는 이전 본문도 사용자 CSS도 모른다.
            PostConfig(_context.Settings.Current);
            if (_panelVisible) RenderNow(true);
        }

        public void OnSettingsChanged(PluginSettings settings)
        {
            // 확장자 필터가 바뀌었을 수 있다. 본문은 같은 문서면 보던 위치를 지키므로,
            // 스크롤 동기화가 방금 켜진 경우를 위해 현재 위치를 따로 보낸다.
            _context.Menu.SetChecked(ViewerManifest.SyncScroll, settings.SyncScroll);
            if (_context.Web.IsReady) PostConfig(settings);
            if (!_panelVisible) return;

            RenderNow(true);
            PostScroll(true);
        }

        public void Shutdown()
        {
            if (_scheduler != null) _scheduler.Dispose();
        }

        /// <summary>사용자 CSS는 미리보기에만 적용한다. Design Ref: workspace-chat §4.3</summary>
        private void PostConfig(PluginSettings settings)
        {
            _context.Web.Post("viewer.config", new { customCss = settings.CustomCss });
        }

        // ── 내보내기 (메뉴 명령) ─────────────────────────────────────────────
        // 결과와 실패는 ViewerExports가 사용자에게 알린다. path가 null이면 저장 위치를 묻는다.

        public Task ExportHtmlAsync(string path = null)
        {
            return _exports.ExportHtmlAsync(path);
        }

        public Task ExportPdfAsync(string path = null)
        {
            return _exports.ExportPdfAsync(path);
        }

        public Task CopyHtmlAsync()
        {
            return _exports.CopyHtmlAsync();
        }

        // ── 렌더링 ───────────────────────────────────────────────────────────

        /// <param name="force">내용이 직전과 같아도 다시 보낸다.</param>
        private void RenderNow(bool force)
        {
            if (force)
            {
                _lastHtml = null;
                _lastNotice = null;
            }
            _scheduler.Request(1);
        }

        /// <summary>UI 스레드에서 현재 문서를 읽는다. 렌더링 대상이 아니면 안내를 보내고 null을 돌려준다.</summary>
        private RenderJob Capture()
        {
            if (!_panelVisible || !_context.Web.IsReady) return null;

            DocumentInfo document = _context.Host.GetCurrentDocument();
            PluginSettings settings = _context.Settings.Current;

            if (!ExtensionFilter.Includes(document, settings.FileExtensions, settings.IncludeNewFiles))
            {
                PostNotice("filtered", FilteredNotice(document, settings));
                return null;
            }

            return new RenderJob(document, _context.Editor.GetText());
        }

        /// <summary>Design Ref: §5.4 안내 화면 — 현재 파일 이름과 설정된 확장자를 보여준다.</summary>
        internal static string FilteredNotice(DocumentInfo document, PluginSettings settings)
        {
            if (document.IsUntitled)
            {
                return UiText.T("저장하지 않은 새 문서(", "The unsaved new document (") + document.FileName + UiText.T(")는 미리보기 대상이 아닙니다. ", ") is not previewed. ") +
                       UiText.T("설정에서 \"저장 전 새 문서도 미리보기\"를 켜면 표시됩니다.", "Turn on \"Preview new unsaved documents\" in the settings to show it.");
            }

            var extensions = new System.Collections.Generic.List<string>(ExtensionFilter.Parse(settings.FileExtensions));
            extensions.Sort(StringComparer.Ordinal);
            return document.FileName + UiText.T(" 파일은 미리보기 대상이 아닙니다. ", " is not previewed. ") +
                   UiText.T("설정의 미리보기할 확장자: ", "Extensions to preview in the settings: ") + string.Join(", ", extensions);
        }

        /// <summary>UI 스레드에서 변환 결과를 받는다.</summary>
        private void Deliver(RenderJob job, string html, Exception error)
        {
            if (error != null)
            {
                Logger.Error("Markdown rendering failed for " + job.Document.FullPath, error);
                PostNotice("error", UiText.T("이 문서를 렌더링하지 못했습니다. 자세한 내용은 로그 파일을 확인하세요.", "Could not render this document. See the log file for details."));
                return;
            }

            string docKey = job.Document.BufferId;
            _scrollSuspended = false;
            if (docKey == _lastDocKey && html == _lastHtml) return;

            _lastDocKey = docKey;
            _lastHtml = html;
            _lastNotice = null;

            // 다른 문서로 바뀌었으면 웹이 본문을 붙이면서 바로 이 위치로 간다.
            // 지금 에디터에 보이는 문서가 이 결과의 문서다 (아니면 순번이 밀려 여기까지 오지 않는다).
            object scroll = null;
            if (_context.Settings.Current.SyncScroll)
            {
                ScrollTarget target = CurrentScrollTarget();
                _lastScrollLine = target.Line;
                scroll = ScrollPayload(target);
            }

            _context.Web.Post("viewer.render", new
            {
                html,
                seq = job.Seq,
                docKey,
                scroll,
                remoteImages = _context.Settings.Current.AllowRemoteImages,
            });
        }

        // ── 스크롤 동기화 ────────────────────────────────────────────────────

        /// <summary>
        /// Design Ref: §4.3 스크롤 동기화 — 에디터 → 뷰어 방향.
        /// 에디터를 스크롤할 때마다 불리므로 줄이 그대로면 보내지 않는다.
        /// </summary>
        /// <param name="force">줄이 직전과 같아도 보낸다.</param>
        private void PostScroll(bool force)
        {
            if (_scrollSuspended || !_context.Web.IsReady) return;
            if (!_context.Settings.Current.SyncScroll) return;

            ScrollTarget target = CurrentScrollTarget();
            if (!force && target.Line == _lastScrollLine) return;

            _lastScrollLine = target.Line;
            _context.Web.Post("viewer.scrollTo", ScrollPayload(target));
        }

        /// <summary>
        /// 뷰어 → 에디터 방향. 사용자가 뷰어를 스크롤했다. 에디터의 보이는 위치만 옮기고 커서는 두지 않는다.
        /// 옮긴 뒤 에디터가 스크롤 알림을 보내지만, 그 줄을 이미 보낸 것으로 적어 두어 뷰어로 되돌아가지 않는다.
        /// </summary>
        private void OnViewerScrolled(JObject payload)
        {
            if (_scrollSuspended || !_panelVisible) return;
            if (!_context.Settings.Current.SyncScroll) return;

            IEditorGateway editor = _context.Editor;
            int line = ScrollSync.EditorLine(
                (int?)payload["line"], (double?)payload["ratio"] ?? 0.0,
                editor.GetLineCount(), editor.GetLinesOnScreen());

            if (line == editor.GetFirstVisibleDocLine()) return;

            editor.SetFirstVisibleDocLine(line);
            // 문서 끝에서는 요청한 줄까지 못 갈 수 있다. 실제로 간 줄을 적는다.
            _lastScrollLine = editor.GetFirstVisibleDocLine();
        }

        private ScrollTarget CurrentScrollTarget()
        {
            IEditorGateway editor = _context.Editor;
            return ScrollSync.Compute(
                editor.GetFirstVisibleDocLine(), editor.GetLineCount(), editor.GetLinesOnScreen());
        }

        private static object ScrollPayload(ScrollTarget target)
        {
            return new { line = target.Line, ratio = target.Ratio, lineCount = target.LineCount };
        }

        private void PostNotice(string kind, string text)
        {
            string key = kind + ":" + text;
            if (key == _lastNotice) return;

            _lastNotice = key;
            _lastHtml = null;
            _lastDocKey = null;
            _scrollSuspended = true;
            _context.Web.Post("viewer.notice", new { kind, text });
        }

        // ── 웹에서 온 요청 ───────────────────────────────────────────────────

        /// <summary>Plan SC-02: 코드 블록의 원문을 한 번의 클릭으로 복사한다.</summary>
        private void OnCopyCode(JObject payload)
        {
            string blockId = (string)payload["blockId"] ?? "";
            string code = (string)payload["code"] ?? "";

            bool ok = true;
            try
            {
                _context.Clipboard.SetText(code);
            }
            catch (Exception ex)
            {
                // 다른 프로그램이 클립보드를 잡고 있으면 실패할 수 있다. 내용은 로그에 남기지 않는다 (§6.3).
                ok = false;
                Logger.Error("Copying a code block failed", ex);
            }

            _context.Web.Post("viewer.codeCopied", new { blockId, ok });
        }

        /// <summary>Design Ref: §7 — http, https, mailto만 기본 프로그램으로 연다.</summary>
        private void OnOpenLink(JObject payload)
        {
            string href = (string)payload["href"];
            if (!IsAllowedLink(href))
            {
                Logger.Warn("Ignored a link with a scheme that is not allowed");
                return;
            }

            _context.Host.OpenExternal(href);
        }

        internal static bool IsAllowedLink(string href)
        {
            return LinkPolicy.IsAllowed(href);
        }

        private void OnRendered(JObject payload)
        {
            Action<JObject> handler = Rendered;
            if (handler != null) handler(payload);
        }

        private static void OnImageFailed(JObject payload)
        {
            Logger.Warn("Image failed to load: " + (string)payload["src"]);
        }
    }
}
