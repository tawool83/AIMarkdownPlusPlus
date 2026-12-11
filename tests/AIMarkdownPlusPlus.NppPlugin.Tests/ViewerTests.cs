using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Markdown;
using AIMarkdownPlusPlus.Infrastructure.Web;
using AIMarkdownPlusPlus.Viewer;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    public class MarkdownRendererTests
    {
        private readonly MarkdownRenderer _renderer = new MarkdownRenderer();

        [Fact]
        public void A_fenced_code_block_keeps_its_language_as_a_class()
        {
            string html = _renderer.Render("```sql\nSELECT 1;\n```\n");

            Assert.Contains("<pre><code", html);
            Assert.Contains("class=\"language-sql\"", html);
            Assert.Contains("SELECT 1;", html);
        }

        [Fact]
        public void Code_is_html_escaped()
        {
            string html = _renderer.Render("```\n<b>not bold</b>\n```\n");

            Assert.Contains("&lt;b&gt;not bold&lt;/b&gt;", html);
        }

        [Fact]
        public void Every_top_level_block_gets_its_starting_line()
        {
            string markdown = "# Title\n\nFirst paragraph\nstill first\n\n- item\n  - nested\n\n```js\nx\n```\n";

            string html = _renderer.Render(markdown);

            var lines = new List<int>();
            foreach (Match match in Regex.Matches(html, "data-line=\"(\\d+)\""))
            {
                lines.Add(int.Parse(match.Groups[1].Value));
            }
            Assert.Equal(new[] { 0, 2, 5, 8 }, lines);
        }

        [Fact]
        public void Advanced_extensions_are_enabled()
        {
            string html = _renderer.Render(
                "| a | b |\n|---|---|\n| 1 | 2 |\n\n- [x] done\n- [ ] todo\n\nText.[^1]\n\n[^1]: Note.\n\n~~gone~~\n");

            Assert.Contains("<table", html);
            Assert.Contains("type=\"checkbox\"", html);
            Assert.Contains("footnote", html);
            Assert.Contains("<del>gone</del>", html);
        }

        [Fact]
        public void Headings_get_ids_for_in_document_links()
        {
            string html = _renderer.Render("## Getting started\n");

            Assert.Contains("id=\"getting-started\"", html);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Empty_input_gives_empty_html(string markdown)
        {
            Assert.Equal("", _renderer.Render(markdown));
        }

        [Fact]
        public void Windows_line_endings_do_not_shift_line_numbers()
        {
            string html = _renderer.Render("one\r\n\r\ntwo\r\n");

            Assert.Contains("data-line=\"0\"", html);
            Assert.Contains("data-line=\"2\"", html);
        }
    }

    public class ExtensionFilterTests
    {
        private static DocumentInfo Doc(string path)
        {
            return new DocumentInfo("1", path);
        }

        [Fact]
        public void An_exact_match_is_required()
        {
            Assert.True(ExtensionFilter.Includes(Doc(@"C:\docs\a.md"), "md", true));
            Assert.False(ExtensionFilter.Includes(Doc(@"C:\docs\a.cmd"), "md", true));
            Assert.False(ExtensionFilter.Includes(Doc(@"C:\docs\a.m"), "md", true));
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("  ,  ")]
        public void An_empty_filter_includes_every_file(string filter)
        {
            Assert.True(ExtensionFilter.Includes(Doc(@"C:\docs\a.txt"), filter, true));
            Assert.True(ExtensionFilter.Includes(Doc(@"C:\docs\Makefile"), filter, true));
        }

        [Fact]
        public void Unsaved_documents_follow_the_setting_and_ignore_the_filter()
        {
            Assert.True(ExtensionFilter.Includes(Doc("new 1"), "md", true));
            Assert.False(ExtensionFilter.Includes(Doc("new 1"), "md", false));
            Assert.False(ExtensionFilter.Includes(Doc("new 1"), "", false));
        }

        [Theory]
        [InlineData(".MD, markdown")]
        [InlineData("  md  ,MARKDOWN ")]
        [InlineData("*.md;*.markdown")]
        [InlineData("md markdown")]
        public void Input_is_normalized(string filter)
        {
            Assert.True(ExtensionFilter.Includes(Doc(@"C:\docs\a.md"), filter, true));
            Assert.True(ExtensionFilter.Includes(Doc(@"C:\docs\b.MARKDOWN"), filter, true));
            Assert.False(ExtensionFilter.Includes(Doc(@"C:\docs\c.txt"), filter, true));
        }

        [Fact]
        public void A_file_without_extension_is_excluded_by_a_non_empty_filter()
        {
            Assert.False(ExtensionFilter.Includes(Doc(@"C:\docs\README"), "md", true));
        }
    }

    public class RenderSchedulerTests
    {
        private sealed class FakeTimer : IUiTimer
        {
            private Action _callback;
            public int Starts;
            public int LastDelay;
            public bool Running;

            public void Start(int delayMs, Action callback)
            {
                Starts++;
                LastDelay = delayMs;
                _callback = callback;
                Running = true;
            }

            public void Stop() { Running = false; }

            public void Fire()
            {
                if (!Running) return;
                Running = false;
                _callback();
            }

            public void Dispose() { Running = false; }
        }

        private sealed class InlineDispatcher : IUiDispatcher
        {
            public void Post(Action action) { action(); }
            public IUiTimer CreateTimer() { return new FakeTimer(); }
        }

        private readonly FakeTimer _timer = new FakeTimer();
        private readonly List<Action> _background = new List<Action>();
        private readonly List<string> _delivered = new List<string>();
        private readonly List<Exception> _errors = new List<Exception>();
        private string _text = "v1";
        private int _captures;
        private int _renders;

        private RenderScheduler Create(Func<string, string> render = null)
        {
            return new RenderScheduler(
                _timer,
                new InlineDispatcher(),
                () =>
                {
                    _captures++;
                    return _text == null ? null : new RenderJob(new DocumentInfo("1", @"C:\a.md"), _text);
                },
                render ?? (text => { _renders++; return "<p>" + text + "</p>"; }),
                (job, html, error) =>
                {
                    if (error != null) _errors.Add(error); else _delivered.Add(html);
                },
                action => _background.Add(action));
        }

        private void RunBackground(int index)
        {
            Action action = _background[index];
            action();
        }

        [Fact]
        public void Five_quick_requests_render_once()
        {
            RenderScheduler scheduler = Create();

            for (int i = 0; i < 5; i++) scheduler.Request(150);
            _timer.Fire();
            RunBackground(0);

            Assert.Equal(5, _timer.Starts);
            Assert.Equal(150, _timer.LastDelay);
            Assert.Equal(1, _captures);
            Assert.Equal(1, _renders);
            Assert.Equal(new[] { "<p>v1</p>" }, _delivered);
        }

        [Fact]
        public void A_result_that_finishes_after_a_newer_one_started_is_dropped()
        {
            RenderScheduler scheduler = Create();

            scheduler.Request(1);
            _timer.Fire();              // 순번 1 시작
            _text = "v2";
            scheduler.Request(1);
            _timer.Fire();              // 순번 2 시작

            RunBackground(1);           // 순번 2가 먼저 끝난다
            RunBackground(0);           // 순번 1이 늦게 끝난다

            Assert.Equal(new[] { "<p>v2</p>" }, _delivered);
        }

        [Fact]
        public void Cancel_drops_the_pending_request_and_the_running_one()
        {
            RenderScheduler scheduler = Create();

            scheduler.Request(1);
            _timer.Fire();
            scheduler.Request(1);
            scheduler.Cancel();
            _timer.Fire();
            RunBackground(0);

            Assert.Single(_background);
            Assert.Empty(_delivered);
        }

        [Fact]
        public void A_skipped_capture_renders_nothing_and_invalidates_older_results()
        {
            RenderScheduler scheduler = Create();

            scheduler.Request(1);
            _timer.Fire();
            _text = null;
            scheduler.Request(1);
            _timer.Fire();
            RunBackground(0);

            Assert.Single(_background);
            Assert.Empty(_delivered);
        }

        [Fact]
        public void A_render_exception_is_delivered_as_an_error()
        {
            RenderScheduler scheduler = Create(text => throw new InvalidOperationException("boom"));

            scheduler.Request(1);
            _timer.Fire();
            RunBackground(0);

            Assert.Empty(_delivered);
            Assert.Single(_errors);
        }

        [Fact]
        public void Nothing_is_delivered_after_dispose()
        {
            RenderScheduler scheduler = Create();

            scheduler.Request(1);
            _timer.Fire();
            scheduler.Dispose();
            RunBackground(0);
            scheduler.Request(1);

            Assert.Empty(_delivered);
            Assert.Equal(1, _timer.Starts);
        }
    }

    public sealed class DocResourceHandlerTests : IDisposable
    {
        private readonly string _root;
        private readonly string _docs;

        public DocResourceHandlerTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "aimdpp-doc-" + Guid.NewGuid().ToString("N"));
            _docs = Path.Combine(_root, "docs");
            Directory.CreateDirectory(_docs);
            Directory.CreateDirectory(Path.Combine(_root, "img"));
            File.WriteAllBytes(Path.Combine(_docs, "a.png"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(_docs, "my image.JPG"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(_root, "img", "b.svg"), new byte[] { 1 });
            File.WriteAllText(Path.Combine(_docs, "secret.txt"), "x");
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch (IOException) { }
        }

        private static string Request(string source)
        {
            return "https://doc.aimdpp.example/r?p=" + Uri.EscapeDataString(source);
        }

        [Theory]
        [InlineData("a.png", "image/png")]
        [InlineData("./a.png", "image/png")]
        [InlineData("a.png?v=2", "image/png")]
        [InlineData("a.png#top", "image/png")]
        [InlineData("my image.JPG", "image/jpeg")]
        [InlineData("my%20image.JPG", "image/jpeg")]
        [InlineData("../img/b.svg", "image/svg+xml")]
        [InlineData("..\\img\\b.svg", "image/svg+xml")]
        public void Images_are_resolved_against_the_document_folder(string source, string contentType)
        {
            DocResource resource = DocResourceHandler.Resolve(_docs, Request(source));

            Assert.True(resource.Found);
            Assert.Equal(contentType, resource.ContentType);
            Assert.True(File.Exists(resource.FilePath));
        }

        [Fact]
        public void Absolute_paths_and_file_urls_work_without_a_document_folder()
        {
            string absolute = Path.Combine(_docs, "a.png");

            Assert.True(DocResourceHandler.Resolve(null, Request(absolute)).Found);
            Assert.True(DocResourceHandler.Resolve(null, Request(new Uri(absolute).AbsoluteUri)).Found);
        }

        [Theory]
        [InlineData("secret.txt")]
        [InlineData("missing.png")]
        [InlineData("")]
        [InlineData("a.png\0.txt")]
        [InlineData("<>|:*?.png")]
        public void Everything_else_is_not_found(string source)
        {
            Assert.False(DocResourceHandler.Resolve(_docs, Request(source)).Found);
        }

        // Design Ref: §7 네트워크 — 문서가 가리킨 네트워크 공유에는 연결하지 않는다.
        // 아래 호스트는 실제로 없다. 연결을 시도하면 이 테스트가 몇 초씩 걸린다.
        [Theory]
        [InlineData(@"\\aimdpp-no-such-host.invalid\share\a.png")]
        [InlineData("file://aimdpp-no-such-host.invalid/share/a.png")]
        [InlineData(@"\\?\C:\Windows\a.png")]
        public void Network_shares_named_by_the_document_are_not_contacted(string source)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();

            Assert.False(DocResourceHandler.Resolve(_docs, Request(source)).Found);
            Assert.False(DocResourceHandler.Resolve(null, Request(source)).Found);
            Assert.True(watch.ElapsedMilliseconds < 1000, "네트워크에 연결을 시도한 것으로 보입니다.");
        }

        [Fact]
        public void A_document_on_a_share_may_not_reach_another_share()
        {
            const string baseDirectory = @"\\aimdpp-no-such-host.invalid\docs\notes";
            var watch = System.Diagnostics.Stopwatch.StartNew();

            Assert.False(DocResourceHandler.Resolve(
                baseDirectory, Request(@"\\aimdpp-other-host.invalid\docs\a.png")).Found);
            Assert.False(DocResourceHandler.Resolve(
                baseDirectory, Request(@"\\aimdpp-no-such-host.invalid\other\a.png")).Found);
            Assert.True(watch.ElapsedMilliseconds < 1000, "네트워크에 연결을 시도한 것으로 보입니다.");
        }

        [Fact]
        public void A_relative_path_needs_a_document_folder()
        {
            Assert.False(DocResourceHandler.Resolve(null, Request("a.png")).Found);
        }

        [Theory]
        [InlineData("https://doc.aimdpp.example/a.png")]
        [InlineData("https://doc.aimdpp.example/r")]
        [InlineData("https://doc.aimdpp.example/r?x=a.png")]
        [InlineData("not a url")]
        public void Requests_in_another_shape_are_not_found(string uri)
        {
            Assert.False(DocResourceHandler.Resolve(_docs, uri).Found);
        }
    }

    public class FilteredNoticeTests
    {
        // Design Ref: §5.4 안내 화면 — 현재 파일 이름과 설정된 확장자를 보여준다.
        [Fact]
        public void The_notice_names_the_file_and_the_configured_extensions()
        {
            var settings = new AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings { FileExtensions = " .MD, markdown" };

            string text = ViewerModule.FilteredNotice(new DocumentInfo("1", @"C:\work\notes.txt"), settings);

            Assert.Contains("notes.txt", text);
            Assert.Contains("markdown, md", text);
        }

        [Fact]
        public void An_unsaved_document_gets_its_own_explanation()
        {
            var settings = new AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings { IncludeNewFiles = false };

            string text = ViewerModule.FilteredNotice(new DocumentInfo("1", "new 1"), settings);

            Assert.Contains("new 1", text);
            Assert.Contains("저장 전 새 문서도 미리보기", text);
        }

        [Fact]
        public void Remote_images_are_off_by_default()
        {
            // Plan NFR: AI 기능이 꺼져 있으면 외부로 나가는 네트워크 호출이 없다.
            Assert.False(new AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings().AllowRemoteImages);
        }
    }

    public class ViewerLinkTests
    {
        [Theory]
        [InlineData("https://example.com/a?b=c", true)]
        [InlineData("http://example.com", true)]
        [InlineData("mailto:someone@example.com", true)]
        [InlineData("file:///C:/Windows/win.ini", false)]
        [InlineData("javascript:alert(1)", false)]
        [InlineData("C:\\Windows\\notepad.exe", false)]
        [InlineData("other.md", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Only_web_and_mail_links_are_opened(string href, bool allowed)
        {
            Assert.Equal(allowed, ViewerModule.IsAllowedLink(href));
        }
    }
}
