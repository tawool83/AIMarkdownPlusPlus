using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Newtonsoft.Json.Linq;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Viewer.Export
{
    /// <summary>
    /// 내보내기 세 가지(HTML 파일, PDF 파일, HTML 클립보드 복사)의 흐름. Design Ref: §4.3 내보내기
    ///
    /// 본문은 화면에 그려진 것을 웹에서 그대로 받는다. 그래서 하이라이팅이 적용돼 있고,
    /// 미리보기가 열려 있고 본문이 그려져 있어야 내보낼 수 있다.
    /// 메서드는 UI 스레드에서 호출한다. 실패는 메시지 상자로 알리고 예외를 밖으로 내보내지 않는다.
    /// </summary>
    internal sealed class ViewerExports
    {
        private const string SnapshotExpression = "window.AimdppExport ? window.AimdppExport.snapshot() : null";
        private static string NotReadyMessage => UiText.T("내보낼 미리보기가 없습니다. 미리보기를 열고 문서가 표시된 뒤에 다시 시도하세요.", "There is no preview to export. Open the preview, wait for the document to show, and try again.");

        private readonly ModuleContext _context;
        private readonly Func<bool> _hasContent;
        private readonly Func<string[]> _loadStyles;

        /// <param name="hasContent">패널이 열려 있고 현재 문서의 본문이 그려져 있는지.</param>
        /// <param name="loadStyles">내보낸 HTML에 넣을 기본 CSS. 테스트에서 바꿔 끼운다. 기본은 assets의 파일들.</param>
        public ViewerExports(ModuleContext context, Func<bool> hasContent, Func<string[]> loadStyles = null)
        {
            _context = context;
            _hasContent = hasContent;
            _loadStyles = loadStyles ?? LoadBundledStyles;
        }

        /// <param name="path">저장할 경로. null이면 사용자에게 묻는다.</param>
        public Task ExportHtmlAsync(string path = null)
        {
            return Guarded(UiText.T("HTML로 내보내기", "Export to HTML"), async () =>
            {
                DocumentInfo document = _context.Host.GetCurrentDocument();
                string html = await BuildHtmlAsync(document, false);
                if (html == null) return;

                path = path ?? AskPath(document, "html", UiText.T("HTML 파일 (*.html)|*.html|모든 파일 (*.*)|*.*", "HTML files (*.html)|*.html|All files (*.*)|*.*"));
                if (path == null) return;

                await Task.Run(() => File.WriteAllText(path, html, new UTF8Encoding(false)));
                Logger.Info("Exported HTML to " + path);

                if (_context.Settings.Current.OpenHtmlAfterExport) _context.Host.OpenExternal(path);
            });
        }

        /// <param name="path">저장할 경로. null이면 사용자에게 묻는다.</param>
        public Task ExportPdfAsync(string path = null)
        {
            return Guarded(UiText.T("PDF로 내보내기", "Export to PDF"), async () =>
            {
                if (!_hasContent())
                {
                    _context.Dialogs.ShowInfo(NotReadyMessage);
                    return;
                }

                DocumentInfo document = _context.Host.GetCurrentDocument();
                path = path ?? AskPath(document, "pdf", UiText.T("PDF 파일 (*.pdf)|*.pdf|모든 파일 (*.*)|*.*", "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*"));
                if (path == null) return;

                PluginSettings settings = _context.Settings.Current;
                bool ok = await _context.Page.PrintToPdfAsync(path, PdfExporter.ToPrintOptions(settings));
                if (!ok)
                {
                    throw new IOException(UiText.T("PDF 파일을 만들지 못했습니다. 파일이 다른 프로그램에서 열려 있는지 확인하세요.", "Could not create the PDF file. Check whether it is open in another program."));
                }
                Logger.Info("Exported PDF to " + path);

                if (settings.OpenPdfAfterExport) _context.Host.OpenExternal(path);
            });
        }

        /// <summary>서식이 있는 HTML과 Markdown 원문(일반 텍스트)을 함께 클립보드에 넣는다.</summary>
        public Task CopyHtmlAsync()
        {
            return Guarded(UiText.T("HTML로 클립보드에 복사", "Copy HTML to clipboard"), async () =>
            {
                DocumentInfo document = _context.Host.GetCurrentDocument();
                string source = _context.Editor.GetText();
                string html = await BuildHtmlAsync(document, true);
                if (html == null) return;

                _context.Clipboard.SetHtml(CfHtml.Build(html), source);
            });
        }

        /// <summary>화면의 본문으로 HTML 문서를 만든다. 내보낼 본문이 없으면 안내하고 null을 돌려준다.</summary>
        private async Task<string> BuildHtmlAsync(DocumentInfo document, bool markFragment)
        {
            JObject snapshot = null;
            if (_hasContent())
            {
                string json = await _context.Page.EvaluateAsync(SnapshotExpression);
                if (!string.IsNullOrEmpty(json)) snapshot = JToken.Parse(json) as JObject;
            }

            if (snapshot == null || (bool?)snapshot["ready"] != true)
            {
                _context.Dialogs.ShowInfo(NotReadyMessage);
                return null;
            }

            string[] baseStyles = await Task.Run(_loadStyles);
            var styles = new string[baseStyles.Length + 1];
            baseStyles.CopyTo(styles, 0);
            styles[baseStyles.Length] = _context.Settings.Current.CustomCss;   // 사용자 CSS는 맨 뒤

            return HtmlExporter.Build(document.FileName, (string)snapshot["html"], styles, markFragment);
        }

        /// <summary>기본 파일 이름은 문서 이름에서 확장자만 바꾼 것, 기본 폴더는 문서 폴더다.</summary>
        private string AskPath(DocumentInfo document, string extension, string filter)
        {
            string name = Path.GetFileNameWithoutExtension(document.FileName);
            if (string.IsNullOrEmpty(name)) name = "document";
            return _context.Dialogs.ShowSaveFile(name + "." + extension, document.Directory, filter);
        }

        private async Task Guarded(string operation, Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Logger.Error("Export failed: " + operation, ex);
                _context.Dialogs.ShowError(operation + UiText.T("에 실패했습니다.\r\n\r\n", " failed.\r\n\r\n") + ex.Message);
            }
        }

        /// <summary>패널과 같은 스타일을 파일에서 읽는다. 순서가 곧 우선순위다.</summary>
        private static string[] LoadBundledStyles()
        {
            string assets = PluginInfo.AssetsDirectory;
            return new[]
            {
                File.ReadAllText(Path.Combine(assets, "css", "base.css"), Encoding.UTF8),
                File.ReadAllText(Path.Combine(assets, "css", "markdown.css"), Encoding.UTF8),
                File.ReadAllText(Path.Combine(assets, "vendor", "highlight", "github.min.css"), Encoding.UTF8),
                File.ReadAllText(Path.Combine(assets, "css", "export.css"), Encoding.UTF8),
            };
        }
    }
}
