using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using AIMarkdownPlusPlus.Viewer;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    public class ScrollSyncTests
    {
        [Fact]
        public void The_first_line_is_ratio_zero()
        {
            ScrollTarget target = ScrollSync.Compute(0, 100, 40);

            Assert.Equal(0, target.Line);
            Assert.Equal(0.0, target.Ratio);
            Assert.Equal(100, target.LineCount);
        }

        [Fact]
        public void The_last_scroll_position_is_ratio_one()
        {
            // 100줄 문서를 40줄 화면으로 보면 맨 위 줄은 60까지 간다.
            Assert.Equal(1.0, ScrollSync.Compute(60, 100, 40).Ratio);
        }

        [Fact]
        public void The_last_line_is_ratio_one_even_when_scrolled_past_the_end()
        {
            ScrollTarget target = ScrollSync.Compute(99, 100, 40);

            Assert.Equal(99, target.Line);
            Assert.Equal(1.0, target.Ratio);
        }

        [Fact]
        public void The_middle_is_proportional()
        {
            Assert.Equal(0.5, ScrollSync.Compute(30, 100, 40).Ratio);
        }

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(0, 0, 40)]
        [InlineData(0, 1, 40)]
        [InlineData(5, 10, 40)] // 문서가 화면보다 짧다
        [InlineData(0, 10, 10)]
        public void Nothing_to_scroll_gives_ratio_zero_without_dividing_by_zero(int line, int lineCount, int onScreen)
        {
            double ratio = ScrollSync.Compute(line, lineCount, onScreen).Ratio;

            Assert.Equal(0.0, ratio);
        }

        [Fact]
        public void Out_of_range_input_is_clamped()
        {
            Assert.Equal(0, ScrollSync.Compute(-5, 100, 40).Line);
            Assert.Equal(99, ScrollSync.Compute(500, 100, 40).Line);
            Assert.Equal(0, ScrollSync.Compute(3, -1, 40).Line);
            Assert.Equal(0.25, ScrollSync.Compute(25, 100, -3).Ratio);
        }
    }

    /// <summary>ViewerModule이 언제 viewer.scrollTo를 보내는지. Notepad++와 WebView2 없이 가짜 구현으로 돌린다.</summary>
    public class EditorLineTests
    {
        [Theory]
        [InlineData(42, 42)]
        [InlineData(-5, 0)]
        [InlineData(500, 99)]
        public void A_viewer_line_is_used_as_is_within_the_document(int viewerLine, int expected)
        {
            Assert.Equal(expected, ScrollSync.EditorLine(viewerLine, 0.9, 100, 40));
        }

        [Theory]
        [InlineData(0.0, 0)]
        [InlineData(0.5, 30)]
        [InlineData(1.0, 60)]
        [InlineData(7.0, 60)]
        [InlineData(double.NaN, 0)]
        public void Without_a_line_the_ratio_maps_onto_the_scrollable_range(double ratio, int expected)
        {
            Assert.Equal(expected, ScrollSync.EditorLine(null, ratio, 100, 40));
        }

        [Fact]
        public void A_document_shorter_than_the_screen_stays_at_the_top()
        {
            Assert.Equal(0, ScrollSync.EditorLine(null, 1.0, 10, 40));
            Assert.Equal(0, ScrollSync.EditorLine(3, 0.0, 0, 40));
        }
    }

    public class ViewerScrollTests
    {
        private sealed class FakeHost : INppHost
        {
            public DocumentInfo Document = new DocumentInfo("1", @"C:\docs\a.md");
            public string ConfigDirectory => @"C:\config";
            public DocumentInfo GetCurrentDocument() { return Document; }
            public bool IsDarkMode() { return false; }
            public void OpenExternal(string target) { }
            public readonly List<string> OpenedFiles = new List<string>();
            public bool OpenFile(string fullPath, int line) { OpenedFiles.Add(fullPath + ":" + line); return true; }
            public readonly Dictionary<string, EditorFileState> EditorStates = new Dictionary<string, EditorFileState>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Reloaded = new List<string>();
            public readonly List<string> NewDocuments = new List<string>();
            public EditorFileState GetEditorFileState(string fullPath) { EditorFileState state; return EditorStates.TryGetValue(fullPath, out state) ? state : EditorFileState.NotOpen; }
            public bool ReloadFile(string fullPath) { Reloaded.Add(fullPath); return true; }
            public bool OpenNewDocument(string text, string language) { NewDocuments.Add(language + ":" + text); return true; }
        }

        private sealed class FakeEditor : IEditorGateway
        {
            public string Text = "# title\n\nbody\n";
            public int FirstLine;
            public int LineCount = 100;
            public int OnScreen = 40;
            public string GetText() { return Text; }
            public long GetTextLength() { return Text.Length; }
            public int GetLineCount() { return LineCount; }
            public int GetLinesOnScreen() { return OnScreen; }
            public int GetFirstVisibleDocLine() { return FirstLine; }

            /// <summary>에디터가 실제로 갈 수 있는 마지막 줄. 문서 끝에서는 요청한 줄까지 가지 못한다.</summary>
            public int MaxFirstLine = int.MaxValue;
            public readonly List<int> Moves = new List<int>();

            public void SetFirstVisibleDocLine(int line)
            {
                Moves.Add(line);
                FirstLine = Math.Min(line, MaxFirstLine);
            }

            public bool HasSelection() { return false; }
            public string GetSelectedText() { return ""; }
            public string GetLineEnding() { return "\r\n"; }
            public bool InsertText(string text, bool replaceSelection) { return true; }
        }

        private sealed class FakeWeb : IWebBridge
        {
            public readonly List<KeyValuePair<string, JObject>> Posts = new List<KeyValuePair<string, JObject>>();
            private readonly Dictionary<string, Action<JObject>> _handlers = new Dictionary<string, Action<JObject>>();
            public bool IsReady { get; set; } = true;
            public void On(string type, Action<JObject> handler) { _handlers[type] = handler; }

            /// <summary>웹에서 메시지가 온 것처럼 처리기를 부른다.</summary>
            public void Raise(string type, object payload) { _handlers[type](JObject.FromObject(payload)); }

            public void Post(string type, object payload)
            {
                Posts.Add(new KeyValuePair<string, JObject>(type, JObject.FromObject(payload)));
            }

            public List<JObject> Of(string type)
            {
                return Posts.Where(post => post.Key == type).Select(post => post.Value).ToList();
            }
        }

        private sealed class FakePage : IWebPage
        {
            public Task<string> EvaluateAsync(string expression) { return Task.FromResult<string>(null); }
            public Task<bool> PrintToPdfAsync(string path, PdfPrintOptions options) { return Task.FromResult(false); }
        }

        private sealed class FakeSettings : ISettingsStore
        {
            public PluginSettings Current { get; } = new PluginSettings();
            public event Action<PluginSettings> Changed;

            public void Update(Action<PluginSettings> change)
            {
                change(Current);
                Action<PluginSettings> handler = Changed;
                if (handler != null) handler(Current);
            }
        }

        private sealed class FakeClipboard : IClipboardService
        {
            public void SetText(string text) { }
            public void SetHtml(string cfHtml, string plainText) { }
        }

        private sealed class FakeDialogs : IDialogService
        {
            public string ShowSaveFile(string defaultFileName, string initialDirectory, string filter) { return null; }
            public string ShowFolderPicker(string description, string initialDirectory) { return null; }
            public bool Confirm(string message) { return false; }
            public void ShowInfo(string message) { }
            public void ShowError(string message) { }
        }

        private sealed class FakeTimer : IUiTimer
        {
            private Action _callback;

            public void Start(int delayMs, Action callback) { _callback = callback; }
            public void Stop() { _callback = null; }
            public void Dispose() { _callback = null; }

            public void Fire()
            {
                Action callback = _callback;
                _callback = null;
                if (callback != null) callback();
            }
        }

        private sealed class FakeUi : IUiDispatcher
        {
            public readonly FakeTimer Timer = new FakeTimer();
            public void Post(Action action) { action(); }
            public IUiTimer CreateTimer() { return Timer; }
        }

        private readonly FakeHost _host = new FakeHost();
        private readonly FakeEditor _editor = new FakeEditor();
        private readonly FakeWeb _web = new FakeWeb();
        private readonly FakeSettings _settings = new FakeSettings();
        private readonly FakeUi _ui = new FakeUi();
        private readonly ViewerModule _module;

        public ViewerScrollTests()
        {
            // 변환을 그 자리에서 돌려서 타이머만 터뜨리면 결과가 전달되게 한다.
            _module = new ViewerModule(action => action());
            _module.Initialize(new ModuleContext(
                _host, _editor, _web, new FakePage(), _settings, new FakeClipboard(), new FakeDialogs(), _ui));
        }

        /// <summary>패널을 열고 첫 렌더링까지 마친다.</summary>
        private void OpenAndRender()
        {
            _module.OnPanelVisibilityChanged(true);
            _ui.Timer.Fire();
        }

        private void Scroll(int line)
        {
            _editor.FirstLine = line;
            _module.OnNotification(new NppNotification(NppNotificationKind.VerticalScroll));
        }

        /// <summary>뷰어를 스크롤한다. 에디터가 따라 움직이면 Notepad++처럼 스크롤 알림도 보낸다.</summary>
        private void ScrollViewer(int? line, double ratio = 0.0)
        {
            int moves = _editor.Moves.Count;
            _web.Raise("viewer.scrolled", new { line, ratio });
            if (_editor.Moves.Count > moves)
            {
                _module.OnNotification(new NppNotification(NppNotificationKind.VerticalScroll));
            }
        }

        [Fact]
        public void Scrolling_the_viewer_moves_the_editor_and_is_not_echoed_back()
        {
            OpenAndRender();

            ScrollViewer(42);

            Assert.Equal(new[] { 42 }, _editor.Moves);
            Assert.Empty(_web.Of("viewer.scrollTo"));
        }

        [Fact]
        public void After_the_viewer_moved_the_editor_scrolling_the_editor_still_works()
        {
            OpenAndRender();
            ScrollViewer(42);

            Scroll(50);

            Assert.Equal(50, (int)Assert.Single(_web.Of("viewer.scrollTo"))["line"]);
        }

        [Fact]
        public void When_the_editor_cannot_go_as_far_as_the_viewer_nothing_is_echoed_back()
        {
            OpenAndRender();
            _editor.MaxFirstLine = 60;

            ScrollViewer(95);

            Assert.Equal(60, _editor.FirstLine);
            Assert.Empty(_web.Of("viewer.scrollTo"));
        }

        [Fact]
        public void A_viewer_without_line_numbers_moves_the_editor_by_ratio()
        {
            OpenAndRender();

            ScrollViewer(null, 0.5);

            // 100줄, 화면에 40줄: 맨 위 줄이 움직이는 범위는 0~60이다.
            Assert.Equal(new[] { 30 }, _editor.Moves);
        }

        [Fact]
        public void Scrolling_the_viewer_does_nothing_when_scroll_sync_is_off()
        {
            _settings.Update(settings => settings.SyncScroll = false);
            OpenAndRender();

            ScrollViewer(42);

            Assert.Empty(_editor.Moves);
        }

        [Fact]
        public void Scrolling_the_viewer_does_nothing_before_the_first_render_or_while_hidden()
        {
            _module.OnPanelVisibilityChanged(true);
            ScrollViewer(42);   // 아직 그려진 것이 없다.

            _ui.Timer.Fire();
            _module.OnPanelVisibilityChanged(false);
            ScrollViewer(42);

            Assert.Empty(_editor.Moves);
        }

        [Fact]
        public void The_viewer_reporting_the_line_the_editor_is_already_on_moves_nothing()
        {
            _editor.FirstLine = 30;
            OpenAndRender();

            ScrollViewer(30);

            Assert.Empty(_editor.Moves);
        }

        [Fact]
        public void A_render_carries_the_editor_position()
        {
            _editor.FirstLine = 30;

            OpenAndRender();

            JObject render = Assert.Single(_web.Of("viewer.render"));
            Assert.Equal(30, (int)render["scroll"]["line"]);
            Assert.Equal(0.5, (double)render["scroll"]["ratio"]);
            Assert.Equal(100, (int)render["scroll"]["lineCount"]);
        }

        [Fact]
        public void Scrolling_the_editor_posts_the_new_line()
        {
            OpenAndRender();

            Scroll(12);

            JObject scroll = Assert.Single(_web.Of("viewer.scrollTo"));
            Assert.Equal(12, (int)scroll["line"]);
            Assert.Equal(100, (int)scroll["lineCount"]);
        }

        [Fact]
        public void The_same_line_is_not_posted_twice()
        {
            OpenAndRender();

            Scroll(12);
            Scroll(12);
            Scroll(13);

            Assert.Equal(2, _web.Of("viewer.scrollTo").Count);
        }

        [Fact]
        public void Nothing_is_posted_when_scroll_sync_is_off()
        {
            _settings.Current.SyncScroll = false;
            OpenAndRender();

            Scroll(12);

            Assert.Empty(_web.Of("viewer.scrollTo"));
            Assert.Equal(JTokenType.Null, Assert.Single(_web.Of("viewer.render"))["scroll"].Type);
        }

        [Fact]
        public void Nothing_is_posted_while_the_panel_is_hidden()
        {
            Scroll(12);

            Assert.Empty(_web.Posts);
        }

        [Fact]
        public void Nothing_is_posted_before_the_first_render()
        {
            _module.OnPanelVisibilityChanged(true);

            Scroll(12);

            Assert.Empty(_web.Of("viewer.scrollTo"));
        }

        [Fact]
        public void Scrolling_waits_for_the_new_document_after_a_switch()
        {
            OpenAndRender();

            _host.Document = new DocumentInfo("2", @"C:\docs\b.md");
            _module.OnNotification(new NppNotification(NppNotificationKind.BufferActivated, "2"));
            Scroll(40);
            Assert.Empty(_web.Of("viewer.scrollTo"));

            _ui.Timer.Fire();

            // 새 문서의 위치는 본문과 함께 간다.
            JObject render = _web.Of("viewer.render").Last();
            Assert.Equal("2", (string)render["docKey"]);
            Assert.Equal(40, (int)render["scroll"]["line"]);

            Scroll(41);
            Assert.Single(_web.Of("viewer.scrollTo"));
        }

        [Fact]
        public void A_filtered_document_stops_scroll_messages()
        {
            _settings.Current.FileExtensions = "md";
            OpenAndRender();

            _host.Document = new DocumentInfo("2", @"C:\docs\b.txt");
            _module.OnNotification(new NppNotification(NppNotificationKind.BufferActivated, "2"));
            _ui.Timer.Fire();
            Scroll(40);

            Assert.Single(_web.Of("viewer.notice"));
            Assert.Empty(_web.Of("viewer.scrollTo"));
        }

        [Fact]
        public void Turning_scroll_sync_on_posts_the_current_line()
        {
            _settings.Current.SyncScroll = false;
            OpenAndRender();
            _editor.FirstLine = 25;

            _settings.Current.SyncScroll = true;
            _module.OnSettingsChanged(_settings.Current);

            Assert.Equal(25, (int)Assert.Single(_web.Of("viewer.scrollTo"))["line"]);
        }

        [Fact]
        public void Reopening_the_panel_posts_the_current_line()
        {
            OpenAndRender();
            _module.OnPanelVisibilityChanged(false);
            _editor.FirstLine = 50;

            _module.OnPanelVisibilityChanged(true);

            Assert.Equal(50, (int)Assert.Single(_web.Of("viewer.scrollTo"))["line"]);
        }
    }
}
