using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>
    /// 대화의 진행: 질문을 받아 공급자에게 보내고, 흘러오는 답을 채팅 패널에 전한다.
    /// Design Ref: workspace-chat §14.7, §14.10, §14.12
    ///
    /// 공개 멤버는 모두 UI 스레드에서 부른다. 공급자 호출만 다른 스레드에서 돌고 결과는 UI 스레드로 돌아온다.
    /// 한 번에 요청은 하나다. 받는 중에 온 질문은 무시한다.
    /// 로그에는 공급자, 모델, 끝난 이유, 토큰 수만 남긴다. 키, 질문, 답은 남기지 않는다.
    /// </summary>
    public sealed class ChatController
    {
        /// <summary>받는 동안 화면을 고치는 간격.</summary>
        private const int FlushMs = 80;

        /// <summary>스트리밍이라 시간 제한 걱정이 없다. 낮게 잡으면 답이 중간에 끊긴다.</summary>
        private const int MaxTokens = 64000;

        /// <summary>요청 한 건. 공급자가 백그라운드에서 조각을 넣고, UI 타이머가 꺼내 간다.</summary>
        private sealed class Run : IChatStreamSink
        {
            private readonly object _gate = new object();
            private readonly StringBuilder _text = new StringBuilder();
            private bool _thinking;
            private bool _dirty = true;

            public ChatMessage Answer;
            public ProviderSetup Setup;
            public CancellationTokenSource Cancellation = new CancellationTokenSource();
            public Stopwatch Clock = Stopwatch.StartNew();

            public void OnText(string text)
            {
                lock (_gate)
                {
                    _text.Append(text);
                    _dirty = true;
                }
            }

            public void OnThinking(bool active)
            {
                lock (_gate)
                {
                    _thinking = active;
                    _dirty = true;
                }
            }

            /// <summary>지난번에 꺼낸 뒤로 바뀐 것이 있으면 true.</summary>
            public bool Take(out string text, out bool thinking)
            {
                lock (_gate)
                {
                    text = _text.ToString();
                    thinking = _thinking;
                    bool dirty = _dirty;
                    _dirty = false;
                    return dirty;
                }
            }

            public string Text
            {
                get { lock (_gate) return _text.ToString(); }
            }
        }

        private readonly ModuleContext _context;
        private readonly Func<PluginSettings, ProviderSetup> _resolve;
        private readonly Action<Action> _background;
        private readonly ChatSession _session = new ChatSession();
        private readonly IUiTimer _timer;
        private Run _run;

        /// <param name="resolve">설정 → 공급자. 테스트는 가짜 공급자를 주는 것을 넘긴다.</param>
        /// <param name="background">공급자 호출을 돌릴 곳. 기본값은 스레드 풀이다.</param>
        public ChatController(
            ModuleContext context,
            Func<PluginSettings, ProviderSetup> resolve,
            Action<Action> background = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
            _background = background ?? (action => Task.Run(action));
            _timer = context.Ui.CreateTimer();
        }

        public ChatSession Session => _session;

        public bool IsBusy => _run != null;

        /// <summary>채팅 패널이 준비됐다. 새로 로드된 페이지는 아무것도 모르므로 전부 다시 보낸다.</summary>
        public void OnWebReady()
        {
            PostState();
            PostConversation();
        }

        public void OnSettingsChanged(PluginSettings settings)
        {
            // AI를 끄면 진행 중인 요청도 멈춘다. 그 밖의 변경(공급자, 모델, 키)은 다음 요청부터 쓴다.
            if (!settings.AiEnabled) Cancel();
            PostState();
        }

        /// <summary>질문을 보낸다. 보낼 수 없는 상태면 아무것도 하지 않는다. 어느 쪽이든 chat.state를 다시 보낸다.</summary>
        public void Send(string text)
        {
            try
            {
                StartExchange((text ?? "").Trim());
            }
            finally
            {
                // 웹은 보내기를 누른 뒤 이 메시지를 기다린다.
                PostState();
            }
        }

        public void Cancel()
        {
            Run run = _run;
            if (run != null) run.Cancellation.Cancel();
        }

        /// <summary>끝까지 오지 않은 마지막 답(오류, 중단, 거절)의 질문을 다시 보낸다.</summary>
        public void Retry()
        {
            if (_run != null) return;

            string question = _session.RemoveLastFailedExchange();
            if (question == null) return;

            PostConversation();
            Send(question);
        }

        /// <summary>대화를 비운다. 받는 중이던 답은 버린다.</summary>
        public void NewConversation()
        {
            Abandon();
            _session.Clear();
            PostConversation();
            PostState();
        }

        public void Shutdown()
        {
            Abandon();
            _timer.Dispose();
        }

        // ── 보내기 ───────────────────────────────────────────────────────────

        private void StartExchange(string question)
        {
            if (question.Length == 0 || _run != null) return;

            PluginSettings settings = _context.Settings.Current;
            if (!settings.AiEnabled) return;

            ProviderSetup setup = _resolve(settings);
            if (!setup.IsReady) return;
            if (!ConfirmNotice(setup, settings)) return;

            ChatMessage answer;
            ChatMessage user = _session.AddExchange(question, out answer);
            answer.Provider = setup.Name;
            answer.Model = setup.Model;

            var request = new ChatRequest
            {
                Model = setup.Model,
                System = ChatText.SystemPrompt,
                Turns = _session.BuildHistory(user),
                MaxTokens = MaxTokens,
            };

            var run = new Run { Answer = answer, Setup = setup };
            _run = run;

            PostTurn(user);
            PostTurn(answer);
            _timer.Start(FlushMs, Flush);

            CancellationToken cancellation = run.Cancellation.Token;
            _background(() =>
            {
                ChatResult result = null;
                Exception failure = null;
                try
                {
                    // 평문 키는 여기서 풀려 공급자 안에만 있다가 요청이 끝나면 사라진다.
                    IAiProvider provider = setup.Create();
                    result = provider.StreamAsync(request, run, cancellation).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                _context.Ui.Post(() => Complete(run, result, failure));
            });
        }

        /// <summary>
        /// 외부 서버로 처음 보내기 전에 무엇이 나가는지 알리고 확인을 받는다. Design Ref: workspace-chat §14.8 (FR-30)
        /// </summary>
        private bool ConfirmNotice(ProviderSetup setup, PluginSettings settings)
        {
            string target = setup.NoticeTarget;
            if (target == null) return true;
            if (settings.AiNoticeAccepted.Any(accepted => string.Equals(accepted, target, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (!_context.Dialogs.Confirm(ChatText.Notice(target)))
            {
                Logger.Info("Chat: the user declined to send to " + target);
                return false;
            }

            _context.Settings.Update(changed => changed.AiNoticeAccepted.Add(target));
            Logger.Info("Chat: the user accepted sending to " + target);
            return true;
        }

        // ── 받기 ─────────────────────────────────────────────────────────────

        private void Flush()
        {
            Run run = _run;
            if (run == null) return;

            string text;
            bool thinking;
            if (run.Take(out text, out thinking))
            {
                run.Answer.Text = text;
                if (_context.Web.IsReady) _context.Web.Post("chat.delta", new { id = run.Answer.Id, text, thinking });
            }
            _timer.Start(FlushMs, Flush);
        }

        private void Complete(Run run, ChatResult result, Exception failure)
        {
            // 그 사이 대화를 비웠으면 늦게 온 결과는 버린다.
            if (!ReferenceEquals(run, _run)) return;

            _run = null;
            _timer.Stop();
            long elapsed = run.Clock.ElapsedMilliseconds;
            ChatMessage answer = run.Answer;
            string prefix = "provider=" + run.Setup.Name + ", model=" + run.Setup.Model;

            if (result != null)
            {
                answer.Text = result.Text ?? "";
                answer.Raw = result.Raw;
                if (!string.IsNullOrEmpty(result.Model)) answer.Model = result.Model;
                answer.State = result.Stop == StopKind.MaxTokens ? ChatMessageState.MaxTokens
                    : result.Stop == StopKind.Refused ? ChatMessageState.Refused
                    : ChatMessageState.Completed;

                Logger.Info("Chat request done: " + prefix + ", served=" + result.Model + ", stop=" + result.Stop +
                            ", request_id=" + result.RequestId + ", in=" + result.InputTokens +
                            ", out=" + result.OutputTokens + ", cacheRead=" + result.CacheReadTokens +
                            ", ms=" + elapsed +
                            (result.Diagnostics.Count > 0 ? ", unknown=" + string.Join("|", result.Diagnostics) : ""));
            }
            else
            {
                // 받은 데까지는 화면에 남긴다.
                answer.Text = run.Text;

                var provider = failure as ProviderException;
                if (failure is OperationCanceledException)
                {
                    answer.State = ChatMessageState.Cancelled;
                    Logger.Info("Chat request cancelled: " + prefix + ", ms=" + elapsed);
                }
                else if (provider != null)
                {
                    answer.State = ChatMessageState.Error;
                    answer.Error = ChatText.Describe(provider);
                    // 서버가 준 오류 글에는 요청 내용이 섞여 올 수 있어 남기지 않는다.
                    Logger.Info("Chat request failed: " + prefix + ", kind=" + provider.Kind +
                                ", status=" + provider.StatusCode + ", type=" + provider.ErrorType +
                                ", code=" + provider.ErrorCode + ", request_id=" + provider.RequestId +
                                ", cause=" + (provider.InnerException != null ? provider.InnerException.GetType().Name : "") +
                                ", ms=" + elapsed);
                }
                else
                {
                    answer.State = ChatMessageState.Error;
                    answer.Error = "요청을 처리하지 못했습니다. 자세한 내용은 로그를 확인해 주세요.";
                    Logger.Error("Chat request failed unexpectedly: " + prefix + ", ms=" + elapsed, failure);
                }
            }

            run.Cancellation.Dispose();

            if (_context.Web.IsReady)
            {
                _context.Web.Post("chat.done", new
                {
                    id = answer.Id,
                    text = answer.Text,
                    state = answer.StateName,
                    error = answer.Error,
                });
            }
            PostState();
        }

        /// <summary>진행 중인 요청을 취소하고 결과를 기다리지 않는다.</summary>
        private void Abandon()
        {
            Run run = _run;
            if (run == null) return;

            _run = null;
            _timer.Stop();
            run.Answer.Text = run.Text;
            run.Answer.State = ChatMessageState.Cancelled;
            run.Cancellation.Cancel();
        }

        // ── 웹으로 ───────────────────────────────────────────────────────────

        private void PostState()
        {
            if (!_context.Web.IsReady) return;

            PluginSettings settings = _context.Settings.Current;
            ProviderSetup setup = _resolve(settings);
            _context.Web.Post("chat.state", new
            {
                ready = settings.AiEnabled && setup.IsReady,
                reason = setup.Reason,
                provider = setup.DisplayName,
                model = setup.Model,
                busy = _run != null,
            });
        }

        private void PostConversation()
        {
            if (!_context.Web.IsReady) return;

            _context.Web.Post("chat.conversation", new
            {
                turns = _session.Messages.Select(Describe).ToArray(),
            });
        }

        private void PostTurn(ChatMessage message)
        {
            if (_context.Web.IsReady) _context.Web.Post("chat.turn", Describe(message));
        }

        private static object Describe(ChatMessage message)
        {
            return new
            {
                id = message.Id,
                role = message.Role == ChatRole.User ? "user" : "assistant",
                text = message.Text,
                state = message.StateName,
                error = message.Error,
            };
        }
    }
}
