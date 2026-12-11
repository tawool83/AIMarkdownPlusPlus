using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Chat;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Core.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    /// <summary>Design Ref: workspace-chat §14.14의 C11(ChatController), C12(고지), C16(비밀 누출)</summary>
    public sealed class ChatControllerTests : TempFolderTests
    {
        private sealed class FakeHost : INppHost
        {
            public readonly List<string> Opened = new List<string>();
            public string ConfigDirectory { get; set; } = @"C:\config";
            public string Document = @"C:\work\notes\plan.md";
            public DocumentInfo GetCurrentDocument() { return new DocumentInfo("1", Document); }
            public bool IsDarkMode() { return false; }
            public void OpenExternal(string target) { Opened.Add(target); }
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
            public string Text = "";
            public string SelectedText = "";
            public int TextReads;
            public long? Length;
            public string GetText() { TextReads++; return Text; }
            public long GetTextLength() { return Length ?? System.Text.Encoding.UTF8.GetByteCount(Text); }
            public string GetSelectedText() { return Selection ? SelectedText : ""; }
            public int GetLineCount() { return 1; }
            public int GetLinesOnScreen() { return 40; }
            public int GetFirstVisibleDocLine() { return 0; }
            public void SetFirstVisibleDocLine(int line) { }

            public bool Selection;
            public bool ReadOnly;
            public string LineEnding = "\r\n";
            public readonly List<KeyValuePair<string, bool>> Inserted = new List<KeyValuePair<string, bool>>();
            public bool HasSelection() { return Selection; }
            public string GetLineEnding() { return LineEnding; }

            public bool InsertText(string text, bool replaceSelection)
            {
                if (ReadOnly) return false;
                Inserted.Add(new KeyValuePair<string, bool>(text, replaceSelection));
                return true;
            }
        }

        private sealed class FakeWeb : IWebBridge
        {
            public readonly List<KeyValuePair<string, JObject>> Posts = new List<KeyValuePair<string, JObject>>();
            public bool IsReady { get; set; } = true;
            public void On(string type, Action<JObject> handler) { }
            public void Post(string type, object payload) { Posts.Add(new KeyValuePair<string, JObject>(type, JObject.FromObject(payload))); }
            public JObject Last(string type) { return Posts.Last(post => post.Key == type).Value; }
            public int Count(string type) { return Posts.Count(post => post.Key == type); }
            public IEnumerable<JObject> All(string type) { return Posts.Where(post => post.Key == type).Select(post => post.Value); }
        }

        private sealed class FakePage : IWebPage
        {
            public Task<string> EvaluateAsync(string expression) { return Task.FromResult("null"); }
            public Task<bool> PrintToPdfAsync(string path, PdfPrintOptions options) { return Task.FromResult(false); }
        }

        private sealed class FakeClipboard : IClipboardService
        {
            public readonly List<string> Texts = new List<string>();
            public void SetText(string text) { Texts.Add(text); }
            public void SetHtml(string cfHtml, string plainText) { }
        }

        private sealed class FakeDialogs : IDialogService
        {
            public bool ConfirmAnswer = true;
            public readonly List<string> Confirms = new List<string>();
            public string ShowSaveFile(string defaultFileName, string initialDirectory, string filter) { return null; }
            public string ShowFolderPicker(string description, string initialDirectory) { return null; }
            public bool Confirm(string message) { Confirms.Add(message); return ConfirmAnswer; }
            public void ShowInfo(string message) { }
            public void ShowError(string message) { }
        }

        /// <summary>타이머는 테스트가 손으로 돌린다.</summary>
        private sealed class FakeUi : IUiDispatcher
        {
            public sealed class Timer : IUiTimer
            {
                public Action Callback;
                public void Start(int delayMs, Action callback) { Callback = callback; }
                public void Stop() { Callback = null; }
                public void Dispose() { Callback = null; }

                public void Tick()
                {
                    Action callback = Callback;
                    Callback = null;
                    if (callback != null) callback();
                }
            }

            public readonly Timer Only = new Timer();
            public void Post(Action action) { action(); }
            public IUiTimer CreateTimer() { return Only; }
        }

        /// <summary>요청을 기록하고, 테스트가 정한 대로 답한다.</summary>
        private sealed class FakeProvider : IAiProvider
        {
            public readonly List<ChatRequest> Requests = new List<ChatRequest>();
            public Func<ChatRequest, IChatStreamSink, CancellationToken, ChatResult> Answer =
                (request, sink, cancellation) =>
                {
                    sink.OnText("답");
                    return new ChatResult { Stop = StopKind.Completed, Text = "답", Raw = JArray.Parse("[{\"type\":\"text\",\"text\":\"답\"}]") };
                };

            public string Name => "fake";

            public Task<ChatResult> StreamAsync(ChatRequest request, IChatStreamSink sink, CancellationToken cancellation)
            {
                Requests.Add(request);
                return Task.FromResult(Answer(request, sink, cancellation));
            }

            public Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancellation)
            {
                return Task.FromResult<IReadOnlyList<ModelInfo>>(new ModelInfo[0]);
            }
        }

        private readonly FakeWeb _web = new FakeWeb();
        private readonly FakeHost _host = new FakeHost();
        private readonly FakeEditor _editor = new FakeEditor();
        private readonly FakeClipboard _clipboard = new FakeClipboard();
        private readonly FakeDialogs _dialogs = new FakeDialogs();
        private readonly FakeUi _ui = new FakeUi();
        private readonly FakeProvider _provider = new FakeProvider();
        private readonly JsonSettingsStore _settings;
        private readonly Queue<Action> _pending = new Queue<Action>();
        private ProviderSetup _setup;
        private bool _deferred;
        private DateTime _now = new DateTime(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc);
        private readonly RecordStore _records;
        private readonly ChatController _chat;

        public ChatControllerTests()
        {
            _settings = new JsonSettingsStore(MakeFolder("config"));
            _settings.Update(settings => settings.AiEnabled = true);
            _setup = new ProviderSetup
            {
                Name = "fake",
                DisplayName = "Fake",
                Model = "fake-model",
                NoticeTarget = "api.example.com",
                Create = () => _provider,
            };

            var context = new ModuleContext(_host, _editor, _web, new FakePage(), _settings,
                _clipboard, _dialogs, _ui);
            _records = new RecordStore(Path.Combine(Temp, "config"), "chats");
            _chat = new ChatController(context, settings => _setup, action =>
            {
                if (_deferred) _pending.Enqueue(action);
                else action();
            }, new ChatHistoryStore(_records), () => _now);
        }

        private void RunPending()
        {
            while (_pending.Count > 0) _pending.Dequeue()();
        }

        private JObject LastDone => _web.Last("chat.done");

        // ── C11 상태 ──────────────────────────────────────────────────────────

        [Fact]
        public void The_state_says_why_the_chat_cannot_be_used()
        {
            _setup = new ProviderSetup { Reason = "no-key", DisplayName = "Claude", Model = "m" };

            _chat.OnWebReady();
            _chat.Send("질문");

            JObject state = _web.Last("chat.state");
            Assert.False((bool)state["ready"]);
            Assert.Equal("no-key", (string)state["reason"]);
            Assert.Empty(_chat.Session.Messages);
            Assert.Equal(0, _web.Count("chat.turn"));
        }

        [Fact]
        public void Turning_AI_off_makes_the_chat_not_ready()
        {
            _settings.Update(settings => settings.AiEnabled = false);

            _chat.OnSettingsChanged(_settings.Current);
            _chat.Send("질문");

            Assert.False((bool)_web.Last("chat.state")["ready"]);
            Assert.Empty(_provider.Requests);
        }

        [Fact]
        public void Nothing_is_sent_to_a_page_that_is_not_ready()
        {
            _web.IsReady = false;

            _chat.OnWebReady();
            _chat.Send("질문");

            Assert.Empty(_web.Posts);
            Assert.Single(_provider.Requests);   // 대화는 그대로 진행된다
        }

        // ── C12 고지 ─────────────────────────────────────────────────────────

        [Fact]
        public void The_first_send_to_a_server_asks_once_and_remembers_the_answer()
        {
            _chat.Send("첫 질문");
            _chat.Send("둘째 질문");

            Assert.Single(_dialogs.Confirms);
            Assert.Contains("api.example.com", _dialogs.Confirms[0]);
            Assert.Equal(new[] { "api.example.com" }, _settings.Current.AiNoticeAccepted);
            Assert.Equal(2, _provider.Requests.Count);
        }

        [Fact]
        public void Declining_the_notice_sends_nothing_and_keeps_asking()
        {
            _dialogs.ConfirmAnswer = false;

            _chat.Send("질문");
            _chat.Send("질문");

            Assert.Equal(2, _dialogs.Confirms.Count);
            Assert.Empty(_provider.Requests);
            Assert.Empty(_chat.Session.Messages);
            Assert.Empty(_settings.Current.AiNoticeAccepted);
            Assert.True((bool)_web.Last("chat.state")["ready"]);   // 입력창이 다시 열린다
        }

        [Fact]
        public void A_provider_that_sends_nothing_outside_needs_no_notice()
        {
            _setup.NoticeTarget = null;

            _chat.Send("질문");

            Assert.Empty(_dialogs.Confirms);
            Assert.Single(_provider.Requests);
        }

        // ── C11 스트리밍과 이력 (C3: 끝나지 않은 턴은 빠진다) ───────────────────────────────────────────────

        [Fact]
        public void An_answer_streams_to_the_page_and_ends_with_done()
        {
            _deferred = true;
            _provider.Answer = (request, sink, cancellation) =>
            {
                sink.OnThinking(true);
                sink.OnThinking(false);
                sink.OnText("안녕");
                return new ChatResult { Stop = StopKind.Completed, Text = "안녕하세요" };
            };

            _chat.Send("  인사해 줘  ");

            Assert.Equal("user", (string)_web.Posts.First(post => post.Key == "chat.turn").Value["role"]);
            Assert.Equal("인사해 줘", (string)_web.Posts.First(post => post.Key == "chat.turn").Value["text"]);
            Assert.Equal("streaming", (string)_web.Last("chat.turn")["state"]);
            Assert.True((bool)_web.Last("chat.state")["busy"]);

            RunPending();      // 공급자가 다 보냈지만 결과는 UI 스레드로 이미 돌아왔다
            Assert.Equal("completed", (string)LastDone["state"]);
            Assert.Equal("<p>안녕하세요</p>\n", (string)LastDone["html"]);
            Assert.False((bool)_web.Last("chat.state")["busy"]);
            Assert.Null(_ui.Only.Callback);   // 화면 갱신 타이머도 멈췄다
        }

        [Fact]
        public void The_timer_sends_what_has_arrived_so_far_rendered_in_the_background()
        {
            _deferred = true;
            int pendingDuringTicks = -1;
            _provider.Answer = (request, sink, cancellation) =>
            {
                sink.OnText("앞부분 **굵게**");
                _ui.Only.Tick();
                _ui.Only.Tick();                       // 변환이 끝나기 전의 차례는 건너뛴다
                pendingDuringTicks = _pending.Count;
                RunPending();                          // 백그라운드 변환 → chat.delta
                return new ChatResult { Stop = StopKind.Completed, Text = "앞부분 **굵게** 뒷부분" };
            };

            _chat.Send("질문");
            RunPending();

            Assert.Equal(1, pendingDuringTicks);
            Assert.Equal(1, _web.Count("chat.delta"));
            Assert.Contains("<strong>굵게</strong>", (string)_web.Last("chat.delta")["html"]);
            Assert.Contains("뒷부분", (string)LastDone["html"]);
        }

        [Fact]
        public void A_partial_render_that_finishes_after_the_answer_is_dropped()
        {
            _deferred = true;
            _provider.Answer = (request, sink, cancellation) =>
            {
                sink.OnText("조각");
                _ui.Only.Tick();                       // 변환을 맡겨 두고 끝낸다
                return new ChatResult { Stop = StopKind.Completed, Text = "끝" };
            };

            _chat.Send("질문");
            _pending.Dequeue()();                      // 공급자만 돌린다. 답이 끝난다
            RunPending();                              // 늦게 끝난 변환

            Assert.Equal(0, _web.Count("chat.delta"));
            Assert.Equal("<p>끝</p>\n", (string)LastDone["html"]);
        }

        [Fact]
        public void The_history_carries_finished_exchanges_with_their_raw_blocks()
        {
            _chat.Send("첫 질문");
            _chat.Send("둘째 질문");

            IReadOnlyList<ChatTurn> turns = _provider.Requests[1].Turns;
            Assert.Equal(3, turns.Count);
            Assert.Equal("첫 질문", turns[0].Text);
            Assert.Equal(ChatRole.Assistant, turns[1].Role);
            Assert.Equal("fake", turns[1].Provider);
            Assert.Equal("답", (string)turns[1].Raw[0]["text"]);
            Assert.Equal("둘째 질문", turns[2].Text);
            Assert.Equal(ChatText.SystemPrompt, _provider.Requests[1].System);
            Assert.Equal("fake-model", _provider.Requests[1].Model);
        }

        [Fact]
        public void Failed_cancelled_and_refused_exchanges_stay_on_screen_but_leave_the_history()
        {
            _provider.Answer = (request, sink, cancellation) => { throw new ProviderException(ProviderErrorKind.Overloaded, 529); };
            _chat.Send("실패할 질문");
            _provider.Answer = (request, sink, cancellation) => { throw new OperationCanceledException(); };
            _chat.Send("중단할 질문");
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.Refused, Text = "" };
            _chat.Send("거절될 질문");
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.MaxTokens, Text = "잘린 답" };
            _chat.Send("길게 답할 질문");
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.Completed, Text = "끝" };
            _chat.Send("마지막 질문");

            Assert.Equal(10, _chat.Session.Messages.Count);
            Assert.Equal(new[] { "길게 답할 질문", "잘린 답", "마지막 질문" }, _provider.Requests[4].Turns.Select(turn => turn.Text));
        }

        // ── C11 오류와 다시 시도 ─────────────────────────────────────────────

        [Theory]
        [InlineData(ProviderErrorKind.Auth, 401, "API 키가 올바르지 않습니다")]
        [InlineData(ProviderErrorKind.Auth, 403, "쓸 수 없습니다")]
        [InlineData(ProviderErrorKind.ModelNotFound, 404, "모델을 찾을 수 없습니다")]
        [InlineData(ProviderErrorKind.Network, null, "네트워크")]
        [InlineData(ProviderErrorKind.Timeout, null, "응답이 없어")]
        public void A_provider_failure_becomes_a_readable_error(ProviderErrorKind kind, int? status, string expected)
        {
            _provider.Answer = (request, sink, cancellation) =>
            {
                sink.OnText("받은 데까지");
                throw new ProviderException(kind, status) { ServerMessage = "secret server words" };
            };

            _chat.Send("질문");

            Assert.Equal("error", (string)LastDone["state"]);
            Assert.Contains(expected, (string)LastDone["error"]);
            Assert.Contains("받은 데까지", (string)LastDone["html"]);
            Assert.False((bool)_web.Last("chat.state")["busy"]);
        }

        [Fact]
        public void A_spend_limit_is_told_apart_from_an_ordinary_rate_limit()
        {
            Assert.Contains("한도", ChatText.Describe(new ProviderException(ProviderErrorKind.RateLimit, 429) { ErrorCode = "enforced_spend_limit_reached" }));
            Assert.Contains("너무 많습니다", ChatText.Describe(new ProviderException(ProviderErrorKind.RateLimit, 429)));
        }

        [Fact]
        public void An_unexpected_failure_does_not_show_its_details()
        {
            _provider.Answer = (request, sink, cancellation) => { throw new InvalidOperationException("internal detail"); };

            _chat.Send("질문");

            Assert.Equal("error", (string)LastDone["state"]);
            Assert.DoesNotContain("internal detail", (string)LastDone["error"]);
        }

        [Fact]
        public void Retry_sends_the_failed_question_again_in_place_of_the_failed_exchange()
        {
            _provider.Answer = (request, sink, cancellation) => { throw new ProviderException(ProviderErrorKind.Overloaded, 529); };
            _chat.Send("다시 보낼 질문");
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.Completed, Text = "이번엔 됨" };

            _chat.Retry();

            Assert.Equal(2, _chat.Session.Messages.Count);
            Assert.Equal("다시 보낼 질문", _chat.Session.Messages[0].Text);
            Assert.Equal("이번엔 됨", _chat.Session.Messages[1].Text);
            Assert.Equal(new[] { "다시 보낼 질문" }, _provider.Requests[1].Turns.Select(turn => turn.Text));
            Assert.Empty(_web.Last("chat.conversation")["turns"]);   // 실패한 짝을 화면에서 먼저 지웠다
        }

        [Fact]
        public void Retry_does_nothing_after_a_finished_answer()
        {
            _chat.Send("질문");

            _chat.Retry();

            Assert.Single(_provider.Requests);
            Assert.Equal(2, _chat.Session.Messages.Count);
        }

        // ── C11 중단과 새 대화 ───────────────────────────────────────────────

        [Fact]
        public void Cancel_stops_the_request_and_keeps_what_arrived()
        {
            _deferred = true;
            _provider.Answer = (request, sink, cancellation) =>
            {
                sink.OnText("중간까지");
                cancellation.ThrowIfCancellationRequested();
                return new ChatResult { Stop = StopKind.Completed, Text = "끝까지" };
            };

            _chat.Send("질문");
            _chat.Cancel();
            RunPending();

            Assert.Equal("cancelled", (string)LastDone["state"]);
            Assert.Contains("중간까지", (string)LastDone["html"]);
            Assert.False(_chat.IsBusy);
        }

        [Fact]
        public void A_question_sent_while_busy_is_ignored()
        {
            _deferred = true;

            _chat.Send("첫 질문");
            _chat.Send("끼어든 질문");
            RunPending();

            Assert.Single(_provider.Requests);
            Assert.Equal(2, _chat.Session.Messages.Count);
        }

        [Fact]
        public void A_new_conversation_drops_a_late_answer()
        {
            _deferred = true;

            _chat.Send("질문");
            _chat.NewConversation();
            RunPending();

            Assert.Empty(_chat.Session.Messages);
            Assert.Equal(0, _web.Count("chat.done"));
            Assert.Empty(_web.Last("chat.conversation")["turns"]);
            Assert.False((bool)_web.Last("chat.state")["busy"]);
        }

        [Fact]
        public void Turning_AI_off_cancels_the_request()
        {
            _deferred = true;
            CancellationToken seen = CancellationToken.None;
            _provider.Answer = (request, sink, cancellation) =>
            {
                seen = cancellation;
                cancellation.ThrowIfCancellationRequested();
                return new ChatResult();
            };

            _chat.Send("질문");
            _settings.Update(settings => settings.AiEnabled = false);
            _chat.OnSettingsChanged(_settings.Current);
            RunPending();

            Assert.True(seen.IsCancellationRequested);
            Assert.Equal("cancelled", (string)LastDone["state"]);
        }

        // ── C16 비밀 누출 ────────────────────────────────────────────────────

        [Fact]
        public void The_key_reaches_only_the_request_header()
        {
            const string key = "sk-ant-leak-check-0123456789";
            var handler = new FakeHandler();
            handler.ReplyEvents(
                "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"model\":\"claude-opus-5-5\",\"usage\":{\"input_tokens\":1}}}\n\n" +
                "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n" +
                "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"ok\"}}\n\n" +
                "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n" +
                "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":1}}\n\n" +
                "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n");
            handler.Reply((System.Net.HttpStatusCode)401,
                "{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\",\"message\":\"invalid x-api-key\"}}");
            var factory = new ProviderFactory(null, () => new HttpSender(handler, (time, cancellation) => Task.CompletedTask));
            _settings.Update(settings =>
            {
                settings.AiProvider = "claude";
                settings.ProtectedKeys["claude"] = SecretProtector.Protect(key);
            });
            _setup = factory.Resolve(_settings.Current);

            _chat.Send("첫 질문");
            _chat.Send("둘째 질문");

            Assert.Equal("completed", (string)_web.Posts.First(post => post.Key == "chat.done").Value["state"]);
            Assert.Equal("error", (string)LastDone["state"]);
            Assert.Equal(key, handler.Requests[0].Headers["x-api-key"]);
            Assert.All(handler.Requests, request => Assert.DoesNotContain(key, request.Body));
            Assert.All(_web.Posts, post => Assert.DoesNotContain(key, post.Value.ToString()));
            Assert.DoesNotContain(key, File.ReadAllText(Path.Combine(Temp, "config", JsonSettingsStore.FileName)));
            Assert.DoesNotContain(key, Newtonsoft.Json.JsonConvert.SerializeObject(_chat.Session.Messages));
        }

        // ── C14 답의 표시, C15 코드 넣기, [이어서] ──────────────────────────

        private const string CodeAnswer = "설명\n\n```sql\nSELECT 1;\nSELECT 2;\n```\n\n- 목록\n\n  ```\n  plain\n  ```\n";

        private string AnswerWithCode()
        {
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.Completed, Text = CodeAnswer };
            _chat.Send("코드 줘");
            return _chat.Session.Messages[1].Id;
        }

        [Fact]
        public void A_finished_answer_keeps_its_code_blocks_in_order()
        {
            AnswerWithCode();

            ChatMessage answer = _chat.Session.Messages[1];
            Assert.Equal(2, answer.CodeBlocks.Count);
            Assert.Equal("sql", answer.CodeBlocks[0].Language);
            Assert.Equal("SELECT 1;\nSELECT 2;", answer.CodeBlocks[0].Text);
            Assert.Equal("plain", answer.CodeBlocks[1].Text);
            Assert.Equal(2, (int)LastDone["codeBlocks"]);
            Assert.Contains("data-code=\"0\"", (string)LastDone["html"]);
            Assert.Contains("data-code=\"1\"", (string)LastDone["html"]);
        }

        [Fact]
        public void Copy_puts_the_host_copy_of_the_code_on_the_clipboard()
        {
            string id = AnswerWithCode();

            _chat.UseCode(id, 0, "copy");

            Assert.Equal(new[] { "SELECT 1;\r\nSELECT 2;" }, _clipboard.Texts);
            JObject result = _web.Last("chat.codeResult");
            Assert.True((bool)result["ok"]);
            Assert.Equal(0, (int)result["block"]);
        }

        [Theory]
        [InlineData("\r\n", "SELECT 1;\r\nSELECT 2;")]
        [InlineData("\n", "SELECT 1;\nSELECT 2;")]
        [InlineData("\r", "SELECT 1;\rSELECT 2;")]
        public void Insert_uses_the_line_ending_of_the_document(string lineEnding, string expected)
        {
            string id = AnswerWithCode();
            _editor.LineEnding = lineEnding;

            _chat.UseCode(id, 0, "insert");

            Assert.Equal(expected, _editor.Inserted.Single().Key);
            Assert.False(_editor.Inserted.Single().Value);
        }

        [Fact]
        public void Replace_needs_a_selection()
        {
            string id = AnswerWithCode();

            _chat.UseCode(id, 1, "replace");
            Assert.Empty(_editor.Inserted);
            Assert.False((bool)_web.Last("chat.codeResult")["ok"]);
            Assert.Equal("선택한 영역이 없습니다", (string)_web.Last("chat.codeResult")["message"]);

            _editor.Selection = true;
            _chat.UseCode(id, 1, "replace");
            Assert.Equal("plain", _editor.Inserted.Single().Key);
            Assert.True(_editor.Inserted.Single().Value);
        }

        [Fact]
        public void A_read_only_document_is_reported()
        {
            string id = AnswerWithCode();
            _editor.ReadOnly = true;

            _chat.UseCode(id, 0, "insert");

            Assert.Equal("읽기 전용 문서입니다", (string)_web.Last("chat.codeResult")["message"]);
        }

        [Theory]
        [InlineData(2, "insert")]
        [InlineData(-1, "copy")]
        [InlineData(0, "delete")]
        public void Code_actions_for_blocks_or_modes_that_do_not_exist_do_nothing(int block, string mode)
        {
            string id = AnswerWithCode();

            _chat.UseCode(id, block, mode);
            _chat.UseCode("m999", 0, "copy");
            _chat.UseCode(_chat.Session.Messages[0].Id, 0, "copy");   // 질문의 말풍선

            Assert.Empty(_editor.Inserted);
            Assert.Empty(_clipboard.Texts);
            Assert.Equal(0, _web.Count("chat.codeResult"));
        }

        [Fact]
        public void Code_in_an_answer_that_is_still_streaming_cannot_be_used()
        {
            _deferred = true;
            _chat.Send("질문");
            string id = _chat.Session.Messages[1].Id;

            _chat.UseCode(id, 0, "copy");

            Assert.Empty(_clipboard.Texts);
        }

        [Fact]
        public void A_refused_answer_shows_nothing_it_received()
        {
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.Refused, Text = "일부 글" };

            _chat.Send("질문");

            Assert.Equal("refused", (string)LastDone["state"]);
            Assert.Equal("", (string)LastDone["html"]);
        }

        [Fact]
        public void Continue_asks_for_the_rest_of_a_cut_answer()
        {
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.MaxTokens, Text = "앞부분" };
            _chat.Send("길게 써 줘");
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.Completed, Text = "뒷부분" };

            _chat.Continue();

            Assert.Equal(new[] { "길게 써 줘", "앞부분", ChatText.ContinuePrompt }, _provider.Requests[1].Turns.Select(turn => turn.Text));
            _chat.Continue();   // 이번 답은 끝까지 왔다
            Assert.Equal(2, _provider.Requests.Count);
        }

        [Theory]
        [InlineData("https://example.com/a", true)]
        [InlineData("mailto:a@example.com", true)]
        [InlineData("javascript:alert(1)", false)]
        [InlineData("file:///C:/Windows/notepad.exe", false)]
        [InlineData("notes/a.md", false)]
        public void Only_web_and_mail_links_are_opened(string href, bool opened)
        {
            _chat.OpenLink(href);

            Assert.Equal(opened, _host.Opened.Contains(href));
        }

        // ── C10 기록 (module-7) ────────────────────────────────────────────────

        private const string FolderA = @"C:\work\notes";
        private const string FolderB = @"C:\work\other";

        private void Ask(string question, string answer)
        {
            _provider.Answer = (request, sink, cancellation) => new ChatResult
            {
                Stop = StopKind.Completed,
                Text = answer,
                Raw = new JArray(new JObject { ["type"] = "text", ["text"] = answer }),
                InputTokens = 10,
                OutputTokens = 3,
            };
            _chat.Send(question);
            _now = _now.AddMinutes(1);
        }

        private string FileOf(string folder, string id)
        {
            return File.ReadAllText(Path.Combine(Temp, "config", "chats", ChatHistoryStore.FolderKey(folder), id + ".json"));
        }

        [Fact]
        public void A_finished_answer_is_saved_under_the_work_folder()
        {
            _chat.SetWorkFolder(FolderA);
            Ask("첫 질문입니다\n둘째 줄", "답 `code`");

            JObject record = JObject.Parse(FileOf(FolderA, _chat.Session.Id));
            Assert.Equal("첫 질문입니다", (string)record["title"]);
            Assert.Equal(FolderA, (string)record["workFolder"]);
            JArray turns = (JArray)record["turns"];
            Assert.Equal(new[] { "user", "assistant" }, turns.Select(turn => (string)turn["role"]));
            Assert.Equal("completed", (string)turns[1]["state"]);
            Assert.Equal("fake-model", (string)turns[1]["model"]);
            Assert.Equal(10, (int)turns[1]["inputTokens"]);
            Assert.Equal("text", (string)turns[1]["raw"][0]["type"]);

            JObject list = _web.Last("chat.conversations");
            Assert.Equal(_chat.Session.Id, (string)list["currentId"]);
            Assert.Equal("첫 질문입니다", (string)list["items"].Single()["title"]);
        }

        [Fact]
        public void An_empty_conversation_is_not_saved()
        {
            _chat.SetWorkFolder(FolderA);
            _chat.NewConversation();

            Assert.Empty(_records.List(ChatHistoryStore.FolderKey(FolderA)));
        }

        [Fact]
        public void Each_work_folder_keeps_its_own_conversations()
        {
            _chat.SetWorkFolder(FolderA);
            Ask("A의 질문", "A의 답");
            string a = _chat.Session.Id;

            _chat.SetWorkFolder(FolderB);
            Assert.Empty(_chat.Session.Messages);
            Assert.Empty(_chat.Conversations);
            Ask("B의 질문", "B의 답");

            _chat.SetWorkFolder(FolderA.ToUpperInvariant());   // 같은 폴더를 다른 대소문자로
            Assert.Equal(a, _chat.Session.Id);
            Assert.Equal("A의 질문", _chat.Session.Messages[0].Text);

            // 다시 연 대화도 이어서 묻는다. 앞의 차례가 그대로 공급자에게 간다.
            Ask("이어서", "네");
            Assert.Equal(new[] { "A의 질문", "A의 답", "이어서" }, _provider.Requests.Last().Turns.Select(turn => turn.Text));
            Assert.Equal("text", (string)_provider.Requests.Last().Turns[1].Raw[0]["type"]);
        }

        [Fact]
        public void New_conversation_keeps_the_old_one_in_the_list_and_it_opens_again()
        {
            _chat.SetWorkFolder(FolderA);
            Ask("예전 질문", "```sql\nSELECT 1;\n```");
            string old = _chat.Session.Id;

            _now = _now.AddSeconds(1);
            _chat.NewConversation();
            Assert.NotEqual(old, _chat.Session.Id);
            Ask("새 질문", "새 답");

            Assert.Equal(new[] { "새 질문", "예전 질문" }, _chat.Conversations.Select(item => item.Title));

            _chat.OpenConversation(old);
            Assert.Equal(old, (string)_web.Last("chat.conversation")["id"]);
            Assert.Contains("data-code=\"0\"", (string)_web.Last("chat.conversation")["turns"][1]["html"]);

            _chat.UseCode(_chat.Session.Messages[1].Id, 0, "insert");   // 다시 연 답의 코드도 넣을 수 있다
            Assert.Equal("SELECT 1;", _editor.Inserted.Single().Key);
        }

        [Theory]
        [InlineData("../../settings")]
        [InlineData("C:\\Windows\\win")]
        [InlineData("20261211-090000-ffff")]   // 모양은 맞지만 목록에 없다
        public void Only_conversations_in_the_list_are_opened_or_deleted(string id)
        {
            _chat.SetWorkFolder(FolderA);
            Ask("질문", "답");
            string current = _chat.Session.Id;

            _chat.OpenConversation(id);
            _chat.DeleteConversation(id);

            Assert.Equal(current, _chat.Session.Id);
            Assert.DoesNotContain(_dialogs.Confirms, message => message.Contains("지울까요"));
        }

        [Fact]
        public void Delete_asks_first_and_then_opens_the_next_conversation()
        {
            _chat.SetWorkFolder(FolderA);
            Ask("하나", "1");
            string first = _chat.Session.Id;
            _now = _now.AddSeconds(1);
            _chat.NewConversation();
            Ask("둘", "2");
            string second = _chat.Session.Id;

            _dialogs.ConfirmAnswer = false;
            _chat.DeleteConversation(second);
            Assert.Equal(2, _chat.Conversations.Count);

            _dialogs.ConfirmAnswer = true;
            _chat.DeleteConversation(second);
            Assert.Equal(first, _chat.Session.Id);
            Assert.Equal(new[] { first }, _records.List(ChatHistoryStore.FolderKey(FolderA)));
        }

        [Fact]
        public void A_broken_file_is_skipped_and_the_next_one_opens()
        {
            _chat.SetWorkFolder(FolderA);
            Ask("멀쩡한 대화", "답");
            string good = _chat.Session.Id;
            _records.Write(ChatHistoryStore.FolderKey(FolderA), "29991231-000000-0000", "{ broken");
            _records.Write(ChatHistoryStore.FolderKey(FolderA), "29991231-000000-0001",
                "{\"id\":\"29991231-000000-0001\",\"updatedAt\":\"2999-12-31T00:00:00Z\",\"turns\":[{\"role\":\"user\",\"text\":\"짝 없음\"}]}");

            _chat.SetWorkFolder(FolderB);
            _chat.SetWorkFolder(FolderA);

            Assert.Equal(good, _chat.Session.Id);
        }

        [Fact]
        public void Changing_the_work_folder_stops_the_request_and_keeps_it_as_cancelled()
        {
            _chat.SetWorkFolder(FolderA);
            _deferred = true;
            _chat.Send("긴 질문");
            string id = _chat.Session.Id;

            _chat.SetWorkFolder(FolderB);
            RunPending();

            Assert.False(_chat.IsBusy);
            JObject record = JObject.Parse(FileOf(FolderA, id));
            Assert.Equal("cancelled", (string)record["turns"][1]["state"]);
        }

        [Fact]
        public void The_folder_key_ignores_case_and_has_a_name_for_no_folder()
        {
            Assert.Equal(ChatHistoryStore.FolderKey(@"C:\Work\Notes"), ChatHistoryStore.FolderKey(@"c:\work\notes"));
            Assert.NotEqual(ChatHistoryStore.FolderKey(FolderA), ChatHistoryStore.FolderKey(FolderB));
            Assert.Matches("^[0-9a-f]{16}$", ChatHistoryStore.FolderKey(FolderA));
            Assert.Equal("none", ChatHistoryStore.FolderKey(null));
        }

        [Fact]
        public void The_record_store_stays_inside_its_folder()
        {
            Assert.False(_records.Write("..", "x", "a"));
            Assert.False(_records.Write("none", "..\\..\\x", "a"));
            Assert.Null(_records.Read("none", "C:"));
            Assert.Empty(_records.List("../.."));
            Assert.True(_records.Write("none", "ok-1", "a"));
            Assert.Equal("a", _records.Read("none", "ok-1"));
        }

        // ── C9 맥락 첨부 (module-8) ────────────────────────────────────────────

        [Fact]
        public void The_document_is_sent_inside_document_tags_and_the_bubble_shows_only_its_name()
        {
            _editor.Text = "# 계획\n\n- 할 일\n";

            _chat.Send("요약해 줘", attachDocument: true);

            string sent = _provider.Requests.Single().Turns.Single().Text;
            Assert.Equal("<document name=\"plan.md\">\n# 계획\n\n- 할 일\n</document>\n\n요약해 줘", sent);

            JObject turn = _web.All("chat.turn").First();
            Assert.Equal("요약해 줘", (string)turn["text"]);
            Assert.Equal("plan.md", (string)turn["attachments"][0]["name"]);
            Assert.Equal(3, (int)turn["attachments"][0]["lines"]);
            Assert.Null(turn["attachments"][0]["content"]);
        }

        [Fact]
        public void A_selection_is_sent_after_the_document()
        {
            _editor.Text = "전체";
            _editor.Selection = true;
            _editor.SelectedText = "고른 \"부분\"";
            _host.Document = @"C:\work\a&b.md";

            _chat.Send("이 부분은?", attachDocument: true, attachSelection: true);

            Assert.Equal(
                "<document name=\"a&amp;b.md\">\n전체\n</document>\n\n<selection name=\"a&amp;b.md\">\n고른 \"부분\"\n</selection>\n\n이 부분은?",
                _provider.Requests.Single().Turns.Single().Text);
        }

        [Fact]
        public void A_missing_selection_is_explained_and_nothing_is_sent()
        {
            _chat.Send("이 부분은?", attachSelection: true);

            Assert.Empty(_provider.Requests);
            Assert.Empty(_chat.Session.Messages);
            Assert.Contains("선택한 영역이 없습니다", (string)_web.Last("chat.notice")["text"]);
            Assert.False((bool)_web.Last("chat.state")["busy"]);   // 웹은 이것을 받고 입력창의 글을 남긴다
        }

        [Fact]
        public void Exactly_the_limit_is_sent_but_one_more_character_is_not()
        {
            _editor.Text = new string('a', ChatContextBuilder.MaxChars);
            _chat.Send("질문", attachDocument: true);
            Assert.Single(_provider.Requests);

            _editor.Text = new string('a', ChatContextBuilder.MaxChars + 1);
            _chat.Send("질문", attachDocument: true);
            Assert.Single(_provider.Requests);
            Assert.Contains("400,001자", (string)_web.Last("chat.notice")["text"]);
        }

        [Fact]
        public void A_huge_document_is_refused_before_it_is_read()
        {
            _editor.Length = ChatContextBuilder.MaxBytesBeforeReading + 1;

            _chat.Send("질문", attachDocument: true);

            Assert.Equal(0, _editor.TextReads);
            Assert.Empty(_provider.Requests);
            Assert.Contains("너무 큽니다", (string)_web.Last("chat.notice")["text"]);
        }

        [Fact]
        public void Follow_up_questions_and_retries_keep_the_attached_document()
        {
            _editor.Text = "문서 내용";
            _provider.Answer = (request, sink, cancellation) => { throw new ProviderException(ProviderErrorKind.Network); };
            _chat.Send("요약", attachDocument: true);

            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.Completed, Text = "요약입니다" };
            _editor.Text = "바뀐 내용";
            _chat.Retry();
            Assert.Contains("문서 내용", _provider.Requests[1].Turns.Single().Text);

            _chat.Send("더 짧게");
            Assert.Contains("문서 내용", _provider.Requests[2].Turns[0].Text);
            Assert.Equal("더 짧게", _provider.Requests[2].Turns[2].Text);
        }

        [Fact]
        public void Attachments_are_saved_and_come_back_with_the_conversation()
        {
            _chat.SetWorkFolder(FolderA);
            _editor.Text = "기록될 내용";
            Ask("첨부 없는 질문", "답");

            _now = _now.AddMinutes(1);
            _chat.NewConversation();
            _provider.Answer = (request, sink, cancellation) => new ChatResult { Stop = StopKind.Completed, Text = "네" };
            _chat.Send("문서 봐 줘", attachDocument: true);
            string withDocument = _chat.Session.Id;
            Assert.Contains("기록될 내용", FileOf(FolderA, withDocument));

            _chat.SetWorkFolder(FolderB);
            _chat.SetWorkFolder(FolderA);
            Assert.Equal(withDocument, _chat.Session.Id);
            Assert.Equal("기록될 내용", _chat.Session.Messages[0].Attachments.Single().Content);
            Assert.Equal(1, (int)_web.Last("chat.conversation")["turns"][0]["attachments"][0]["lines"]);
        }

        [Theory]
        [InlineData("", 0)]
        [InlineData("한 줄", 1)]
        [InlineData("한 줄\n", 1)]
        [InlineData("a\r\nb\r\nc", 3)]
        [InlineData("a\rb", 2)]
        public void Lines_are_counted_like_the_editor(string content, int lines)
        {
            Assert.Equal(lines, new ChatAttachment("document", "a.md", content).Lines);
        }

        [Fact]
        public void A_reloaded_page_gets_the_whole_conversation()
        {
            _chat.Send("질문");
            _web.Posts.Clear();

            _chat.OnWebReady();

            JArray turns = (JArray)_web.Last("chat.conversation")["turns"];
            Assert.Equal(new[] { "user", "assistant" }, turns.Select(turn => (string)turn["role"]));
            Assert.Equal("질문", (string)turns[0]["text"]);
            Assert.Equal("<p>답</p>\n", (string)turns[1]["html"]);
            Assert.Equal("completed", (string)turns[1]["state"]);
            Assert.Equal(1, _web.Count("chat.state"));
        }

        // ── 도구 (module-11, Design Ref: workspace-chat §15.4) ──────────────────

        private string MakeNotes()
        {
            string root = MakeFolder("notes");
            File.WriteAllText(Path.Combine(root, "db.md"), "# DB\n\n장애 기록\n");
            return root;
        }

        /// <summary>처음에는 search_text를 부르고, 결과를 받으면 답한다.</summary>
        private void AnswerWithOneSearch()
        {
            _provider.Answer = (request, sink, cancellation) =>
            {
                if (request.Turns.Last().ToolResults == null)
                {
                    sink.OnText("찾아볼게요");
                    var result = new ChatResult
                    {
                        Stop = StopKind.ToolUse,
                        Text = "찾아볼게요",
                        Raw = JArray.Parse("[{\"type\":\"text\",\"text\":\"찾아볼게요\"},{\"type\":\"tool_use\",\"id\":\"toolu_1\",\"name\":\"search_text\",\"input\":{\"query\":\"장애\"}}]"),
                    };
                    result.ToolCalls.Add(new ToolCall("toolu_1", "search_text", new JObject { ["query"] = "장애" }));
                    return result;
                }
                sink.OnText("db.md:3에 있습니다");
                return new ChatResult { Stop = StopKind.Completed, Text = "db.md:3에 있습니다", Raw = JArray.Parse("[{\"type\":\"text\",\"text\":\"db.md:3에 있습니다\"}]") };
            };
        }

        [Fact]
        public void Without_a_real_work_folder_no_tools_are_offered()
        {
            _chat.SetWorkFolder(FolderA);   // 없는 폴더
            _chat.Send("질문");

            Assert.Null(_provider.Requests.Single().Tools);
            Assert.Equal(ChatText.SystemPrompt, _provider.Requests.Single().System);
        }

        [Fact]
        public void A_provider_without_tool_support_gets_no_tools()
        {
            _chat.SetWorkFolder(MakeNotes());
            _chat.Send("질문");

            Assert.Null(_provider.Requests.Single().Tools);
        }

        [Fact]
        public void A_tool_call_is_run_and_its_result_sent_back()
        {
            _setup.SupportsTools = true;
            string root = MakeNotes();
            _chat.SetWorkFolder(root);
            AnswerWithOneSearch();

            _chat.Send("장애 기록 어디 있지?");

            Assert.Equal(2, _provider.Requests.Count);
            ChatRequest first = _provider.Requests[0];
            Assert.Equal(4, first.Tools.Count);
            Assert.Contains("\"notes\"", first.System);
            Assert.DoesNotContain(root, first.System);   // 경로는 보내지 않는다

            ChatRequest second = _provider.Requests[1];
            Assert.Equal("tool_use", (string)second.Turns[1].Raw[1]["type"]);
            ToolResult result = second.Turns[2].ToolResults.Single();
            Assert.Equal("toolu_1", result.ToolUseId);
            Assert.False(result.IsError);
            Assert.Contains("db.md:3: 장애 기록", result.Content);

            ChatMessage answer = _chat.Session.Messages[1];
            Assert.Equal(ChatMessageState.Completed, answer.State);
            Assert.Equal("찾아볼게요\n\ndb.md:3에 있습니다", answer.Text);
            Assert.Single(answer.Steps);

            JObject tool = _web.Last("chat.tool");
            Assert.Equal(answer.Id, (string)tool["id"]);
            Assert.Equal(0, (int)tool["index"]);
            Assert.Equal("search_text", (string)tool["name"]);
            Assert.Equal("db.md:3", (string)tool["refs"][0]["label"]);
            Assert.DoesNotContain(root, tool.ToString());   // 웹에는 상대 경로만
            _chat.OnWebReady();   // 다시 그린 화면에도 도구 목록이 있다
            Assert.Equal("search_text", (string)_web.Last("chat.conversation")["turns"][1]["tools"][0]["name"]);
        }

        [Fact]
        public void The_tools_read_the_extensions_from_the_settings()
        {
            _setup.SupportsTools = true;
            _settings.Update(settings =>
            {
                settings.ToolFileExtensions = "sql, txt";
                settings.ToolReadLines = 300;
            });
            _chat.SetWorkFolder(MakeNotes());

            _chat.Send("질문");

            ChatRequest request = _provider.Requests.Single();
            Assert.Contains("(sql, txt)", request.System);
            Assert.Contains("sql, txt", request.Tools[0].Description);
            Assert.Contains("최대 300줄", request.Tools[2].Description);
        }

        // ── 변경안 (module-12, Design Ref: workspace-chat §15.6) ─────────────────

        private string _notes;

        /// <summary>처음에는 db.md를 고치는 변경안을 내고, 결과를 받으면 답한다.</summary>
        private void AnswerWithProposal(string proposalJson = null)
        {
            _setup.SupportsTools = true;
            _host.ConfigDirectory = MakeFolder("npp-config");
            _notes = MakeNotes();
            _chat.SetWorkFolder(_notes);
            _provider.Answer = (request, sink, cancellation) =>
            {
                if (request.Turns.Last().ToolResults == null)
                {
                    var input = JObject.Parse(proposalJson ?? "{\"summary\":\"제목을 바꾼다\",\"files\":[{\"path\":\"db.md\",\"edits\":[{\"find\":\"# DB\",\"replace\":\"# 데이터베이스\"}]}],\"new_files\":[]}");
                    var result = new ChatResult
                    {
                        Stop = StopKind.ToolUse,
                        Text = "",
                        Raw = new JArray(new JObject { ["type"] = "tool_use", ["id"] = "toolu_p", ["name"] = "propose_changes", ["input"] = input }),
                    };
                    result.ToolCalls.Add(new ToolCall("toolu_p", "propose_changes", input));
                    return result;
                }
                sink.OnText("제목을 바꾸는 변경안입니다.");
                return new ChatResult { Stop = StopKind.Completed, Text = "제목을 바꾸는 변경안입니다.", Raw = JArray.Parse("[{\"type\":\"text\",\"text\":\"제목을 바꾸는 변경안입니다.\"}]") };
            };
            _chat.Send("제목 바꿔줘");
        }

        private string Db => File.ReadAllText(Path.Combine(_notes, "db.md"));

        private ChangeProposal Proposal => _chat.Session.Messages[1].ToolCalls.Single().Proposal;

        [Fact]
        public void A_proposal_is_shown_and_written_only_when_applied()
        {
            AnswerWithProposal();
            string id = _chat.Session.Messages[1].Id;

            Assert.Equal("# DB\n\n장애 기록\n", Db);
            JObject shown = (JObject)_web.Last("chat.tool")["proposal"];
            Assert.Equal("db.md", (string)shown["files"][0]["path"]);
            Assert.Equal("pending", (string)shown["files"][0]["state"]);
            Assert.Contains("+# 데이터베이스", (string)shown["files"][0]["preview"]);

            _chat.HandleProposal(id, 0, 0, "apply");

            Assert.Equal("# 데이터베이스\n\n장애 기록\n", Db);
            Assert.Equal(ChangeState.Applied, Proposal.Files[0].State);
            Assert.Equal("applied", (string)_web.Last("chat.tool")["proposal"]["files"][0]["state"]);
            Assert.Empty(_host.Reloaded);   // 열려 있지 않은 파일은 다시 읽을 것이 없다
            Assert.StartsWith(Path.Combine(_host.ConfigDirectory, "backups"), Proposal.Files[0].BackupFile);

            JObject saved = JObject.Parse(FileOf(_notes, _chat.Session.Id));
            Assert.Equal("Applied", (string)saved["turns"][1]["steps"][0]["calls"][0]["proposal"]["files"][0]["state"]);
        }

        [Fact]
        public void The_next_question_tells_the_model_what_was_decided_once()
        {
            AnswerWithProposal();
            _chat.HandleProposal(_chat.Session.Messages[1].Id, 0, -1, "reject");
            Assert.Equal("# DB\n\n장애 기록\n", Db);

            Ask("고마워", "네");
            string sent = _provider.Requests.Last().Turns.Last().Text;
            Assert.StartsWith("<changes name=\"변경안 결과\">", sent);
            Assert.Contains(Proposal.Id + " db.md: 거절함", sent);
            Assert.EndsWith("고마워", sent);

            Ask("또", "네");
            Assert.DoesNotContain("<changes", _provider.Requests.Last().Turns.Last().Text);
            // 앞 질문의 알림은 이력에 그대로 남는다(앞부분을 고치지 않는다).
            Assert.Contains("<changes", _provider.Requests.Last().Turns[_provider.Requests.Last().Turns.Count - 3].Text);
        }

        [Fact]
        public void Unsaved_edits_in_Notepad_plus_plus_block_the_change()
        {
            AnswerWithProposal();
            string full = Path.Combine(_notes, "db.md");
            _host.EditorStates[full] = EditorFileState.Modified;

            _chat.HandleProposal(_chat.Session.Messages[1].Id, 0, 0, "apply");

            Assert.Equal(ChangeState.Failed, Proposal.Files[0].State);
            Assert.Contains("저장하지 않은 수정", Proposal.Files[0].Message);
            Assert.Equal("# DB\n\n장애 기록\n", Db);

            _host.EditorStates[full] = EditorFileState.Clean;   // 수정을 되돌렸다
            _chat.HandleProposal(_chat.Session.Messages[1].Id, 0, 0, "apply");

            Assert.Equal(ChangeState.Applied, Proposal.Files[0].State);
            Assert.Equal(new[] { full }, _host.Reloaded);
        }

        [Fact]
        public void The_diff_opens_in_a_new_tab_and_bad_actions_are_ignored()
        {
            AnswerWithProposal();
            string id = _chat.Session.Messages[1].Id;

            _chat.HandleProposal(id, 0, -1, "diff");
            _chat.HandleProposal(id, 0, 5, "apply");
            _chat.HandleProposal(id, 3, 0, "apply");
            _chat.HandleProposal(id, 0, 0, "delete");

            string tab = _host.NewDocuments.Single();
            Assert.StartsWith("diff:# 변경안 " + Proposal.Id, tab);
            Assert.Contains("-# DB\r\n+# 데이터베이스", tab);
            Assert.Equal(ChangeState.Pending, Proposal.Files[0].State);
            Assert.Equal("# DB\n\n장애 기록\n", Db);
        }

        // ── 되돌리기와 새 파일 (module-13, Design Ref: workspace-chat §15.7) ─────────

        [Fact]
        public void An_applied_proposal_is_reverted_in_one_step_and_can_be_applied_again()
        {
            AnswerWithProposal("{\"summary\":\"정리\",\"files\":[{\"path\":\"db.md\",\"edits\":[{\"find\":\"# DB\",\"replace\":\"# 데이터베이스\"}]}]," +
                               "\"new_files\":[{\"path\":\"요약/db.md\",\"content\":\"# 요약\\n장애\"}]}");
            string id = _chat.Session.Messages[1].Id;
            string summary = Path.Combine(_notes, "요약", "db.md");

            _chat.HandleProposal(id, 0, -1, "apply");
            Assert.Equal("# 데이터베이스\n\n장애 기록\n", Db);
            Assert.Equal("# 요약\r\n장애\r\n", File.ReadAllText(summary));
            Assert.True((bool)_web.Last("chat.tool")["proposal"]["files"][1]["created"]);

            _dialogs.ConfirmAnswer = false;
            _chat.HandleProposal(id, 0, -1, "revert");
            Assert.Equal("# 데이터베이스\n\n장애 기록\n", Db);   // 묻고, 아니라고 하면 그대로

            _dialogs.ConfirmAnswer = true;
            _chat.HandleProposal(id, 0, -1, "revert");

            Assert.Contains("2개", _dialogs.Confirms.Last());
            Assert.Equal("# DB\n\n장애 기록\n", Db);
            Assert.False(File.Exists(summary));
            Assert.All(Proposal.Files, file => Assert.Equal(ChangeState.Reverted, file.State));
            Assert.Equal("reverted", (string)_web.Last("chat.tool")["proposal"]["files"][0]["state"]);

            Ask("어떻게 됐어?", "되돌렸네요");
            string sent = _provider.Requests.Last().Turns.Last().Text;
            Assert.Contains("db.md: 적용했다가 되돌림", sent);
            Assert.Contains("요약/db.md: 만들었다가 되돌림", sent);

            _chat.HandleProposal(id, 0, 0, "apply");   // 되돌린 것은 다시 적용할 수 있다
            Assert.Equal("# 데이터베이스\n\n장애 기록\n", Db);
        }

        [Fact]
        public void A_file_changed_or_unsaved_after_applying_is_not_reverted()
        {
            AnswerWithProposal();
            string id = _chat.Session.Messages[1].Id;
            string full = Path.Combine(_notes, "db.md");
            _chat.HandleProposal(id, 0, 0, "apply");

            _host.EditorStates[full] = EditorFileState.Modified;
            _chat.HandleProposal(id, 0, -1, "revert");
            Assert.Equal(ChangeState.Applied, Proposal.Files[0].State);
            Assert.Contains("저장하지 않은 수정", Proposal.Files[0].Message);

            _host.EditorStates[full] = EditorFileState.NotOpen;
            File.WriteAllText(full, "# 데이터베이스\n사용자가 더 고침\n");
            _chat.HandleProposal(id, 0, -1, "revert");
            Assert.Equal(ChangeState.Applied, Proposal.Files[0].State);
            Assert.Contains("적용한 뒤에 파일이 바뀌어", Proposal.Files[0].Message);
            Assert.Equal("# 데이터베이스\n사용자가 더 고침\n", Db);
        }

        [Fact]
        public void A_created_file_round_trips_through_history_and_can_be_undone_after_reopening()
        {
            AnswerWithProposal("{\"summary\":\"새 문서\",\"files\":[],\"new_files\":[{\"path\":\"new.md\",\"content\":\"새 글\"}]}");
            _chat.HandleProposal(_chat.Session.Messages[1].Id, 0, 0, "apply");
            string conversation = _chat.Session.Id;
            _chat.NewConversation();
            _chat.OpenConversation(conversation);

            Assert.True(Proposal.Files[0].Created);
            Assert.Equal("새 글\r\n", Proposal.Files[0].Content);
            _chat.HandleProposal(_chat.Session.Messages[1].Id, 0, -1, "revert");

            Assert.False(File.Exists(Path.Combine(_notes, "new.md")));
        }

        [Fact]
        public void A_reopened_conversation_can_still_apply_its_proposal()
        {
            AnswerWithProposal();
            string conversation = _chat.Session.Id;
            _chat.NewConversation();
            _chat.OpenConversation(conversation);

            _chat.HandleProposal(_chat.Session.Messages[1].Id, 0, 0, "apply");

            Assert.Equal("# 데이터베이스\n\n장애 기록\n", Db);
        }

        [Fact]
        public void A_reference_opens_the_file_at_its_line()
        {
            _setup.SupportsTools = true;
            string root = MakeNotes();
            _chat.SetWorkFolder(root);
            AnswerWithOneSearch();
            _chat.Send("장애?");
            string id = _chat.Session.Messages[1].Id;

            _chat.OpenReference(id, 0, 0);
            _chat.OpenReference(id, 0, 9);   // 없는 근거
            _chat.OpenReference(id, 5, 0);
            _chat.OpenReference("nothing", 0, 0);

            Assert.Equal(new[] { Path.Combine(root, "db.md") + ":3" }, _host.OpenedFiles);
        }

        [Fact]
        public void Tool_steps_are_saved_and_sent_again_with_the_next_question()
        {
            _setup.SupportsTools = true;
            string root = MakeNotes();
            _chat.SetWorkFolder(root);
            AnswerWithOneSearch();
            _chat.Send("장애?");
            string id = _chat.Session.Id;

            JObject saved = JObject.Parse(FileOf(root, id));
            JObject call = (JObject)saved["turns"][1]["steps"][0]["calls"][0];
            Assert.Equal("search_text", (string)call["name"]);
            Assert.Equal("db.md", (string)call["refs"][0]["path"]);
            Assert.Equal(3, (int)call["refs"][0]["line"]);

            _chat.NewConversation();
            _chat.OpenConversation(id);
            Ask("고마워", "네");

            IReadOnlyList<ChatTurn> turns = _provider.Requests.Last().Turns;
            Assert.Equal(5, turns.Count);
            Assert.Equal("tool_use", (string)turns[1].Raw[1]["type"]);
            Assert.Equal("toolu_1", turns[2].ToolResults.Single().ToolUseId);
            Assert.Equal("db.md:3에 있습니다", (string)turns[3].Raw[0]["text"]);
            Assert.Equal("고마워", turns[4].Text);

            _chat.OpenReference(_chat.Session.Messages[1].Id, 0, 0);   // 다시 연 대화의 근거도 열린다
            Assert.Single(_host.OpenedFiles);
        }

        [Fact]
        public void The_loop_stops_at_the_tool_limit()
        {
            _setup.SupportsTools = true;
            _chat.SetWorkFolder(MakeNotes());
            int n = 0;
            _provider.Answer = (request, sink, cancellation) =>
            {
                var result = new ChatResult { Stop = StopKind.ToolUse, Text = "", Raw = new JArray() };
                result.ToolCalls.Add(new ToolCall("toolu_" + n++, "list_files", new JObject()));
                return result;
            };

            _chat.OnWebReady();
            _chat.Send("끝없이");

            // 상한에 닿아도 오류가 아니라 멈춘 답이다. [계속]이 붙는다. Design Ref: workspace-chat §15.7
            ChatMessage answer = _chat.Session.Messages[1];
            Assert.Equal(ChatMessageState.Completed, answer.State);
            Assert.True(answer.ToolLimitReached);
            Assert.Equal(ChatController.MaxToolCalls + 2, answer.ToolCalls.Count());
            Assert.True(answer.ToolCalls.Skip(ChatController.MaxToolCalls).All(call => call.IsError));   // 상한을 알린 것, 실행하지 않은 것
            Assert.Equal(ChatController.MaxToolCalls + 2, _provider.Requests.Count);
            Assert.Contains("계속할까요", (string)_web.Last("chat.done")["toolLimit"]);

            // [계속]: 새 질문으로 이어 가고, 이력의 모든 tool_use에 결과가 있다.
            n = 0;
            _provider.Answer = (request, sink, cancellation) =>
                new ChatResult { Stop = StopKind.Completed, Text = "다 봤습니다", Raw = JArray.Parse("[{\"type\":\"text\",\"text\":\"다 봤습니다\"}]") };
            _chat.ContinueTools();

            IReadOnlyList<ChatTurn> sent = _provider.Requests.Last().Turns;
            Assert.Equal(ChatText.ContinueToolsPrompt, sent.Last().Text);
            Assert.Equal(sent.Count(turn => turn.ToolResults != null), answer.Steps.Count);
            Assert.False(_chat.Session.Messages[3].ToolLimitReached);

            _chat.ContinueTools();   // 마지막 답이 멈춘 답이 아니면 아무 일도 없다
            Assert.Equal(4, _chat.Session.Messages.Count);
        }

        [Fact]
        public void A_model_without_tools_is_asked_again_without_them_and_remembered()
        {
            _setup.SupportsTools = true;
            _chat.SetWorkFolder(MakeNotes());
            _provider.Answer = (request, sink, cancellation) =>
            {
                if (request.Tools != null) throw new ProviderException(ProviderErrorKind.ToolsUnsupported, 400);
                return new ChatResult { Stop = StopKind.Completed, Text = "대화로만 답합니다" };
            };

            _chat.OnWebReady();
            _chat.Send("정리해줘");

            // 도구를 빼고 같은 질문을 다시 물었다. 작업 폴더 안내도 뺀다. Design Ref: workspace-chat §15.8
            Assert.Equal(2, _provider.Requests.Count);
            Assert.Null(_provider.Requests[1].Tools);
            Assert.Equal(ChatText.SystemPrompt, _provider.Requests[1].System);
            Assert.Equal(_provider.Requests[0].Turns.Count, _provider.Requests[1].Turns.Count);
            Assert.Equal(ChatMessageState.Completed, _chat.Session.Messages[1].State);
            Assert.Equal("info", (string)_web.Last("chat.notice")["kind"]);
            Assert.Contains("도구 호출을 지원하지 않아", (string)_web.Last("chat.notice")["text"]);

            // 같은 모델에는 다음부터 도구를 주지 않는다.
            _chat.Send("하나 더");
            Assert.Equal(3, _provider.Requests.Count);
            Assert.Null(_provider.Requests[2].Tools);
        }
    }

    /// <summary>Design Ref: workspace-chat §14.9, §14.14의 C14 - 답의 Markdown과 코드 블록 목록</summary>
    public sealed class ChatRendererTests
    {
        private readonly ChatRenderer _renderer = new ChatRenderer();

        [Theory]
        [InlineData("<script>alert(1)</script>")]
        [InlineData("<img src=x onerror=alert(1)>")]
        [InlineData("앞 <iframe src=\"https://example.com\"></iframe> 뒤")]
        public void Raw_HTML_in_an_answer_stays_as_text(string markdown)
        {
            string html = _renderer.Render(markdown).Html;

            Assert.DoesNotContain("<script", html);
            Assert.DoesNotContain("<img", html);
            Assert.DoesNotContain("<iframe", html);
            Assert.Contains("&lt;", html);
        }

        [Fact]
        public void The_viewer_still_passes_raw_HTML_through()
        {
            Assert.Contains("<b>굵게</b>", new AIMarkdownPlusPlus.Infrastructure.Markdown.MarkdownRenderer().Render("<b>굵게</b>"));
        }

        [Fact]
        public void Answers_have_no_line_numbers_and_code_blocks_carry_their_index()
        {
            RenderedAnswer rendered = _renderer.Render("# 제목\n\n```js\nlet a = 1;\n```\n\n    indented\n");

            Assert.DoesNotContain("data-line", rendered.Html);
            Assert.Equal(new[] { "js", "" }, rendered.CodeBlocks.Select(block => block.Language));
            Assert.Equal(new[] { "let a = 1;", "indented" }, rendered.CodeBlocks.Select(block => block.Text));
            Assert.Contains("<code class=\"language-js\" data-code=\"0\">", rendered.Html);
            Assert.Contains("data-code=\"1\"", rendered.Html);
        }

        [Fact]
        public void An_empty_answer_renders_to_nothing()
        {
            Assert.Same(RenderedAnswer.Empty, _renderer.Render(""));
        }

        [Fact]
        public void Line_endings_are_converted_for_the_editor()
        {
            Assert.Equal("a\r\nb\r\nc", ChatController.WithLineEnding("a\nb\r\nc", "\r\n"));
            Assert.Equal("a\nb\nc", ChatController.WithLineEnding("a\r\nb\rc", "\n"));
        }
    }

    /// <summary>Design Ref: workspace-chat §14.6, §14.14의 C8(SecretProtector), C9(설정), C16 - 키는 암호화해서만 저장하고 화면에 다시 보이지 않는다.</summary>
    public sealed class ApiKeyTests : TempFolderTests
    {
        private const string Key = "sk-ant-unit-test-0123456789";

        [Fact]
        public void A_protected_key_comes_back_only_on_this_account()
        {
            string cipher = SecretProtector.Protect(Key);
            string plain;

            Assert.DoesNotContain(Key, cipher);
            Assert.True(SecretProtector.TryUnprotect(cipher, out plain));
            Assert.Equal(Key, plain);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not base64 !!")]
        [InlineData("AAAAAAAAAAAAAAAA")]
        public void A_broken_or_foreign_value_is_refused_without_throwing(string cipher)
        {
            string plain;

            Assert.False(SecretProtector.TryUnprotect(cipher, out plain));
            Assert.Null(plain);
        }

        [Fact]
        public void The_dialog_edits_the_extensions_the_AI_may_read()
        {
            var settings = new PluginSettings();
            using (var dialog = new SettingsDialog(settings))
            {
                Assert.Equal("md, markdown, txt, sql", dialog.ToolExtensionsText);
                Assert.Equal(2000, dialog.ToolReadLinesValue);
                dialog.ToolExtensionsText = " md, sql, csv ";
                dialog.ToolReadLinesValue = 5000;
                dialog.ApplyTo(settings);
            }
            Assert.Equal("md, sql, csv", settings.ToolFileExtensions);
            Assert.Equal(5000, settings.ToolReadLines);

            using (var dialog = new SettingsDialog(settings))
            {
                Assert.Equal("md, sql, csv", dialog.ToolExtensionsText);
                dialog.ToolExtensionsText = "";
                dialog.ApplyTo(settings);
            }
            Assert.Equal(PluginSettings.DefaultToolFileExtensions, settings.ToolFileExtensions);
        }

        [Fact]
        public void The_dialog_saves_a_new_key_encrypted_and_never_shows_it_again()
        {
            var settings = new PluginSettings();
            using (var dialog = new SettingsDialog(new PluginSettings()))
            {
                dialog.TypeClaudeKey("  " + Key + "  ");
                dialog.ApplyTo(settings);
            }

            string plain;
            Assert.True(SecretProtector.TryUnprotect(settings.ProtectedKeys["claude"], out plain));
            Assert.Equal(Key, plain);

            var store = new JsonSettingsStore(MakeFolder("config"));
            store.Update(changed => changed.ProtectedKeys["claude"] = settings.ProtectedKeys["claude"]);
            Assert.DoesNotContain(Key, File.ReadAllText(Path.Combine(Temp, "config", JsonSettingsStore.FileName)));

            using (var dialog = new SettingsDialog(settings))
            {
                Assert.DoesNotContain(Key, dialog.VisibleText());
                Assert.Contains("저장됨", dialog.VisibleText());
            }
        }

        [Fact]
        public void Leaving_the_key_empty_keeps_the_stored_key_and_clearing_removes_it()
        {
            var settings = new PluginSettings();
            settings.ProtectedKeys["claude"] = SecretProtector.Protect(Key);
            string stored = settings.ProtectedKeys["claude"];

            using (var dialog = new SettingsDialog(settings))
            {
                dialog.ApplyTo(settings);
            }
            Assert.Equal(stored, settings.ProtectedKeys["claude"]);

            using (var dialog = new SettingsDialog(settings))
            {
                dialog.ClearClaudeKey();
                dialog.ApplyTo(settings);
            }
            Assert.False(settings.ProtectedKeys.ContainsKey("claude"));
        }

        [Fact]
        public void The_dialog_keeps_a_provider_it_does_not_know()
        {
            var settings = new PluginSettings { AiProvider = "someday", ClaudeModel = "claude-sonnet-5-5" };

            using (var dialog = new SettingsDialog(settings))
            {
                dialog.ApplyTo(settings);
            }

            Assert.Equal("someday", settings.AiProvider);
            Assert.Equal("claude-sonnet-5-5", settings.ClaudeModel);
        }

        // ── module-9: OpenAI 호환과 [연결 확인] ─────────────────────────────────

        private sealed class FakeProbe : IAiConnectionProbe
        {
            public AiConnectionInfo Seen;
            public AiConnectionResult Result = new AiConnectionResult { Ok = true, Message = "연결됨 · 모델 2개", Models = new[] { "llama3.2", "qwen3" } };

            public Task<AiConnectionResult> CheckAsync(AiConnectionInfo info, CancellationToken cancellation)
            {
                Seen = info;
                return Task.FromResult(Result);
            }
        }

        [Fact]
        public void The_dialog_saves_the_OpenAI_compatible_endpoint_model_and_optional_key()
        {
            var settings = new PluginSettings();
            using (var dialog = new SettingsDialog(settings))
            {
                dialog.SelectProvider(PluginSettings.OpenAiProviderName);
                Assert.True(dialog.IsOpenAiVisible);
                dialog.TypeOpenAi(" http://localhost:1234/v1 ", "");
                dialog.ApplyTo(settings);
            }

            Assert.Equal("openai-compatible", settings.AiProvider);
            Assert.Equal("http://localhost:1234/v1", settings.OpenAiBaseUrl);
            Assert.False(settings.ProtectedKeys.ContainsKey("openai-compatible"));

            using (var dialog = new SettingsDialog(settings))
            {
                dialog.TypeOpenAi("https://api.openai.com/v1", Key);
                dialog.ApplyTo(settings);
                Assert.DoesNotContain(Key, settings.ProtectedKeys["openai-compatible"]);
            }
        }

        [Fact]
        public async Task Connection_check_fills_the_model_list_and_keeps_a_typed_model()
        {
            var probe = new FakeProbe();
            var settings = new PluginSettings { AiProvider = "openai-compatible" };
            settings.ProtectedKeys["openai-compatible"] = SecretProtector.Protect(Key);

            using (var dialog = new SettingsDialog(settings, probe))
            {
                await dialog.CheckConnectionAsync();

                Assert.Equal("openai-compatible", probe.Seen.Provider);
                Assert.Equal(PluginSettings.DefaultOpenAiBaseUrl, probe.Seen.BaseUrl);
                Assert.Equal(settings.ProtectedKeys["openai-compatible"], probe.Seen.StoredKey);   // 키는 암호문으로 넘긴다
                Assert.Equal("", probe.Seen.TypedKey);
                Assert.Equal(new[] { "llama3.2", "qwen3" }, dialog.ModelChoices);
                Assert.Equal("llama3.2", dialog.ModelText);   // 비어 있으면 첫 모델
                Assert.Contains("모델 2개", dialog.CheckStatus);

                dialog.SelectProvider("claude");
                Assert.Equal("", dialog.CheckStatus);          // 공급자를 바꾸면 앞의 결과는 지운다
                await dialog.CheckConnectionAsync();
                Assert.Equal(PluginSettings.DefaultClaudeModel, dialog.ModelText);   // 적어 둔 모델은 그대로
            }
        }

        [Fact]
        public async Task A_failed_check_leaves_the_model_list_alone()
        {
            var probe = new FakeProbe { Result = new AiConnectionResult { Message = "Ollama(또는 LM Studio)가 실행 중이 아닌 것 같습니다." } };
            using (var dialog = new SettingsDialog(new PluginSettings { AiProvider = "openai-compatible" }, probe))
            {
                await dialog.CheckConnectionAsync();

                Assert.Empty(dialog.ModelChoices);
                Assert.Contains("실행 중이 아닌", dialog.CheckStatus);
            }
        }

        [Fact]
        public void Old_settings_files_get_empty_AI_settings()
        {
            string folder = MakeFolder("old");
            File.WriteAllText(Path.Combine(folder, JsonSettingsStore.FileName),
                "{\"SchemaVersion\":2,\"AiEnabled\":true,\"ProtectedKeys\":null,\"AiNoticeAccepted\":null}");

            PluginSettings settings = new JsonSettingsStore(folder).Current;

            Assert.Equal("", settings.AiProvider);
            Assert.Equal(PluginSettings.DefaultClaudeModel, settings.ClaudeModel);
            Assert.Empty(settings.ProtectedKeys);
            Assert.Empty(settings.AiNoticeAccepted);
        }

        // ── 설정 → 공급자 ────────────────────────────────────────────────────

        [Fact]
        public void The_factory_names_what_is_missing()
        {
            var factory = new ProviderFactory(null, () => { throw new InvalidOperationException("no network in tests"); });
            var settings = new PluginSettings();

            Assert.Equal("no-provider", factory.Resolve(settings).Reason);

            settings.AiProvider = "claude";
            Assert.Equal("no-key", factory.Resolve(settings).Reason);

            settings.ProtectedKeys["claude"] = "AAAAAAAAAAAAAAAA";
            Assert.Equal("bad-key", factory.Resolve(settings).Reason);

            settings.ProtectedKeys["claude"] = SecretProtector.Protect(Key);
            settings.ClaudeModel = "";
            Assert.Equal("no-model", factory.Resolve(settings).Reason);

            settings.ClaudeModel = "claude-opus-5-5";
            ProviderSetup setup = factory.Resolve(settings);
            Assert.True(setup.IsReady);
            Assert.Equal("api.anthropic.com", setup.NoticeTarget);
            Assert.Equal("claude-opus-5-5", setup.Model);
        }

        [Fact]
        public void An_OpenAI_compatible_server_needs_no_key_and_only_remote_hosts_need_the_notice()
        {
            var factory = new ProviderFactory(null, () => { throw new InvalidOperationException("no network in tests"); });
            var settings = new PluginSettings { AiProvider = "openai-compatible" };

            Assert.Equal("no-model", factory.Resolve(settings).Reason);   // 키 없이도 모델만 있으면 된다

            settings.OpenAiModel = "llama3.2";
            ProviderSetup local = factory.Resolve(settings);
            Assert.True(local.IsReady);
            Assert.True(local.Local);
            Assert.Null(local.NoticeTarget);
            Assert.Equal("Ollama", local.DisplayName);

            settings.OpenAiBaseUrl = "https://api.openai.com/v1";
            ProviderSetup remote = factory.Resolve(settings);
            Assert.False(remote.Local);
            Assert.Equal("api.openai.com", remote.NoticeTarget);
            Assert.Equal("OpenAI", remote.DisplayName);

            settings.ProtectedKeys["openai-compatible"] = "AAAAAAAAAAAAAAAA";
            Assert.Equal("bad-key", factory.Resolve(settings).Reason);

            settings.OpenAiBaseUrl = "localhost:11434";
            Assert.Equal("bad-endpoint", factory.Resolve(settings).Reason);
        }

        [Fact]
        public void A_local_server_that_is_not_running_gets_its_own_advice()
        {
            string local = ChatText.Describe(new ProviderException(ProviderErrorKind.Network), local: true);
            string remote = ChatText.Describe(new ProviderException(ProviderErrorKind.Network));

            Assert.Contains("Ollama", local);
            Assert.DoesNotContain("Ollama", remote);
            Assert.Contains("ollama pull", ChatText.Describe(new ProviderException(ProviderErrorKind.ModelNotFound, 404), local: true));
        }

        [Fact]
        public async Task The_smoke_provider_needs_no_settings_and_streams_a_whole_answer()
        {
            ProviderSetup setup = new ProviderFactory("fake").Resolve(new PluginSettings());
            var sink = new RecordingSink();

            ChatResult result = await setup.Create().StreamAsync(
                new ChatRequest { Model = setup.Model, Turns = new[] { new ChatTurn(ChatRole.User, "ping") } },
                sink, CancellationToken.None);

            Assert.True(setup.IsReady);
            Assert.Null(setup.NoticeTarget);
            Assert.Equal(StopKind.Completed, result.Stop);
            Assert.Equal(result.Text, sink.Text.ToString());
        }
    }
}
