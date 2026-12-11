using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Newtonsoft.Json.Linq;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>설정으로 정해진, 지금 쓸 공급자.</summary>
    public sealed class ProviderSetup
    {
        /// <summary>대화할 수 없는 이유: "no-provider", "no-key", "bad-key", "no-model", "bad-endpoint". 할 수 있으면 null.</summary>
        public string Reason { get; set; }

        /// <summary>공급자 이름. 로그와 말풍선에 적힌다.</summary>
        public string Name { get; set; }

        /// <summary>화면에 보이는 이름.</summary>
        public string DisplayName { get; set; }

        public string Model { get; set; }

        /// <summary>내용이 전송되는 외부 서버의 이름. 처음 보낼 때 이 이름으로 확인을 받는다. 외부로 나가지 않으면 null.</summary>
        public string NoticeTarget { get; set; }

        /// <summary>이 PC 안의 서버(Ollama, LM Studio)인가. 오류 안내가 달라진다.</summary>
        public bool Local { get; set; }

        /// <summary>
        /// 작업 폴더의 도구를 줄 수 있는가. Claude와 OpenAI 호환 모두 준다. 모델이 도구를 받지 않으면
        /// ChatController가 도구 없이 다시 묻고 그 모델을 기억한다. Design Ref: workspace-chat §15.2, §15.8
        /// </summary>
        public bool SupportsTools { get; set; }

        /// <summary>공급자를 만든다. 평문 키는 이때 풀어서 공급자에게만 넘긴다.</summary>
        public Func<IAiProvider> Create { get; set; }

        public bool IsReady => Reason == null;
    }

    /// <summary>
    /// 설정 → 공급자. Design Ref: workspace-chat §14.2, §14.5, §14.6
    /// HTTP 창구는 하나를 만들어 계속 쓴다. 설정 창의 [연결 확인]도 여기서 한다.
    /// </summary>
    public sealed class ProviderFactory : IDisposable, IAiConnectionProbe
    {
        /// <summary>
        /// smoke test(AIMDPP_SMOKE=1)에서만 읽는 변수.
        /// "fake": 네트워크 없이 정해진 글을 흘려보내는 가짜 공급자를 쓴다.
        /// "badkey": 틀린 키로 실제 서버를 한 번 부른다. 사람이 TLS와 오류 처리를 확인할 때만 쓴다.
        /// "settings": 설정 파일의 공급자를 그대로 쓴다. 이 PC의 가짜 OpenAI 호환 서버로 끝까지 확인할 때 쓴다.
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
                    SupportsTools = true,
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

            if (settings.AiProvider == PluginSettings.OpenAiProviderName) return ResolveOpenAi(settings);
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
                SupportsTools = true,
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

        /// <summary>OpenAI 호환. 키는 있어도 되고 없어도 된다(로컬 서버). Design Ref: workspace-chat §14.5</summary>
        private ProviderSetup ResolveOpenAi(PluginSettings settings)
        {
            string baseUrl = settings.OpenAiBaseUrl;
            var setup = new ProviderSetup
            {
                Name = OpenAiCompatibleProvider.ProviderName,
                DisplayName = DisplayNameOf(baseUrl),
                Model = settings.OpenAiModel,
                Local = OpenAiCompatibleProvider.IsLocal(baseUrl),
                SupportsTools = true,
            };

            if (!OpenAiCompatibleProvider.IsValidBaseUrl(baseUrl))
            {
                setup.Reason = "bad-endpoint";
                return setup;
            }
            // 이 PC 밖으로 나가는 주소만 처음 보낼 때 확인을 받는다. Design Ref: workspace-chat §14.8
            if (!setup.Local) setup.NoticeTarget = new Uri(baseUrl).Host;

            string cipher;
            settings.ProtectedKeys.TryGetValue(PluginSettings.OpenAiProviderName, out cipher);
            string probe;
            if (!string.IsNullOrEmpty(cipher) && !SecretProtector.TryUnprotect(cipher, out probe))
            {
                setup.Reason = "bad-key";
                return setup;
            }
            if (string.IsNullOrEmpty(settings.OpenAiModel))
            {
                setup.Reason = "no-model";
                return setup;
            }

            setup.Create = () => new OpenAiCompatibleProvider(Sender(), baseUrl, Unprotect(cipher));
            return setup;
        }

        /// <summary>엔드포인트로 짐작한 이름. 화면의 "공급자 · 모델" 표시에만 쓴다.</summary>
        internal static string DisplayNameOf(string baseUrl)
        {
            Uri uri;
            if (!Uri.TryCreate(baseUrl ?? "", UriKind.Absolute, out uri)) return UiText.T("OpenAI 호환", "OpenAI-compatible");
            if (uri.IsLoopback && uri.Port == 11434) return "Ollama";
            if (uri.IsLoopback && uri.Port == 1234) return "LM Studio";
            if (string.Equals(uri.Host, "api.openai.com", StringComparison.OrdinalIgnoreCase)) return "OpenAI";
            return UiText.T("OpenAI 호환", "OpenAI-compatible");
        }

        // ── [연결 확인] ───────────────────────────────────────────────────────

        /// <summary>
        /// 모델 목록을 불러 연결과 키를 확인한다. 예외를 내지 않는다. 키와 서버의 글은 결과에도 로그에도 넣지 않는다.
        /// Design Ref: workspace-chat §14.5 Ollama 감지 (FR-12)
        /// </summary>
        public async Task<AiConnectionResult> CheckAsync(AiConnectionInfo info, CancellationToken cancellation)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));

            if (_smokeMode == "fake")
            {
                return new AiConnectionResult { Ok = true, Message = "연결됨 · 모델 2개", Models = new[] { "smoke-model", "smoke-model-2" } };
            }

            string key = !string.IsNullOrEmpty(info.TypedKey) ? info.TypedKey.Trim() : null;
            if (key == null && !string.IsNullOrEmpty(info.StoredKey) && !SecretProtector.TryUnprotect(info.StoredKey, out key))
            {
                return new AiConnectionResult { Message = UiText.T("저장된 API 키를 이 PC에서 풀 수 없습니다. 키를 다시 입력해 주세요.", "The saved API key cannot be decrypted on this PC. Enter the key again.") };
            }

            IAiProvider provider;
            bool local = false;
            if (info.Provider == PluginSettings.ClaudeProviderName)
            {
                if (string.IsNullOrEmpty(key)) return new AiConnectionResult { Message = UiText.T("API 키를 입력해 주세요.", "Enter an API key.") };
                provider = new ClaudeProvider(Sender(), key);
            }
            else if (info.Provider == PluginSettings.OpenAiProviderName)
            {
                if (!OpenAiCompatibleProvider.IsValidBaseUrl(info.BaseUrl))
                {
                    return new AiConnectionResult { Message = "엔드포인트는 http:// 또는 https://로 시작하는 주소여야 합니다 (예: " + PluginSettings.DefaultOpenAiBaseUrl + ")." };
                }
                local = OpenAiCompatibleProvider.IsLocal(info.BaseUrl);
                provider = new OpenAiCompatibleProvider(Sender(), info.BaseUrl, key);
            }
            else
            {
                return new AiConnectionResult { Message = UiText.T("AI 공급자를 먼저 골라 주세요.", "Choose an AI provider first.") };
            }

            try
            {
                IReadOnlyList<ModelInfo> models = await provider.ListModelsAsync(cancellation).ConfigureAwait(false);
                Logger.Info("Connection check: provider=" + info.Provider + ", ok, models=" + models.Count);
                return new AiConnectionResult
                {
                    Ok = true,
                    Message = models.Count > 0
                        ? UiText.T("연결됨 · 모델 ", "Connected · ") + models.Count + UiText.T("개", " models")
                        : UiText.T("연결됐지만 모델이 없습니다.", "Connected, but there are no models.") + (local ? UiText.T(" Ollama라면 `ollama pull 모델이름`으로 먼저 받아 주세요.", " For Ollama, download one first with `ollama pull <model>`.") : ""),
                    Models = models.Select(model => model.Id).ToArray(),
                };
            }
            catch (ProviderException ex)
            {
                Logger.Info("Connection check: provider=" + info.Provider + ", kind=" + ex.Kind + ", status=" + ex.StatusCode +
                            ", request_id=" + ex.RequestId);
                string message = local && ex.Kind == ProviderErrorKind.Network
                    ? UiText.T("Ollama(또는 LM Studio)가 실행 중이 아닌 것 같습니다. 실행한 뒤 다시 눌러 주세요.", "Ollama (or LM Studio) does not seem to be running. Start it and try again.")
                    : ex.Kind == ProviderErrorKind.Protocol
                        ? UiText.T("이 주소는 OpenAI 호환 서버가 아닌 것 같습니다. 주소 끝에 /v1이 있는지 확인해 주세요.", "This address does not look like an OpenAI-compatible server. Check that it ends with /v1.")
                        : ChatText.Describe(ex, local);
                return new AiConnectionResult { Message = message };
            }
            catch (OperationCanceledException)
            {
                return new AiConnectionResult { Message = UiText.T("확인을 멈췄습니다.", "Check stopped.") };
            }
        }

        private static string Unprotect(string cipher)
        {
            string key;
            return !string.IsNullOrEmpty(cipher) && SecretProtector.TryUnprotect(cipher, out key) ? key : "";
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

        /// <summary>smoke에서 부르는 도구. 작업 폴더가 있으면 한 번 찾아 본다.</summary>
        public const string ToolQuery = "Smoke";

        public async Task<ChatResult> StreamAsync(ChatRequest request, IChatStreamSink sink, CancellationToken cancellation)
        {
            // 도구가 있고 아직 결과를 받지 않았으면 search_text를 한 번 부른다. Design Ref: workspace-chat §15.5
            bool answered = request.Turns.Count > 0 && request.Turns[request.Turns.Count - 1].ToolResults != null;
            if (request.Tools != null && request.Tools.Count > 0 && !answered)
            {
                const string intro = "작업 폴더를 찾아 보겠습니다.";
                sink.OnText(intro);
                await Task.Delay(40, cancellation).ConfigureAwait(false);
                var input = new JObject { ["query"] = ToolQuery };
                var result = new ChatResult
                {
                    Stop = StopKind.ToolUse,
                    Text = intro,
                    Model = request.Model,
                    Raw = new JArray
                    {
                        new JObject { ["type"] = "text", ["text"] = intro },
                        new JObject { ["type"] = "tool_use", ["id"] = "toolu_smoke", ["name"] = "search_text", ["input"] = input },
                    },
                };
                result.ToolCalls.Add(new ToolCall("toolu_smoke", "search_text", input));
                return result;
            }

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

        public Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancellation)
        {
            return Task.FromResult<IReadOnlyList<ModelInfo>>(new[] { new ModelInfo("smoke-model") });
        }
    }
}
