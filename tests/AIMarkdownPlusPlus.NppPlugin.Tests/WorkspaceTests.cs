using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Chat;
using AIMarkdownPlusPlus.Core.Workspace;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.NppAdapters;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    /// <summary>테스트마다 쓰는 임시 폴더.</summary>
    public abstract class TempFolderTests : IDisposable
    {
        protected readonly string Temp;

        protected TempFolderTests()
        {
            Temp = Path.Combine(Path.GetTempPath(), "aimdpp-ws-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Temp);
        }

        public void Dispose()
        {
            try
            {
                // 정션은 대상을 지우지 않고 링크만 지워야 한다. Directory.Delete(recursive)는 정션을 따라가지 않는다.
                foreach (string hidden in Directory.GetFileSystemEntries(Temp, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(hidden, File.GetAttributes(hidden) & ~(FileAttributes.Hidden | FileAttributes.ReadOnly));
                }
                Directory.Delete(Temp, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        protected string MakeFolder(params string[] parts)
        {
            string path = Path.Combine(new[] { Temp }.Concat(parts).ToArray());
            Directory.CreateDirectory(path);
            return path;
        }

        protected static void MakeFile(string folder, string name)
        {
            File.WriteAllText(Path.Combine(folder, name), "x");
        }

        /// <summary>정션을 만든다. 만들 수 없는 환경이면 false.</summary>
        protected static bool TryMakeJunction(string link, string target)
        {
            var start = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (Process process = Process.Start(start))
            {
                process.WaitForExit(10000);
                return process.HasExited && process.ExitCode == 0 && Directory.Exists(link);
            }
        }
    }

    /// <summary>작업 폴더 경로 규칙. Design Ref: workspace-chat §3.4, §8.2의 7~12</summary>
    public sealed class WorkspacePathTests : TempFolderTests
    {
        private static WorkspacePath Create(string path)
        {
            WorkspacePath workspace;
            string reason;
            Assert.True(WorkspacePath.TryCreate(path, out workspace, out reason), reason);
            return workspace;
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("notes")]
        [InlineData(@"..\notes")]
        [InlineData(@"\notes")]
        [InlineData("C:")]
        [InlineData(@"C:\")]
        [InlineData("C:/")]
        [InlineData(@"C:notes")]
        [InlineData(@"\\server\share\notes")]
        [InlineData("//server/share/notes")]
        [InlineData(@"\\?\C:\notes")]
        [InlineData(@"C:\notes\a<b")]
        [InlineData(@"C:\notes\a|b")]
        [InlineData(@"C:\notes\*")]
        [InlineData(@"C:\notes\what?")]
        [InlineData(@"C:\notes\a:b")]
        [InlineData("file:///C:/notes")]
        [InlineData(@"C:\notes\..\..")]
        public void Paths_that_cannot_be_a_work_folder_are_rejected_with_a_reason(string path)
        {
            WorkspacePath workspace;
            string reason;

            Assert.False(WorkspacePath.TryCreate(path, out workspace, out reason));
            Assert.Null(workspace);
            Assert.False(string.IsNullOrWhiteSpace(reason));
        }

        [Fact]
        public void The_user_profile_folder_itself_is_rejected_but_a_folder_inside_it_is_not()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            WorkspacePath workspace;
            string reason;

            Assert.False(WorkspacePath.TryCreate(profile, out workspace, out reason));
            Assert.False(WorkspacePath.TryCreate(profile.ToUpperInvariant() + "\\", out workspace, out reason));
            Assert.True(WorkspacePath.TryCreate(Path.Combine(profile, "Documents"), out workspace, out reason));
        }

        [Theory]
        [InlineData(@"C:\work\notes\")]
        [InlineData("C:/work/notes")]
        [InlineData(@"C:\work\.\notes")]
        [InlineData(@"C:\work\other\..\notes\\")]
        [InlineData(@"  C:\work\notes  ")]
        public void Equivalent_spellings_normalize_to_the_same_root(string path)
        {
            WorkspacePath workspace = Create(path);

            Assert.Equal(@"C:\work\notes", workspace.Root);
            Assert.Equal("notes", workspace.Name);
        }

        [Theory]
        [InlineData("a.md", @"C:\work\notes\a.md")]
        [InlineData(@"sub\b.md", @"C:\work\notes\sub\b.md")]
        [InlineData("sub/b.md", @"C:\work\notes\sub\b.md")]
        [InlineData(@"sub\..\a.md", @"C:\work\notes\a.md")]
        [InlineData(@"C:\work\notes\a.md", @"C:\work\notes\a.md")]
        [InlineData(@"c:\WORK\Notes\Sub\b.md", @"c:\WORK\Notes\Sub\b.md")]
        [InlineData(@"C:\work\notes", @"C:\work\notes")]
        [InlineData(@"C:\work\notes\", @"C:\work\notes")]
        public void Paths_inside_the_folder_resolve(string path, string expected)
        {
            string full;

            Assert.True(Create(@"C:\work\notes").TryResolve(path, out full));
            Assert.Equal(expected, full);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(@"..\outside.md")]
        [InlineData(@"sub\..\..\outside.md")]
        [InlineData(@"C:\work\notes2\a.md")]
        [InlineData(@"C:\work\notesX")]
        [InlineData(@"C:\work")]
        [InlineData(@"D:\work\notes\a.md")]
        [InlineData(@"\\server\share\a.md")]
        [InlineData(@"\\?\C:\work\notes\a.md")]
        [InlineData("file:///C:/work/notes/a.md")]
        [InlineData(@"\work\notes\a.md")]
        [InlineData(@"C:a.md")]
        [InlineData(@"a.md:stream")]
        [InlineData("a*.md")]
        public void Paths_outside_the_folder_do_not_resolve(string path)
        {
            string full;

            Assert.False(Create(@"C:\work\notes").TryResolve(path, out full));
            Assert.Null(full);
        }

        [Fact]
        public void A_path_through_a_junction_does_not_resolve()
        {
            string root = MakeFolder("root");
            string outside = MakeFolder("outside");
            MakeFile(outside, "secret.md");
            MakeFolder("root", "real");
            if (!TryMakeJunction(Path.Combine(root, "link"), outside)) return;   // 정션을 만들 수 없는 환경

            WorkspacePath workspace = Create(root);
            string full;

            Assert.False(workspace.TryResolve(@"link\secret.md", out full));
            Assert.False(workspace.TryResolve("link", out full));
            Assert.True(workspace.TryResolve(@"real\new.md", out full));
        }

        [Fact]
        public void Relative_paths_use_forward_slashes()
        {
            WorkspacePath workspace = Create(@"C:\work\notes");

            Assert.Equal("sub/b.md", workspace.ToRelative(@"C:\work\notes\sub\b.md"));
            Assert.Equal("a.md", workspace.ToRelative(@"c:\WORK\notes\a.md"));
            Assert.Equal("", workspace.ToRelative(@"C:\work\notes"));
            Assert.Equal(@"C:\work\notes2\a.md", workspace.ToRelative(@"C:\work\notes2\a.md"));
        }

        [Fact]
        public void Exists_follows_the_file_system()
        {
            string folder = MakeFolder("here");
            WorkspacePath workspace = Create(folder);

            Assert.True(workspace.Exists());
            Directory.Delete(folder);
            Assert.False(workspace.Exists());
        }
    }

    /// <summary>파일 세기. Design Ref: workspace-chat §3.4, §8.2의 13~16</summary>
    public sealed class WorkspaceScannerTests : TempFolderTests
    {
        private string MakeSample()
        {
            string root = MakeFolder("sample");
            MakeFile(root, "a.md");
            MakeFile(root, "b.MD");
            MakeFile(root, "c.txt");
            MakeFile(root, "picture.png");

            string sub = MakeFolder("sample", "sub");
            MakeFile(sub, "d.markdown");
            MakeFile(sub, "photo.png");

            string git = MakeFolder("sample", ".git");
            MakeFile(git, "config");
            MakeFile(git, "notes.md");

            string hidden = MakeFolder("sample", "cache");
            MakeFile(hidden, "e.md");
            File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);

            MakeFile(root, "hidden.md");
            File.SetAttributes(Path.Combine(root, "hidden.md"), FileAttributes.Hidden);
            return root;
        }

        [Fact]
        public void Counts_files_and_documents_and_skips_dot_folders_and_hidden_items()
        {
            WorkspaceSummary summary = WorkspaceScanner.Scan(MakeSample(), CancellationToken.None);

            Assert.True(summary.Exists);
            Assert.Equal(6, summary.FileCount);
            Assert.Equal(4, summary.DocumentCount);
            Assert.False(summary.Truncated);
            Assert.Equal(0, summary.SkippedFolders);
        }

        [Fact]
        public void Stops_at_the_file_limit()
        {
            string root = MakeFolder("many");
            for (int i = 0; i < 10; i++) MakeFile(root, "f" + i + ".md");

            WorkspaceSummary summary = WorkspaceScanner.Scan(root, CancellationToken.None, 3);

            Assert.True(summary.Truncated);
            Assert.Equal(3, summary.FileCount);
        }

        [Fact]
        public void Exactly_the_limit_is_not_truncated()
        {
            string root = MakeFolder("exact");
            for (int i = 0; i < 3; i++) MakeFile(root, "f" + i + ".md");

            Assert.False(WorkspaceScanner.Scan(root, CancellationToken.None, 3).Truncated);
        }

        [Fact]
        public void Stops_at_the_time_limit()
        {
            string root = MakeFolder("slow");
            MakeFile(MakeFolder("slow", "sub"), "a.md");

            WorkspaceSummary summary = WorkspaceScanner.Scan(root, CancellationToken.None, 100, TimeSpan.FromTicks(-1));

            Assert.True(summary.Exists);
            Assert.True(summary.Truncated);
        }

        [Fact]
        public void Cancellation_throws_instead_of_returning_a_partial_count()
        {
            var cancelled = new CancellationTokenSource();
            cancelled.Cancel();

            Assert.Throws<OperationCanceledException>(() => WorkspaceScanner.Scan(MakeSample(), cancelled.Token));
        }

        [Fact]
        public void A_folder_that_does_not_exist_is_reported_as_missing()
        {
            WorkspaceSummary summary = WorkspaceScanner.Scan(Path.Combine(Temp, "nope"), CancellationToken.None);

            Assert.False(summary.Exists);
            Assert.Equal(0, summary.FileCount);
            Assert.False(WorkspaceScanner.Scan("", CancellationToken.None).Exists);
        }

        [Fact]
        public void Junctions_are_not_followed()
        {
            string root = MakeFolder("linked");
            MakeFile(root, "a.md");
            string outside = MakeFolder("elsewhere");
            MakeFile(outside, "b.md");
            if (!TryMakeJunction(Path.Combine(root, "link"), outside)) return;

            Assert.Equal(1, WorkspaceScanner.Scan(root, CancellationToken.None).FileCount);
        }

        [Theory]
        [InlineData("a.md", true)]
        [InlineData("A.MARKDOWN", true)]
        [InlineData("notes.txt", true)]
        [InlineData("schema.SQL", true)]
        [InlineData("a.mdx", false)]
        [InlineData("md", false)]
        [InlineData("a.png", false)]
        public void Documents_are_recognized_by_extension(string name, bool expected)
        {
            Assert.Equal(expected, WorkspaceScanner.IsDocument(name));
        }

        [Fact]
        public void Documents_are_counted_with_the_extensions_given()
        {
            string root = MakeFolder("typed");
            MakeFile(root, "a.md");
            MakeFile(root, "b.sql");
            MakeFile(root, "c.csv");

            Assert.Equal(2, WorkspaceScanner.Scan(root, CancellationToken.None).DocumentCount);
            Assert.Equal(1, WorkspaceScanner.Scan(root, CancellationToken.None, types: AIMarkdownPlusPlus.Core.Tasks.ToolFileTypes.Parse("csv")).DocumentCount);
        }
    }

    /// <summary>작업 폴더 지정 흐름. Design Ref: workspace-chat §4.5, §8.2의 22~24</summary>
    public sealed class WorkspaceControllerTests : TempFolderTests
    {
        private sealed class FakeHost : INppHost
        {
            public DocumentInfo Document = new DocumentInfo("1", "new 1");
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
            public string GetText() { return ""; }
            public long GetTextLength() { return 0; }
            public int GetLineCount() { return 1; }
            public int GetLinesOnScreen() { return 40; }
            public int GetFirstVisibleDocLine() { return 0; }
            public void SetFirstVisibleDocLine(int line) { }
            public bool HasSelection() { return false; }
            public string GetSelectedText() { return ""; }
            public string GetLineEnding() { return "\r\n"; }
            public bool InsertText(string text, bool replaceSelection) { return true; }
        }

        private sealed class FakeWeb : IWebBridge
        {
            private readonly List<string> _events;
            public readonly List<KeyValuePair<string, JObject>> Posts = new List<KeyValuePair<string, JObject>>();

            public FakeWeb(List<string> events) { _events = events; }

            public bool IsReady { get; set; } = true;
            public void On(string type, Action<JObject> handler) { }

            public void Post(string type, object payload)
            {
                _events.Add("post:" + type);
                Posts.Add(new KeyValuePair<string, JObject>(type, JObject.FromObject(payload)));
            }

            public JObject Last(string type) { return Posts.Last(post => post.Key == type).Value; }
            public int Count(string type) { return Posts.Count(post => post.Key == type); }
        }

        private sealed class FakePage : IWebPage
        {
            public Task<string> EvaluateAsync(string expression) { return Task.FromResult("null"); }
            public Task<bool> PrintToPdfAsync(string path, PdfPrintOptions options) { return Task.FromResult(false); }
        }

        private sealed class FakeClipboard : IClipboardService
        {
            public void SetText(string text) { }
            public void SetHtml(string cfHtml, string plainText) { }
        }

        private sealed class FakeDialogs : IDialogService
        {
            public string FolderToPick;
            public string AskedInitialDirectory;
            public bool ConfirmAnswer = true;
            public readonly List<string> Confirms = new List<string>();
            public readonly List<string> Infos = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public string ShowSaveFile(string defaultFileName, string initialDirectory, string filter) { return null; }

            public string ShowFolderPicker(string description, string initialDirectory)
            {
                AskedInitialDirectory = initialDirectory;
                return FolderToPick;
            }

            public bool Confirm(string message)
            {
                Confirms.Add(message);
                return ConfirmAnswer;
            }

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

        private sealed class FakeFolderPanel : IFolderPanel
        {
            private readonly List<string> _events;
            public bool Result = true;
            public readonly List<string> Opened = new List<string>();

            public FakeFolderPanel(List<string> events) { _events = events; }

            public bool Open(string directory)
            {
                _events.Add("open");
                Opened.Add(directory);
                return Result;
            }
        }

        private readonly List<string> _events = new List<string>();
        private readonly FakeHost _host = new FakeHost();
        private readonly FakeDialogs _dialogs = new FakeDialogs();
        private readonly FakeWeb _web;
        private readonly FakeFolderPanel _folderPanel;
        private readonly JsonSettingsStore _settings;
        private readonly string _folder;
        private Func<string, CancellationToken, WorkspaceSummary> _scan;

        public WorkspaceControllerTests()
        {
            _web = new FakeWeb(_events);
            _folderPanel = new FakeFolderPanel(_events);
            _settings = new JsonSettingsStore(MakeFolder("config"));
            _settings.Changed += settings => _events.Add("save");

            _folder = MakeFolder("notes");
            MakeFile(_folder, "a.md");
            MakeFile(_folder, "b.txt");
            MakeFile(_folder, "c.png");
        }

        private WorkspaceController NewController()
        {
            var context = new ModuleContext(
                _host, new FakeEditor(), _web, new FakePage(), _settings, new FakeClipboard(), _dialogs, new FakeUi(),
                null, null, _folderPanel);

            // 파일 세기를 그 자리에서 돌린다. 테스트가 기다릴 필요가 없다.
            var controller = new WorkspaceController(context, action => action(), _scan);
            _settings.Changed += controller.OnSettingsChanged;
            return controller;
        }

        [Fact]
        public void Picking_a_folder_saves_it_then_opens_the_folder_panel_then_tells_the_chat_panel()
        {
            _dialogs.FolderToPick = _folder;

            NewController().Pick();

            Assert.Equal(new[] { "save", "open", "post:chat.workspace" }, _events);
            Assert.Equal(_folder, _settings.Current.WorkFolder);
            Assert.Equal(new[] { _folder }, _folderPanel.Opened);

            JObject state = _web.Last("chat.workspace");
            Assert.Equal("ok", (string)state["state"]);
            Assert.Equal("notes", (string)state["name"]);
            Assert.Equal(_folder, (string)state["path"]);
            Assert.Equal(3, (int)state["fileCount"]);
            Assert.Equal(2, (int)state["documentCount"]);
            Assert.False((bool)state["scanning"]);
            Assert.False((bool)state["truncated"]);
        }

        [Fact]
        public void Changing_the_AI_extensions_counts_the_documents_again()
        {
            _dialogs.FolderToPick = _folder;
            NewController().Pick();
            Assert.Equal(2, (int)_web.Last("chat.workspace")["documentCount"]);

            _settings.Update(settings => settings.ToolFileExtensions = "png");

            Assert.Equal(1, (int)_web.Last("chat.workspace")["documentCount"]);
        }

        [Fact]
        public void The_saved_folder_survives_a_restart()
        {
            _dialogs.FolderToPick = _folder;
            NewController().Pick();

            var reloaded = new JsonSettingsStore(Path.Combine(Temp, "config"));

            Assert.Equal(_folder, reloaded.Current.WorkFolder);
        }

        [Fact]
        public void When_the_folder_panel_cannot_be_opened_the_folder_is_still_saved_and_a_notice_is_shown()
        {
            _dialogs.FolderToPick = _folder;
            _folderPanel.Result = false;

            NewController().Pick();

            Assert.Equal(_folder, _settings.Current.WorkFolder);
            Assert.Equal("ok", (string)_web.Last("chat.workspace")["state"]);
            Assert.Contains("폴더를 작업 영역으로", (string)_web.Last("chat.notice")["text"]);
        }

        [Fact]
        public void A_configured_folder_that_is_gone_is_shown_as_missing_and_the_setting_is_kept()
        {
            string gone = Path.Combine(Temp, "gone");
            _settings.Update(settings => settings.WorkFolder = gone);
            _events.Clear();

            NewController().Refresh();

            JObject state = _web.Last("chat.workspace");
            Assert.Equal("missing", (string)state["state"]);
            Assert.Equal(gone, (string)state["path"]);
            Assert.Equal(gone, _settings.Current.WorkFolder);
            Assert.Empty(_folderPanel.Opened);
        }

        [Fact]
        public void Starting_with_a_configured_folder_counts_it_but_does_not_touch_the_folder_panel()
        {
            _settings.Update(settings => settings.WorkFolder = _folder);
            _events.Clear();

            NewController().Refresh();

            // 세는 중 → 결과. 폴더 창은 Notepad++가 스스로 되돌리므로 열지 않는다.
            Assert.Equal(new[] { "post:chat.workspace", "post:chat.workspace" }, _events);
            Assert.True((bool)_web.Posts[0].Value["scanning"]);
            Assert.Equal(JTokenType.Null, _web.Posts[0].Value["documentCount"].Type);
            Assert.Equal(2, (int)_web.Last("chat.workspace")["documentCount"]);
        }

        [Fact]
        public void Without_a_folder_the_state_is_none()
        {
            NewController().Refresh();

            JObject state = _web.Last("chat.workspace");
            Assert.Equal("none", (string)state["state"]);
            Assert.Equal(JTokenType.Null, state["path"].Type);
        }

        [Fact]
        public void Nothing_is_posted_while_the_chat_panel_is_closed()
        {
            _dialogs.FolderToPick = _folder;
            _web.IsReady = false;

            NewController().Pick();

            Assert.Equal(_folder, _settings.Current.WorkFolder);
            Assert.Empty(_web.Posts);
        }

        [Fact]
        public void Cancelling_the_picker_changes_nothing()
        {
            _dialogs.FolderToPick = null;

            NewController().Pick();

            Assert.Empty(_events);
            Assert.Equal("", _settings.Current.WorkFolder);
        }

        [Fact]
        public void An_unusable_folder_is_explained_and_not_saved()
        {
            _dialogs.FolderToPick = @"C:\";

            NewController().Pick();

            Assert.Single(_dialogs.Errors);
            Assert.Empty(_events);
            Assert.Equal("", _settings.Current.WorkFolder);
        }

        [Fact]
        public void A_very_large_folder_asks_first_and_declining_keeps_the_old_folder()
        {
            _scan = (root, cancellation) => new WorkspaceSummary(true, 20000, 100, true, 0);
            _dialogs.FolderToPick = _folder;
            _dialogs.ConfirmAnswer = false;

            NewController().Pick();

            Assert.Single(_dialogs.Confirms);
            Assert.Equal("", _settings.Current.WorkFolder);
            Assert.Empty(_folderPanel.Opened);
        }

        [Fact]
        public void A_very_large_folder_is_accepted_after_confirmation_and_shown_as_truncated()
        {
            _scan = (root, cancellation) => new WorkspaceSummary(true, 20000, 100, true, 0);
            _dialogs.FolderToPick = _folder;

            NewController().Pick();

            Assert.Equal(_folder, _settings.Current.WorkFolder);
            Assert.True((bool)_web.Last("chat.workspace")["truncated"]);
        }

        [Fact]
        public void When_counting_fails_the_folder_is_still_set_without_numbers()
        {
            _scan = (root, cancellation) => { throw new IOException("boom"); };
            _dialogs.FolderToPick = _folder;

            NewController().Pick();

            JObject state = _web.Last("chat.workspace");
            Assert.Equal(_folder, _settings.Current.WorkFolder);
            Assert.Equal("ok", (string)state["state"]);
            Assert.Equal(JTokenType.Null, state["documentCount"].Type);
        }

        [Fact]
        public void Using_the_current_document_folder_skips_the_picker()
        {
            _host.Document = new DocumentInfo("1", Path.Combine(_folder, "a.md"));

            NewController().UseCurrentFolder();

            Assert.Equal(_folder, _settings.Current.WorkFolder);
            Assert.Null(_dialogs.AskedInitialDirectory);
        }

        [Fact]
        public void An_unsaved_document_has_no_folder_to_use()
        {
            NewController().UseCurrentFolder();

            Assert.Single(_dialogs.Infos);
            Assert.Equal("", _settings.Current.WorkFolder);
        }

        [Fact]
        public void The_picker_starts_in_the_work_folder_or_else_in_the_document_folder()
        {
            string other = MakeFolder("other");
            _host.Document = new DocumentInfo("1", Path.Combine(other, "x.md"));
            _dialogs.FolderToPick = _folder;
            WorkspaceController controller = NewController();

            controller.Pick();
            Assert.Equal(other, _dialogs.AskedInitialDirectory);

            controller.Pick();
            Assert.Equal(_folder, _dialogs.AskedInitialDirectory);
        }

        [Fact]
        public void Changing_to_another_folder_mentions_that_the_old_one_stays_in_the_folder_panel()
        {
            string other = MakeFolder("other");
            _dialogs.FolderToPick = _folder;
            WorkspaceController controller = NewController();
            controller.Pick();
            Assert.Equal(0, _web.Count("chat.notice"));

            _dialogs.FolderToPick = other;
            controller.Pick();

            Assert.Equal(other, _settings.Current.WorkFolder);
            Assert.Equal(new[] { _folder, other }, _folderPanel.Opened);
            Assert.Contains("이전 작업 폴더", (string)_web.Last("chat.notice")["text"]);
        }

        [Fact]
        public void A_folder_set_in_the_settings_dialog_is_opened_and_shown()
        {
            _settings.Update(settings => settings.AiEnabled = true);
            WorkspaceController controller = NewController();

            _settings.Update(settings => settings.WorkFolder = _folder);

            Assert.Equal(_folder, controller.Current.Root);
            Assert.Equal(new[] { _folder }, _folderPanel.Opened);
            Assert.Equal(2, (int)_web.Last("chat.workspace")["documentCount"]);
        }

        [Fact]
        public void Changed_is_raised_once_for_each_new_folder()
        {
            // 대화 기록은 이 알림으로 작업 폴더의 것으로 바뀐다. Design Ref: workspace-chat §14.7 기록
            _settings.Update(settings => settings.AiEnabled = true);
            WorkspaceController controller = NewController();
            var seen = new List<string>();
            controller.Changed += workspace => seen.Add(workspace == null ? null : workspace.Root);

            _dialogs.FolderToPick = _folder;
            controller.Pick();
            controller.Pick();                                                     // 같은 폴더
            _settings.Update(settings => settings.WorkFolder = _folder + "\\");    // 같은 폴더, 다른 모양
            _settings.Update(settings => settings.WorkFolder = "");

            Assert.Equal(new[] { _folder, null }, seen);
        }

        [Theory]
        [InlineData(@"{0}\")]
        [InlineData(@"{0}\.")]
        [InlineData("{0}/")]
        public void A_folder_written_differently_in_settings_is_still_the_same_folder(string format)
        {
            // 설정 창은 적은 글자 그대로 저장한다. 끝에 '\'가 붙어도 같은 폴더로 알아봐야 한다.
            _settings.Update(settings => settings.AiEnabled = true);
            WorkspaceController controller = NewController();

            _settings.Update(settings => settings.WorkFolder = string.Format(format, _folder));
            _settings.Update(settings => settings.SyncScroll = !settings.SyncScroll);
            _settings.Update(settings => settings.SyncScroll = !settings.SyncScroll);

            Assert.Equal(_folder, controller.Current.Root);
            Assert.Equal(new[] { _folder }, _folderPanel.Opened);
            Assert.Equal(0, _web.Count("chat.notice"));
        }

        [Fact]
        public void A_folder_set_in_settings_while_ai_is_off_does_not_open_the_folder_panel()
        {
            WorkspaceController controller = NewController();

            _settings.Update(settings => settings.WorkFolder = _folder);

            Assert.Equal(_folder, controller.Current.Root);
            Assert.Empty(_folderPanel.Opened);
        }

        [Fact]
        public void Opening_the_chat_panel_while_a_choice_is_being_counted_does_not_drop_the_choice()
        {
            var held = new List<Action>();
            var context = new ModuleContext(
                _host, new FakeEditor(), _web, new FakePage(), _settings, new FakeClipboard(), _dialogs, new FakeUi(),
                null, null, _folderPanel);
            var controller = new WorkspaceController(context, held.Add);

            _dialogs.FolderToPick = _folder;
            controller.Pick();
            controller.Refresh();   // 세는 동안 채팅 패널이 열렸다.

            Assert.Single(held);
            held[0]();

            Assert.Equal(_folder, _settings.Current.WorkFolder);
            Assert.Equal(new[] { _folder }, _folderPanel.Opened);
            Assert.Equal("ok", (string)_web.Last("chat.workspace")["state"]);
        }

        [Fact]
        public void A_notice_that_could_not_be_shown_is_shown_when_the_chat_panel_opens()
        {
            _dialogs.FolderToPick = _folder;
            _folderPanel.Result = false;
            _web.IsReady = false;
            WorkspaceController controller = NewController();

            controller.Pick();
            Assert.Empty(_web.Posts);

            _web.IsReady = true;
            controller.Refresh();
            controller.Refresh();

            Assert.Equal(1, _web.Count("chat.notice"));
            Assert.Contains("폴더를 작업 영역으로", (string)_web.Last("chat.notice")["text"]);
        }

        [Fact]
        public void Clearing_the_folder_in_settings_goes_back_to_none()
        {
            _dialogs.FolderToPick = _folder;
            WorkspaceController controller = NewController();
            controller.Pick();

            _settings.Update(settings => settings.WorkFolder = "");

            Assert.Null(controller.Current);
            Assert.Equal("none", (string)_web.Last("chat.workspace")["state"]);
        }

        [Fact]
        public void An_unusable_value_in_the_settings_file_is_shown_as_missing()
        {
            _settings.Update(settings => settings.WorkFolder = @"\\server\share");

            WorkspaceController controller = NewController();
            controller.Refresh();

            Assert.Null(controller.Current);
            Assert.Equal("missing", (string)_web.Last("chat.workspace")["state"]);
        }

        [Fact]
        public void Reveal_opens_the_folder_panel_again()
        {
            _dialogs.FolderToPick = _folder;
            WorkspaceController controller = NewController();
            controller.Pick();

            controller.Reveal();

            Assert.Equal(new[] { _folder, _folder }, _folderPanel.Opened);
        }

        [Fact]
        public void A_late_count_for_a_folder_that_was_replaced_is_ignored()
        {
            // 첫 번째 세기는 붙잡아 두고, 그 사이 다른 폴더를 고른다.
            string other = MakeFolder("other");
            var held = new List<Action>();
            var context = new ModuleContext(
                _host, new FakeEditor(), _web, new FakePage(), _settings, new FakeClipboard(), _dialogs, new FakeUi(),
                null, null, _folderPanel);
            var controller = new WorkspaceController(context, held.Add);

            _dialogs.FolderToPick = _folder;
            controller.Pick();
            _dialogs.FolderToPick = other;
            controller.Pick();

            held[0]();   // 취소된 세기. 결과가 나오지 않아야 한다.
            Assert.Equal("", _settings.Current.WorkFolder);

            held[1]();
            Assert.Equal(other, _settings.Current.WorkFolder);
            Assert.Equal(new[] { other }, _folderPanel.Opened);
        }
    }

    /// <summary>폴더 창에 보내는 끌어다 놓기 데이터와 Notepad++ 설정 읽기. Design Ref: workspace-chat §4.5</summary>
    public sealed class NppFolderPanelTests : TempFolderTests
    {
        [Fact]
        public void Drop_data_is_a_header_then_one_wide_path_then_two_nulls()
        {
            byte[] data = NppFolderPanel.BuildDropData(@"C:\노트", 30, 40);

            Assert.Equal(20, BitConverter.ToInt32(data, 0));
            Assert.Equal(30, BitConverter.ToInt32(data, 4));
            Assert.Equal(40, BitConverter.ToInt32(data, 8));
            Assert.Equal(0, BitConverter.ToInt32(data, 12));
            Assert.Equal(1, BitConverter.ToInt32(data, 16));
            Assert.Equal(@"C:\노트" + "\0\0", Encoding.Unicode.GetString(data, 20, data.Length - 20));
        }

        [Theory]
        [InlineData("<GUIConfig name=\"MISC\" isFolderDroppedOpenFiles=\"no\" other=\"1\" />", true)]
        [InlineData("<GUIConfig name=\"MISC\" isFolderDroppedOpenFiles=\"yes\" />", false)]
        [InlineData("<GUIConfig name=\"MISC\" other=\"1\" />", false)]
        [InlineData("", false)]
        public void The_drop_is_sent_only_when_the_preference_is_known_to_be_off(string xml, bool expected)
        {
            string file = Path.Combine(Temp, "config.xml");
            File.WriteAllText(file, "<NotepadPlus><GUIConfigs>" + xml + "</GUIConfigs></NotepadPlus>");

            Assert.Equal(expected, NppFolderPanel.DropAddsToFolderPanel(file));
        }

        [Fact]
        public void A_missing_config_file_means_do_not_send()
        {
            Assert.False(NppFolderPanel.DropAddsToFolderPanel(Path.Combine(Temp, "nope.xml")));
            Assert.False(NppFolderPanel.DropAddsToFolderPanel(null));
        }
    }
}
