using System;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Infrastructure.Settings;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>설정으로 정해진, 지금 쓸 공급자.</summary>
    public sealed class ProviderSetup
    {
        /// <summary>대화할 수 없는 이유: "no-provider", "no-key", "bad-key", "no-model". 할 수 있으면 null.</summary>
        public string Reason { get; set; }

        /// <summary>공급자 이름. 로그와 말풍선에 적힌다.</summary>
        public string Name { get; set; }

        /// <summary>화면에 보이는 이름.</summary>
        public string DisplayName { get; set; }

        public string Model { get; set; }

        /// <summary>내용이 전송되는 외부 서버의 이름. 처음 보낼 때 이 이름으로 확인을 받는다. 외부로 나가지 않으면 null.</summary>
        public string NoticeTarget { get; set; }

        /// <summary>공급자를 만든다. 평문 키는 이때 풀어서 공급자에게만 넘긴다.</summary>
        public Func<IAiProvider> Create { get; set; }

        public bool IsReady => Reason == null;
    }

    /// <summary>
    /// 설정 → 공급자. Design Ref: workspace-chat §14.2, §14.6
    /// HTTP 창구는 하나를 만들어 계속 쓴다.
    /// </summary>
    public sealed class ProviderFactory : IDisposable
    {
        /// <summary>
        /// smoke test(AIMDPP_SMOKE=1)에서만 읽는 변수.
        /// "fake": 네트워크 없이 정해진 글을 흘려보내는 가짜 공급자를 쓴다.
        /// "badkey": 틀린 키로 실제 서버를 한 번 부른다. 사람이 TLS와 오류 처리를 확인할 때만 쓴다.
        /// </summary>
        public const string SmokeVariable = "AIMDPP_SMOKE_AI";

        private const string ClaudeHost = "api.anthropic.com";

        private readonly string _smokeMode;
        private readonly Func<HttpSender> _createSender;
        private HttpSender _sender;

        /// <param name="createSender">HTTP 창구를 만든다. 테스트는 네트워크에 나가지 않는 것을 준다.</param>
        public ProviderFactory(string smokeMode = null, Func<HttpSender> createSender = null)
        {
            _smokeMode = string.IsNullOrEmpty(smokeMode) ? null : smokeMode;
            _createSender = createSender ?? HttpSender.CreateDefault;
        }

        /// <summary>환경 변수를 보고 만든다. smoke test가 아니면 변수를 읽지 않는다.</summary>
        public static ProviderFactory FromEnvironment()
        {
            bool smoke = Environment.GetEnvironmentVariable("AIMDPP_SMOKE") == "1";
            return new ProviderFactory(smoke ? Environment.GetEnvironmentVariable(SmokeVariable) : null);
        }

        public ProviderSetup Resolve(PluginSettings settings)
        {
            if (_smokeMode == "fake")
            {
                return new ProviderSetup
                {
                    Name = SmokeProvider.ProviderName,
                    DisplayName = "Smoke",
                    Model = "smoke-model",
                    Create = () => new SmokeProvider(),
                };
            }
            if (_smokeMode == "badkey")
            {
                return new ProviderSetup
                {
                    Name = ClaudeProvider.ProviderName,
                    DisplayName = "Claude",
                    Model = PluginSettings.DefaultClaudeModel,
                    Create = () => new ClaudeProvider(Sender(), "sk-ant-invalid-smoke-test"),
                };
            }

            if (settings.AiProvider != PluginSettings.ClaudeProviderName)
            {
                return new ProviderSetup { Reason = "no-provider" };
            }

            var setup = new ProviderSetup
            {
                Name = ClaudeProvider.ProviderName,
                DisplayName = "Claude",
                Model = settings.ClaudeModel,
                NoticeTarget = ClaudeHost,
            };

            string cipher;
            if (!settings.ProtectedKeys.TryGetValue(PluginSettings.ClaudeProviderName, out cipher) || string.IsNullOrEmpty(cipher))
            {
                setup.Reason = "no-key";
                return setup;
            }

            string probe;
            if (!SecretProtector.TryUnprotect(cipher, out probe))
            {
                // 다른 PC나 다른 Windows 계정에서 저장한 키다.
                setup.Reason = "bad-key";
                return setup;
            }
            if (string.IsNullOrEmpty(settings.ClaudeModel))
            {
                setup.Reason = "no-model";
                return setup;
            }

            setup.Create = () =>
            {
                string key;
                if (!SecretProtector.TryUnprotect(cipher, out key)) key = "";
                return new ClaudeProvider(Sender(), key);
            };
            return setup;
        }

        public void Dispose()
        {
            if (_sender != null) _sender.Dispose();
            _sender = null;
        }

        private HttpSender Sender()
        {
            return _sender ?? (_sender = _createSender());
        }
    }

    /// <summary>smoke test용 공급자. 네트워크에 나가지 않고 정해진 글을 조각내 흘려보낸다.</summary>
    internal sealed class SmokeProvider : IAiProvider
    {
        public const string ProviderName = "smoke";
        /// <summary>Markdown 표시와 코드 블록을 확인할 수 있게 제목, 목록, 코드 블록을 담는다.</summary>
        public const string Answer =
            "## Smoke answer\n\nThis is a **streamed** answer from the smoke provider. 스트리밍 확인용 답변입니다.\n\n" +
            "- one\n- two\n\n```powershell\nGet-Date\nWrite-Output \"done\"\n```\n\n<script>alert(1)</script> stays as text.\n";

        public string Name => ProviderName;

        public async Task<ChatResult> StreamAsync(ChatRequest request, IChatStreamSink sink, CancellationToken cancellation)
        {
            sink.OnThinking(true);
            await Task.Delay(150, cancellation).ConfigureAwait(false);
            sink.OnThinking(false);

            for (int i = 0; i < Answer.Length; i += 9)
            {
                cancellation.ThrowIfCancellationRequested();
                sink.OnText(Answer.Substring(i, Math.Min(9, Answer.Length - i)));
                await Task.Delay(40, cancellation).ConfigureAwait(false);
            }

            return new ChatResult
            {
                Stop = StopKind.Completed,
                Text = Answer,
                Model = request.Model,
                InputTokens = request.Turns.Count,
                OutputTokens = Answer.Length,
            };
        }
    }
}
