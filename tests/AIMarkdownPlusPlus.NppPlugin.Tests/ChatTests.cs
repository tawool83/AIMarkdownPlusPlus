using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Chat;
using AIMarkdownPlusPlus.Core.Providers;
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
            public string ConfigDirectory => @"C:\config";
            public DocumentInfo GetCurrentDocument() { return new DocumentInfo("1", "new 1"); }
            public bool IsDarkMode() { return false; }
            public void OpenExternal(string target) { }
        }

        private sealed class FakeEditor : IEditorGateway
        {
            public string GetText() { return ""; }
            public long GetTextLength() { return 0; }
            public int GetLineCount() { return 1; }
            public int GetLinesOnScreen() { return 40; }
            public int GetFirstVisibleDocLine() { return 0; }
            public void SetFirstVisibleDocLine(int line) { }
        }

        private sealed class FakeWeb : IWebBridge
        {
            public readonly List<KeyValuePair<string, JObject>> Posts = new List<KeyValuePair<string, JObject>>();
            public bool IsReady { get; set; } = true;
            public void On(string type, Action<JObject> handler) { }
            public void Post(string type, object payload) { Posts.Add(new KeyValuePair<string, JObject>(type, JObject.FromObject(payload))); }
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
        }

        private readonly FakeWeb _web = new FakeWeb();
        private readonly FakeDialogs _dialogs = new FakeDialogs();
        private readonly FakeUi _ui = new FakeUi();
        private readonly FakeProvider _provider = new FakeProvider();
        private readonly JsonSettingsStore _settings;
        private readonly Queue<Action> _pending = new Queue<Action>();
        private ProviderSetup _setup;
        private bool _deferred;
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

            var context = new ModuleContext(new FakeHost(), new FakeEditor(), _web, new FakePage(), _settings,
                new FakeClipboard(), _dialogs, _ui);
            _chat = new ChatController(context, settings => _setup, action =>
            {
                if (_deferred) _pending.Enqueue(action);
                else action();
            });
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
            Assert.Equal("안녕하세요", (string)LastDone["text"]);
            Assert.False((bool)_web.Last("chat.state")["busy"]);
            Assert.Null(_ui.Only.Callback);   // 화면 갱신 타이머도 멈췄다
        }

        [Fact]
        public void The_timer_sends_what_has_arrived_so_far()
        {
            _deferred = true;
            _provider.Answer = (request, sink, cancellation) =>
            {
                sink.OnText("앞부분");
                return new ChatResult { Stop = StopKind.Completed, Text = "앞부분 뒷부분" };
            };

            _chat.Send("질문");
            // 공급자를 아직 돌리지 않고, 결과 대신 조각만 먼저 넣는다.
            Action provider = _pending.Dequeue();
            _ui.Only.Tick();
            Assert.Equal(1, _web.Count("chat.delta"));
            Assert.Equal("", (string)_web.Last("chat.delta")["text"]);

            provider();
            Assert.Equal("앞부분 뒷부분", (string)LastDone["text"]);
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
            Assert.Equal("받은 데까지", (string)LastDone["text"]);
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
            Assert.Equal("중간까지", (string)LastDone["text"]);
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

        [Fact]
        public void A_reloaded_page_gets_the_whole_conversation()
        {
            _chat.Send("질문");
            _web.Posts.Clear();

            _chat.OnWebReady();

            JArray turns = (JArray)_web.Last("chat.conversation")["turns"];
            Assert.Equal(new[] { "user", "assistant" }, turns.Select(turn => (string)turn["role"]));
            Assert.Equal("completed", (string)turns[1]["state"]);
            Assert.Equal(1, _web.Count("chat.state"));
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
