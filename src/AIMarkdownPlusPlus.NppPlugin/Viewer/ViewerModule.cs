using System;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Viewer
{
    /// <summary>
    /// Markdown 미리보기 모듈. Design Ref: §2.2, §4.3, §5.3
    ///
    /// Notepad++ 알림을 받아 렌더링을 예약하고 결과를 웹으로 보낸다.
    /// 코드 복사와 링크 열기 요청을 처리한다.
    /// 스크롤 동기화와 내보내기는 module-3, module-4에서 들어온다.
    /// </summary>
    public sealed class ViewerModule : IFeatureModule
    {
        private const int DebounceMs = 150;
        private const int LargeDocumentDebounceMs = 500;
        private const long LargeDocumentBytes = 1024 * 1024;

        private readonly MarkdownRenderer _renderer = new MarkdownRenderer();
        private ModuleContext _context;
        private RenderScheduler _scheduler;
        private bool _panelVisible;
        private string _lastDocKey;
        private string _lastHtml;
        private string _lastNotice;

        public string Name => "viewer";

        /// <summary>웹이 본문 교체를 마쳤다. 진단과 smoke test에 쓴다.</summary>
        public event Action<JObject> Rendered;

        public void Initialize(ModuleContext context)
        {
            _context = context;
            _scheduler = new RenderScheduler(
                context.Ui.CreateTimer(), context.Ui, Capture, _renderer.Render, Deliver);

            context.Web.On("viewer.copyCode", OnCopyCode);
            context.Web.On("viewer.openLink", OnOpenLink);
            context.Web.On("viewer.rendered", OnRendered);
            context.Web.On("viewer.imageFailed", OnImageFailed);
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

                case NppNotificationKind.BufferActivated:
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
                if (_context.Web.IsReady) RenderNow(true);
            }
            else
            {
                _scheduler.Cancel();
            }
        }

        public void OnWebReady()
        {
            // 새로 로드된 페이지는 이전 본문을 모른다.
            if (_panelVisible) RenderNow(true);
        }

        public void OnSettingsChanged(PluginSettings settings)
        {
            // 확장자 필터가 바뀌었을 수 있다.
            if (_panelVisible) RenderNow(true);
        }

        public void Shutdown()
        {
            if (_scheduler != null) _scheduler.Dispose();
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
                PostNotice("filtered", "이 파일은 미리보기 대상이 아닙니다. 설정의 확장자 필터에서 제외되어 있습니다.");
                return null;
            }

            return new RenderJob(document, _context.Editor.GetText(), _context.Editor.GetFirstVisibleDocLine());
        }

        /// <summary>UI 스레드에서 변환 결과를 받는다.</summary>
        private void Deliver(RenderJob job, string html, Exception error)
        {
            if (error != null)
            {
                Logger.Error("Markdown rendering failed for " + job.Document.FullPath, error);
                PostNotice("error", "이 문서를 렌더링하지 못했습니다. 자세한 내용은 로그 파일을 확인하세요.");
                return;
            }

            string docKey = job.Document.BufferId;
            if (docKey == _lastDocKey && html == _lastHtml) return;

            _lastDocKey = docKey;
            _lastHtml = html;
            _lastNotice = null;

            _context.Web.Post("viewer.render", new
            {
                html,
                seq = job.Seq,
                docKey,
                firstLine = job.FirstLine,
            });
        }

        private void PostNotice(string kind, string text)
        {
            string key = kind + ":" + text;
            if (key == _lastNotice) return;

            _lastNotice = key;
            _lastHtml = null;
            _lastDocKey = null;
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
            if (string.IsNullOrWhiteSpace(href)) return false;

            Uri uri;
            if (!Uri.TryCreate(href.Trim(), UriKind.Absolute, out uri)) return false;

            return uri.Scheme == Uri.UriSchemeHttp ||
                   uri.Scheme == Uri.UriSchemeHttps ||
                   uri.Scheme == Uri.UriSchemeMailto;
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
