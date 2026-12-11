using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using AIMarkdownPlusPlus.Viewer;
using AIMarkdownPlusPlus.Viewer.Export;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    public class CfHtmlTests
    {
        private static int Offset(string cfHtml, string name)
        {
            Match match = Regex.Match(cfHtml, name + @":(\d{10})\r\n");
            Assert.True(match.Success, name + " 헤더가 없습니다.");
            return int.Parse(match.Groups[1].Value);
        }

        private static string Slice(string cfHtml, int start, int end)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(cfHtml);
            return Encoding.UTF8.GetString(bytes, start, end - start);
        }

        [Fact]
        public void Offsets_are_utf8_byte_positions_even_with_korean_text()
        {
            string html = "<html><body>머리말" + HtmlExporter.StartFragment + "<p>한글 본문 ✓</p>" +
                          HtmlExporter.EndFragment + "꼬리말</body></html>";

            string cfHtml = CfHtml.Build(html);

            Assert.StartsWith("Version:0.9\r\n", cfHtml);
            Assert.Equal(html, Slice(cfHtml, Offset(cfHtml, "StartHTML"), Offset(cfHtml, "EndHTML")));
            Assert.Equal("<p>한글 본문 ✓</p>",
                Slice(cfHtml, Offset(cfHtml, "StartFragment"), Offset(cfHtml, "EndFragment")));
            Assert.Equal(Encoding.UTF8.GetByteCount(cfHtml), Offset(cfHtml, "EndHTML"));
        }

        [Fact]
        public void Without_markers_the_whole_document_is_the_fragment()
        {
            string cfHtml = CfHtml.Build("<p>가</p>");

            Assert.Equal(Offset(cfHtml, "StartHTML"), Offset(cfHtml, "StartFragment"));
            Assert.Equal(Offset(cfHtml, "EndHTML"), Offset(cfHtml, "EndFragment"));
        }

        [Fact]
        public void Null_is_an_empty_document()
        {
            string cfHtml = CfHtml.Build(null);

            Assert.Equal(Offset(cfHtml, "StartHTML"), Offset(cfHtml, "EndHTML"));
        }
    }

    public class HtmlExporterTests
    {
        [Fact]
        public void The_result_is_one_file_without_external_references()
        {
            string html = HtmlExporter.Build("a.md", "<h1>제목</h1>", new[] { "body{color:red}", "h1{margin:0}" });

            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.Contains("<meta charset=\"UTF-8\">", html);
            Assert.Contains("<title>a.md</title>", html);
            Assert.Contains("<main id=\"content\"><h1>제목</h1></main>", html);
            Assert.DoesNotContain("<link", html);
            Assert.DoesNotContain("<script", html);
            Assert.DoesNotContain("href=", html);
            Assert.DoesNotContain("aimdpp.example", html);
        }

        [Fact]
        public void Styles_keep_their_order_so_that_user_css_comes_last()
        {
            string html = HtmlExporter.Build("a", "", new[] { "/*base*/", null, "  ", "/*user*/" });

            Assert.Equal(2, Regex.Matches(html, "<style>").Count);
            Assert.True(html.IndexOf("/*base*/", StringComparison.Ordinal) <
                        html.IndexOf("/*user*/", StringComparison.Ordinal));
        }

        [Fact]
        public void Scripts_in_the_document_are_blocked_by_a_content_security_policy()
        {
            string html = HtmlExporter.Build("a", "<script>alert(1)</script>", null);

            Assert.Contains("Content-Security-Policy", html);
            Assert.Contains("default-src 'none'", html);
            Assert.DoesNotContain("script-src", html);
        }

        [Fact]
        public void The_title_is_encoded_and_css_cannot_close_the_style_element()
        {
            string html = HtmlExporter.Build("<b>&.md", "", new[] { "a::after{content:\"</style><script>\"}" });

            Assert.Contains("<title>&lt;b&gt;&amp;.md</title>", html);
            Assert.Single(Regex.Matches(html, "</style>"));
        }

        [Fact]
        public void Fragment_markers_wrap_the_body_only_when_asked()
        {
            Assert.DoesNotContain(HtmlExporter.StartFragment, HtmlExporter.Build("a", "<p>x</p>", null));

            string marked = HtmlExporter.Build("a", "<p>x</p>", null, true);
            Assert.Contains(HtmlExporter.StartFragment + "<p>x</p>" + HtmlExporter.EndFragment, marked);
        }
    }

    public class PdfExporterTests
    {
        [Theory]
        [InlineData(PdfPageSize.A3, 11.69, 16.54)]
        [InlineData(PdfPageSize.A4, 8.27, 11.69)]
        [InlineData(PdfPageSize.A5, 5.83, 8.27)]
        [InlineData(PdfPageSize.Letter, 8.5, 11.0)]
        [InlineData(PdfPageSize.Legal, 8.5, 14.0)]
        public void Page_sizes_are_converted_to_inches(PdfPageSize size, double width, double height)
        {
            PdfPrintOptions options = PdfExporter.ToPrintOptions(new PluginSettings { PdfPageSize = size });

            Assert.Equal(width, options.PageWidthInches, 2);
            Assert.Equal(height, options.PageHeightInches, 2);
        }

        [Fact]
        public void Margins_are_converted_from_millimeters_in_left_top_right_bottom_order()
        {
            var settings = new PluginSettings { PdfMarginsMm = new[] { 25, 10, 5, 0 } };

            PdfPrintOptions options = PdfExporter.ToPrintOptions(settings);

            Assert.Equal(0.984, options.MarginLeftInches, 3);
            Assert.Equal(0.394, options.MarginTopInches, 3);
            Assert.Equal(0.197, options.MarginRightInches, 3);
            Assert.Equal(0.0, options.MarginBottomInches, 3);
        }

        [Fact]
        public void Landscape_keeps_the_portrait_page_size_and_sets_the_flag()
        {
            var settings = new PluginSettings { PdfOrientation = PdfOrientation.Landscape };

            PdfPrintOptions options = PdfExporter.ToPrintOptions(settings);

            Assert.True(options.Landscape);
            Assert.True(options.PageWidthInches < options.PageHeightInches);
        }
    }

    /// <summary>내보내기 흐름. 웹 페이지, 대화상자, 클립보드는 가짜 구현이다.</summary>
    public sealed class ViewerExportsTests : IDisposable
    {
        private sealed class FakeHost : INppHost
        {
            public readonly List<string> Opened = new List<string>();
            public DocumentInfo Document = new DocumentInfo("1", @"C:\docs\보고서.md");
            public string ConfigDirectory => @"C:\config";
            public DocumentInfo GetCurrentDocument() { return Document; }
            public bool IsDarkMode() { return false; }
            public void OpenExternal(string target) { Opened.Add(target); }
        }

        private sealed class FakeEditor : IEditorGateway
        {
            public string GetText() { return "# 원문"; }
            public long GetTextLength() { return 4; }
            public int GetLineCount() { return 1; }
            public int GetLinesOnScreen() { return 40; }
            public int GetFirstVisibleDocLine() { return 0; }
        }

        private sealed class FakeWeb : IWebBridge
        {
            public bool IsReady => true;
            public void On(string type, Action<JObject> handler) { }
            public void Post(string type, object payload) { }
        }

        private sealed class FakePage : IWebPage
        {
            public string Snapshot = "{\"ready\":true,\"html\":\"<p>본문</p>\"}";
            public bool PdfResult = true;
            public string PdfPath;
            public PdfPrintOptions PdfOptions;
            public int Evaluations;

            public Task<string> EvaluateAsync(string expression)
            {
                Evaluations++;
                return Task.FromResult(Snapshot);
            }

            public Task<bool> PrintToPdfAsync(string path, PdfPrintOptions options)
            {
                PdfPath = path;
                PdfOptions = options;
                return Task.FromResult(PdfResult);
            }
        }

        private sealed class FakeSettings : ISettingsStore
        {
            public PluginSettings Current { get; } = new PluginSettings();
            public event Action<PluginSettings> Changed { add { } remove { } }
            public void Update(Action<PluginSettings> change) { change(Current); }
        }

        private sealed class FakeClipboard : IClipboardService
        {
            public string CfHtml;
            public string Plain;
            public void SetText(string text) { }
            public void SetHtml(string cfHtml, string plainText) { CfHtml = cfHtml; Plain = plainText; }
        }

        private sealed class FakeDialogs : IDialogService
        {
            public string SavePath;
            public string AskedName;
            public string AskedDirectory;
            public readonly List<string> Infos = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public string ShowSaveFile(string defaultFileName, string initialDirectory, string filter)
            {
                AskedName = defaultFileName;
                AskedDirectory = initialDirectory;
                return SavePath;
            }

            public string ShowFolderPicker(string description, string initialDirectory) { return null; }
            public bool Confirm(string message) { return false; }
            public void ShowInfo(string message) { Infos.Add(message); }
            public void ShowError(string message) { Errors.Add(message); }
        }

        private sealed class FakeUi : IUiDispatcher
        {
            private sealed class Timer : IUiTimer
            {
                public void Start(int delayMs, Action callback) { }
                public void Stop() { }
                public void Dispose() { }
            }

            public void Post(Action action) { action(); }
            public IUiTimer CreateTimer() { return new Timer(); }
        }

        private readonly string _directory;
        private readonly FakeHost _host = new FakeHost();
        private readonly FakePage _page = new FakePage();
        private readonly FakeSettings _settings = new FakeSettings();
        private readonly FakeClipboard _clipboard = new FakeClipboard();
        private readonly FakeDialogs _dialogs = new FakeDialogs();
        private bool _hasContent = true;
        private readonly ViewerExports _exports;

        public ViewerExportsTests()
        {
            _directory = Path.Combine(Path.GetTempPath(), "aimdpp-export-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);

            var context = new ModuleContext(
                _host, new FakeEditor(), new FakeWeb(), _page, _settings, _clipboard, _dialogs, new FakeUi());
            _exports = new ViewerExports(context, () => _hasContent, () => new[] { "/*base*/" });
        }

        public void Dispose()
        {
            Directory.Delete(_directory, true);
        }

        [Fact]
        public async Task Html_export_asks_for_a_path_next_to_the_document_and_writes_the_file()
        {
            _dialogs.SavePath = Path.Combine(_directory, "out.html");
            _settings.Current.CustomCss = "/*user*/";

            await _exports.ExportHtmlAsync();

            Assert.Equal("보고서.html", _dialogs.AskedName);
            Assert.Equal(@"C:\docs", _dialogs.AskedDirectory);

            string html = File.ReadAllText(_dialogs.SavePath, Encoding.UTF8);
            Assert.Contains("<title>보고서.md</title>", html);
            Assert.Contains("<p>본문</p>", html);
            Assert.True(html.IndexOf("/*base*/", StringComparison.Ordinal) <
                        html.IndexOf("/*user*/", StringComparison.Ordinal));
            Assert.Empty(_host.Opened);
            Assert.Empty(_dialogs.Errors);
        }

        [Fact]
        public async Task Cancelling_the_save_dialog_writes_nothing()
        {
            _dialogs.SavePath = null;

            await _exports.ExportHtmlAsync();
            await _exports.ExportPdfAsync();

            Assert.Empty(Directory.GetFiles(_directory));
            Assert.Null(_page.PdfPath);
            Assert.Empty(_dialogs.Errors);
        }

        [Fact]
        public async Task The_exported_file_is_opened_when_the_setting_says_so()
        {
            _settings.Current.OpenHtmlAfterExport = true;
            _settings.Current.OpenPdfAfterExport = true;
            string html = Path.Combine(_directory, "a.html");
            string pdf = Path.Combine(_directory, "a.pdf");

            await _exports.ExportHtmlAsync(html);
            await _exports.ExportPdfAsync(pdf);

            Assert.Equal(new[] { html, pdf }, _host.Opened);
        }

        [Fact]
        public async Task Without_a_rendered_document_the_user_is_told_and_nothing_happens()
        {
            _hasContent = false;

            await _exports.ExportHtmlAsync(Path.Combine(_directory, "a.html"));
            await _exports.ExportPdfAsync(Path.Combine(_directory, "a.pdf"));
            await _exports.CopyHtmlAsync();

            Assert.Equal(3, _dialogs.Infos.Count);
            Assert.Equal(0, _page.Evaluations);
            Assert.Null(_page.PdfPath);
            Assert.Null(_clipboard.CfHtml);
            Assert.Empty(Directory.GetFiles(_directory));
        }

        [Theory]
        [InlineData("null")]
        [InlineData("{\"ready\":false,\"html\":\"<p>안내</p>\"}")]
        public async Task A_page_without_document_content_is_not_exported(string snapshot)
        {
            _page.Snapshot = snapshot;

            await _exports.ExportHtmlAsync(Path.Combine(_directory, "a.html"));

            Assert.Single(_dialogs.Infos);
            Assert.Empty(Directory.GetFiles(_directory));
        }

        [Fact]
        public async Task Pdf_export_passes_the_settings_to_the_page()
        {
            _settings.Current.PdfOrientation = PdfOrientation.Landscape;
            _dialogs.SavePath = Path.Combine(_directory, "out.pdf");

            await _exports.ExportPdfAsync();

            Assert.Equal("보고서.pdf", _dialogs.AskedName);
            Assert.Equal(_dialogs.SavePath, _page.PdfPath);
            Assert.True(_page.PdfOptions.Landscape);
            Assert.Empty(_dialogs.Errors);
        }

        [Fact]
        public async Task A_failed_export_is_reported_and_does_not_throw()
        {
            _page.PdfResult = false;

            await _exports.ExportPdfAsync(Path.Combine(_directory, "a.pdf"));
            await _exports.ExportHtmlAsync(Path.Combine(_directory, "no-such-folder", "a.html"));

            Assert.Equal(2, _dialogs.Errors.Count);
            Assert.Empty(_host.Opened);
        }

        [Fact]
        public async Task Clipboard_copy_puts_cf_html_and_the_markdown_source()
        {
            await _exports.CopyHtmlAsync();

            Assert.StartsWith("Version:0.9", _clipboard.CfHtml);
            Assert.Contains(HtmlExporter.StartFragment + "<p>본문</p>" + HtmlExporter.EndFragment, _clipboard.CfHtml);
            Assert.Equal("# 원문", _clipboard.Plain);
        }

        [Fact]
        public async Task An_unsaved_document_gets_a_file_name_and_no_folder()
        {
            _host.Document = new DocumentInfo("2", "new 1");
            _dialogs.SavePath = Path.Combine(_directory, "new.html");

            await _exports.ExportHtmlAsync();

            Assert.Equal("new 1.html", _dialogs.AskedName);
            Assert.Null(_dialogs.AskedDirectory);
        }
    }

    public class SettingsDialogTests
    {
        [Fact]
        public void Values_survive_a_round_trip_through_the_dialog()
        {
            var original = new PluginSettings
            {
                Theme = ThemeMode.Dark,
                SyncScroll = false,
                FileExtensions = "md, markdown",
                IncludeNewFiles = false,
                AllowRemoteImages = true,
                CustomCss = "body {\n  color: red;\n}",
                PdfOrientation = PdfOrientation.Landscape,
                PdfPageSize = PdfPageSize.Legal,
                PdfMarginsMm = new[] { 1, 2, 3, 4 },
                OpenPdfAfterExport = true,
                OpenHtmlAfterExport = true,
                AiEnabled = true,
                WorkFolder = @"C:\work\notes",
            };
            var result = new PluginSettings();

            using (var dialog = new SettingsDialog(original))
            {
                dialog.ApplyTo(result);
            }

            Assert.Equal(JObject.FromObject(original).ToString(), JObject.FromObject(result).ToString());
        }

        [Fact]
        public void The_work_folder_is_checked_with_the_rule_it_is_given()
        {
            // 경로 규칙은 Core에 있고 설정 창은 받은 검사만 부른다. Design Ref: workspace-chat §5.1
            var asked = new List<string>();
            Func<string, string> rule = folder =>
            {
                asked.Add(folder);
                return folder.StartsWith("C:") ? null : "쓸 수 없는 경로";
            };

            using (var dialog = new SettingsDialog(new PluginSettings { AiEnabled = true, WorkFolder = "  notes " }, rule))
            {
                Assert.Equal("쓸 수 없는 경로", dialog.WorkFolderProblem());
            }
            using (var dialog = new SettingsDialog(new PluginSettings { AiEnabled = true, WorkFolder = @"C:\work\notes" }, rule))
            {
                Assert.Null(dialog.WorkFolderProblem());
            }
            using (var dialog = new SettingsDialog(new PluginSettings { AiEnabled = true, WorkFolder = "" }, rule))
            {
                Assert.Null(dialog.WorkFolderProblem());
            }
            // AI가 꺼져 있으면 그 칸은 고칠 수 없으므로 검사하지 않는다.
            using (var dialog = new SettingsDialog(new PluginSettings { AiEnabled = false, WorkFolder = "notes" }, rule))
            {
                Assert.Null(dialog.WorkFolderProblem());
            }

            Assert.Equal(new[] { "notes", @"C:\work\notes" }, asked);
        }

        [Fact]
        public void Settings_that_the_dialog_does_not_show_are_left_alone()
        {
            var target = new PluginSettings { DevToolsEnabled = true };

            using (var dialog = new SettingsDialog(new PluginSettings()))
            {
                dialog.ApplyTo(target);
            }

            Assert.True(target.DevToolsEnabled);
        }
    }
}
