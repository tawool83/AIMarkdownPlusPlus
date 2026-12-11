using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using AIMarkdownPlusPlus.Core;

namespace AIMarkdownPlusPlus.Core.Providers
{
    /// <summary>
    /// Claude API(/v1/messages)를 HTTP로 직접 부른다. Design Ref: workspace-chat §14.4
    ///
    /// 요청과 응답의 형식은 2026-12-11에 공식 문서로 확인한 것이다. 고칠 때는 문서를 다시 본다.
    /// - 선택 옵션(thinking, temperature, effort)은 보내지 않는다. 모델마다 받는 값이 달라 보내면 400이 날 수 있다.
    /// - assistant 차례는 받은 내용 블록을 그대로 다시 보낸다. 생각 블록은 그것을 만든 대화에서만 유효하다.
    /// </summary>
    public sealed class ClaudeProvider : IAiProvider
    {
        public const string ProviderName = "claude";
        public const string DefaultBaseUrl = "https://api.anthropic.com";
        public const string ApiVersion = "2026-10-21";
        public const string FallbackBeta = "server-side-fallback-2026-07-01";

        /// <summary>
        /// 안전 분류기가 요청을 거절할 수 있는 모델. 이 모델에만 fallbacks를 켠다
        /// (켜 두면 같은 호출 안에서 다른 모델이 이어받는다). 다른 모델에 보내면 400이 날 수 있다.
        /// </summary>
        private static readonly HashSet<string> FallbackModels = new HashSet<string>(StringComparer.Ordinal)
        {
            "claude-fable-5-1",
            "claude-fable-5-2",
            "claude-opus-5",
            "claude-opus-5-5",
            "claude-sonnet-5-5",
        };

        private readonly HttpSender _sender;
        private readonly string _apiKey;
        private readonly string _baseUrl;
        private readonly TimeSpan _idleTimeout;

        /// <param name="idleTimeout">스트림에서 이만큼 아무것도 오지 않으면 끊긴 것으로 본다. 기본 120초.</param>
        public ClaudeProvider(HttpSender sender, string apiKey, string baseUrl = null, TimeSpan? idleTimeout = null)
        {
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _apiKey = apiKey ?? "";
            _baseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim()).TrimEnd('/');
            _idleTimeout = idleTimeout ?? TimeSpan.FromSeconds(120);
        }

        public string Name => ProviderName;

        public static bool UsesFallbacks(string model)
        {
            return model != null && FallbackModels.Contains(model);
        }

        // ── 요청 ─────────────────────────────────────────────────────────────

        /// <summary>요청 본문을 만든다.</summary>
        public static JObject BuildBody(ChatRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var body = new JObject
            {
                ["model"] = request.Model,
                ["max_tokens"] = request.MaxTokens,
                ["stream"] = true,
            };
            if (!string.IsNullOrEmpty(request.System)) body["system"] = request.System;

            // 대화는 뒤에 덧붙기만 하므로 앞부분이 캐시된다.
            body["cache_control"] = new JObject { ["type"] = "ephemeral" };
            if (UsesFallbacks(request.Model)) body["fallbacks"] = "default";

            if (request.Tools != null && request.Tools.Count > 0)
            {
                // strict: 입력이 스키마를 벗어나지 않는다. tool_choice는 보내지 않는다(기본 auto). Design Ref: workspace-chat §15.2
                var tools = new JArray();
                foreach (ToolDefinition tool in request.Tools)
                {
                    tools.Add(new JObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["strict"] = true,
                        ["input_schema"] = tool.InputSchema.DeepClone(),
                    });
                }
                body["tools"] = tools;
            }

            var messages = new JArray();
            IReadOnlyList<ChatTurn> turns = request.Turns ?? new ChatTurn[0];
            bool skipResults = false;
            for (int i = 0; i < turns.Count; i++)
            {
                ChatTurn turn = turns[i];
                // 다른 공급자가 도구를 부른 차례는 블록을 다시 보낼 수 없다. 그 차례와 결과를 빼고 글로 된 답만으로 잇는다.
                if (turn.Role == ChatRole.Assistant && turn.Provider != ProviderName && i + 1 < turns.Count && turns[i + 1].ToolResults != null)
                {
                    skipResults = true;
                    continue;
                }
                if (turn.ToolResults != null && skipResults) continue;
                skipResults = false;

                if (turn.Role == ChatRole.User && turn.ToolResults != null)
                {
                    // 결과 블록만 넣는다. 앞에 글을 넣으면 400이다.
                    var results = new JArray();
                    foreach (ToolResult result in turn.ToolResults)
                    {
                        var block = new JObject
                        {
                            ["type"] = "tool_result",
                            ["tool_use_id"] = result.ToolUseId,
                            ["content"] = result.Content,
                        };
                        if (result.IsError) block["is_error"] = true;
                        results.Add(block);
                    }
                    messages.Add(new JObject { ["role"] = "user", ["content"] = results });
                    continue;
                }
                if (turn.Role == ChatRole.User)
                {
                    messages.Add(new JObject { ["role"] = "user", ["content"] = turn.Text });
                    continue;
                }

                JArray blocks = turn.Provider == ProviderName ? EchoBlocks(turn.Raw) : null;
                messages.Add(new JObject
                {
                    ["role"] = "assistant",
                    ["content"] = blocks != null && blocks.Count > 0 ? (JToken)blocks : (turn.Text.Length > 0 ? turn.Text : CoreText.T("(답 없음)", "(no answer)")),
                });
            }
            body["messages"] = messages;
            return body;
        }

        /// <summary>
        /// 받은 내용 블록을 다시 보낼 모양으로 만든다. 블록 자체는 고치지 않는다.
        /// 답 도중에 다른 모델로 넘어간 차례(fallback 블록이 있다)는 문서의 규칙대로, 마지막 fallback 블록 앞에서는
        /// text와 fallback 블록만 남긴다. fallback 블록은 제자리에 둔다.
        /// </summary>
        public static JArray EchoBlocks(JArray raw)
        {
            if (raw == null) return null;

            int boundary = -1;
            for (int i = 0; i < raw.Count; i++)
            {
                if ((string)raw[i]["type"] == "fallback") boundary = i;
            }

            var blocks = new JArray();
            for (int i = 0; i < raw.Count; i++)
            {
                string type = (string)raw[i]["type"];
                if (i < boundary && type != "text" && type != "fallback") continue;
                blocks.Add(raw[i].DeepClone());
            }
            return blocks;
        }

        private static bool HasFallbackBlock(ChatRequest request)
        {
            foreach (ChatTurn turn in request.Turns ?? new ChatTurn[0])
            {
                if (turn.Raw == null || turn.Provider != ProviderName) continue;
                foreach (JToken block in turn.Raw)
                {
                    if ((string)block["type"] == "fallback") return true;
                }
            }
            return false;
        }

        private HttpRequestMessage CreateRequest(string json, bool fallbackBeta)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/v1/messages")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("x-api-key", _apiKey);
            request.Headers.TryAddWithoutValidation("anthropic-version", ApiVersion);
            if (fallbackBeta) request.Headers.TryAddWithoutValidation("anthropic-beta", FallbackBeta);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            return request;
        }

        // ── 모델 목록 ─────────────────────────────────────────────────────────

        /// <summary>GET /v1/models. 여러 쪽이면 끝까지 받는다. Design Ref: workspace-chat §14.4 모델 목록</summary>
        public async Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancellation)
        {
            var models = new List<ModelInfo>();
            string after = null;

            for (int page = 0; page < 20; page++)
            {
                string url = _baseUrl + "/v1/models?limit=100" + (after != null ? "&after_id=" + Uri.EscapeDataString(after) : "");
                JObject json = await GetJsonAsync(url, cancellation).ConfigureAwait(false);

                var data = json["data"] as JArray ?? new JArray();
                foreach (JToken item in data)
                {
                    string id = (string)item["id"];
                    if (!string.IsNullOrEmpty(id)) models.Add(new ModelInfo(id, (string)item["display_name"]));
                }

                if ((bool?)json["has_more"] != true || data.Count == 0) break;
                after = (string)json["last_id"];
                if (string.IsNullOrEmpty(after)) break;
            }
            return models;
        }

        private async Task<JObject> GetJsonAsync(string url, CancellationToken cancellation)
        {
            Func<HttpRequestMessage> create = () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("x-api-key", _apiKey);
                request.Headers.TryAddWithoutValidation("anthropic-version", ApiVersion);
                return request;
            };

            using (HttpResponseMessage response = await _sender
                       .SendAsync(create, DescribeHttpError, cancellation, maxRetries: 0)
                       .ConfigureAwait(false))
            {
                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                try
                {
                    return JObject.Parse(body);
                }
                catch (JsonException ex)
                {
                    throw new ProviderException(ProviderErrorKind.Protocol, null, ex) { RequestId = RequestIdOf(response.Headers) };
                }
            }
        }

        // ── 응답 ─────────────────────────────────────────────────────────────

        public async Task<ChatResult> StreamAsync(ChatRequest request, IChatStreamSink sink, CancellationToken cancellation)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (sink == null) throw new ArgumentNullException(nameof(sink));

            string json = BuildBody(request).ToString(Formatting.None);
            // 이력에 fallback 블록이 있으면 모델을 바꾼 뒤에도 그 블록을 읽을 수 있게 헤더를 붙인다.
            bool fallbackBeta = UsesFallbacks(request.Model) || HasFallbackBlock(request);

            HttpResponseMessage response = await _sender
                .SendAsync(() => CreateRequest(json, fallbackBeta), DescribeHttpError, cancellation)
                .ConfigureAwait(false);

            using (response)
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                var state = new StreamState(sink);
                state.Result.RequestId = RequestIdOf(response.Headers);

                try
                {
                    // 읽는 중인 스트림은 토큰만으로 멈추지 않을 수 있다. 응답을 닫아서 멈춘다.
                    using (idle.Token.Register(() => response.Dispose()))
                    {
                        idle.CancelAfter(_idleTimeout);
                        using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {
                            await SseReader.ReadAsync(
                                stream,
                                (name, data) => state.Handle(name, data),
                                () => idle.CancelAfter(_idleTimeout),
                                idle.Token).ConfigureAwait(false);
                        }
                    }
                }
                catch (ProviderException ex)
                {
                    if (ex.RequestId == null) ex.RequestId = state.Result.RequestId;
                    throw;
                }
                catch (JsonException ex)
                {
                    throw new ProviderException(ProviderErrorKind.Protocol, null, ex) { RequestId = state.Result.RequestId };
                }
                catch (Exception ex)
                {
                    if (cancellation.IsCancellationRequested) throw new OperationCanceledException(cancellation);

                    ProviderErrorKind kind = idle.IsCancellationRequested ? ProviderErrorKind.Timeout : ProviderErrorKind.Network;
                    // 스트림이 시작된 뒤의 실패는 다시 시도하지 않는다. 받은 데까지 보여준다.
                    throw new ProviderException(kind, null, ex) { Retryable = false, RequestId = state.Result.RequestId };
                }

                if (cancellation.IsCancellationRequested) throw new OperationCanceledException(cancellation);

                if (!state.Stopped)
                {
                    // 끝났다는 표시 없이 연결이 닫혔다.
                    throw new ProviderException(ProviderErrorKind.Network) { Retryable = false, RequestId = state.Result.RequestId };
                }
                return state.Finish();
            }
        }

        /// <summary>스트림 한 건을 읽는 동안의 상태.</summary>
        private sealed class StreamState
        {
            private readonly IChatStreamSink _sink;
            private readonly SortedDictionary<int, JObject> _blocks = new SortedDictionary<int, JObject>();
            private readonly Dictionary<int, StringBuilder> _partialJson = new Dictionary<int, StringBuilder>();
            private readonly StringBuilder _text = new StringBuilder();
            private string _stopReason;

            public StreamState(IChatStreamSink sink)
            {
                _sink = sink;
            }

            public ChatResult Result { get; } = new ChatResult();

            public bool Stopped { get; private set; }

            public void Handle(string name, string data)
            {
                JObject json = JObject.Parse(data);
                string type = (string)json["type"] ?? name;

                switch (type)
                {
                    case "message_start":
                        JToken message = json["message"];
                        Result.Model = (string)message?["model"];
                        ReadUsage(message?["usage"]);
                        break;

                    case "content_block_start":
                        StartBlock((int)json["index"], json["content_block"] as JObject);
                        break;

                    case "content_block_delta":
                        ApplyDelta((int)json["index"], json["delta"] as JObject);
                        break;

                    case "content_block_stop":
                        StopBlock((int)json["index"]);
                        break;

                    case "message_delta":
                        string reason = (string)json["delta"]?["stop_reason"];
                        if (reason != null) _stopReason = reason;
                        ReadUsage(json["usage"]);
                        break;

                    case "message_stop":
                        Stopped = true;
                        break;

                    case "ping":
                        break;

                    case "error":
                        // 스트림 안의 오류는 HTTP 상태가 200이다. 종류는 error.type으로 정한다.
                        throw DescribeError(null, json, null);

                    default:
                        Note("event:" + type);
                        break;
                }
            }

            public ChatResult Finish()
            {
                Result.Text = _text.ToString();
                Result.Raw = new JArray(_blocks.Values);

                switch (_stopReason)
                {
                    case "end_turn":
                    case "stop_sequence":
                        Result.Stop = StopKind.Completed;
                        break;
                    case "max_tokens":
                        Result.Stop = StopKind.MaxTokens;
                        break;
                    case "refusal":
                        Result.Stop = StopKind.Refused;
                        break;
                    case "tool_use":
                        Result.Stop = StopKind.ToolUse;
                        foreach (JObject block in _blocks.Values)
                        {
                            if ((string)block["type"] != "tool_use") continue;
                            Result.ToolCalls.Add(new ToolCall((string)block["id"], (string)block["name"], block["input"] as JObject));
                        }
                        // 부른 도구가 하나도 없으면 이어 갈 수 없다. 끝난 답으로 본다.
                        if (Result.ToolCalls.Count == 0)
                        {
                            Result.Stop = StopKind.Completed;
                            Note("tool_use:no-blocks");
                        }
                        break;
                    default:
                        Result.Stop = StopKind.Completed;
                        Note("stop_reason:" + (_stopReason ?? "(none)"));
                        break;
                }
                return Result;
            }

            private void StartBlock(int index, JObject block)
            {
                if (block == null) return;

                _blocks[index] = (JObject)block.DeepClone();
                if ((string)block["type"] == "thinking") _sink.OnThinking(true);

                // 시작 블록에 글이 들어 있는 경우는 없지만, 있으면 버리지 않는다.
                string text = (string)block["type"] == "text" ? (string)block["text"] : null;
                if (!string.IsNullOrEmpty(text)) Emit(text);
            }

            private void ApplyDelta(int index, JObject delta)
            {
                JObject block;
                if (delta == null || !_blocks.TryGetValue(index, out block)) return;

                switch ((string)delta["type"])
                {
                    case "text_delta":
                        string text = (string)delta["text"] ?? "";
                        block["text"] = ((string)block["text"] ?? "") + text;
                        Emit(text);
                        break;

                    case "thinking_delta":
                        block["thinking"] = ((string)block["thinking"] ?? "") + ((string)delta["thinking"] ?? "");
                        break;

                    case "signature_delta":
                        block["signature"] = (string)delta["signature"];
                        break;

                    case "input_json_delta":
                        StringBuilder partial;
                        if (!_partialJson.TryGetValue(index, out partial)) _partialJson[index] = partial = new StringBuilder();
                        partial.Append((string)delta["partial_json"] ?? "");
                        break;

                    default:
                        Note("delta:" + (string)delta["type"]);
                        break;
                }
            }

            private void StopBlock(int index)
            {
                JObject block;
                if (!_blocks.TryGetValue(index, out block)) return;

                if ((string)block["type"] == "thinking") _sink.OnThinking(false);

                StringBuilder partial;
                if (_partialJson.TryGetValue(index, out partial) && partial.Length > 0)
                {
                    try
                    {
                        block["input"] = JToken.Parse(partial.ToString());
                    }
                    catch (JsonException)
                    {
                        Note("tool-input:unparsed");
                    }
                }
            }

            private void Emit(string text)
            {
                if (text.Length == 0) return;
                _text.Append(text);
                _sink.OnText(text);
            }

            private void ReadUsage(JToken usage)
            {
                if (usage == null || usage.Type != JTokenType.Object) return;

                long? input = (long?)usage["input_tokens"];
                long? output = (long?)usage["output_tokens"];
                long? cacheRead = (long?)usage["cache_read_input_tokens"];
                if (input.HasValue) Result.InputTokens = input.Value;
                if (output.HasValue) Result.OutputTokens = output.Value;
                if (cacheRead.HasValue) Result.CacheReadTokens = cacheRead.Value;
            }

            private void Note(string what)
            {
                if (Result.Diagnostics.Count < 20 && !Result.Diagnostics.Contains(what)) Result.Diagnostics.Add(what);
            }
        }

        // ── 오류 ─────────────────────────────────────────────────────────────

        private static string RequestIdOf(HttpResponseHeaders headers)
        {
            IEnumerable<string> values;
            if (headers != null && headers.TryGetValues("request-id", out values))
            {
                foreach (string value in values) return value;
            }
            return null;
        }

        private static ProviderException DescribeHttpError(int status, string body, HttpResponseHeaders headers)
        {
            JObject json = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(body)) json = JObject.Parse(body);
            }
            catch (JsonException)
            {
                // 프록시나 방화벽이 준 HTML일 수 있다. 상태 코드만으로 분류한다.
            }
            return DescribeError(status, json, RequestIdOf(headers));
        }

        /// <summary>오류 본문({ type: "error", error: { type, message }, request_id })을 실패로 바꾼다.</summary>
        internal static ProviderException DescribeError(int? status, JObject json, string requestId)
        {
            JToken error = json?["error"];
            string type = error != null && error.Type == JTokenType.Object ? (string)error["type"] : null;
            string message = error != null && error.Type == JTokenType.Object ? (string)error["message"] : null;
            string code = error != null && error.Type == JTokenType.Object ? (string)error["details"]?["error_code"] : null;

            var exception = new ProviderException(KindOf(type, status), status)
            {
                ErrorType = type,
                ErrorCode = code,
                ServerMessage = message,
                RequestId = (string)json?["request_id"] ?? requestId,
            };

            // 월 사용 한도에 닿은 것은 기다려도 풀리지 않는다.
            if (code == "enforced_spend_limit_reached") exception.Retryable = false;
            return exception;
        }

        private static ProviderErrorKind KindOf(string type, int? status)
        {
            switch (type)
            {
                case "authentication_error":
                case "permission_error":
                    return ProviderErrorKind.Auth;
                case "billing_error":
                    return ProviderErrorKind.Billing;
                case "not_found_error":
                    return ProviderErrorKind.ModelNotFound;
                case "request_too_large":
                    return ProviderErrorKind.TooLarge;
                case "invalid_request_error":
                    return ProviderErrorKind.InvalidRequest;
                case "rate_limit_error":
                    return ProviderErrorKind.RateLimit;
                case "overloaded_error":
                    return ProviderErrorKind.Overloaded;
                case "api_error":
                case "timeout_error":
                    return ProviderErrorKind.Server;
            }

            switch (status ?? 0)
            {
                case 401:
                case 403:
                    return ProviderErrorKind.Auth;
                case 402:
                    return ProviderErrorKind.Billing;
                case 404:
                    return ProviderErrorKind.ModelNotFound;
                case 413:
                    return ProviderErrorKind.TooLarge;
                case 429:
                    return ProviderErrorKind.RateLimit;
                case 529:
                    return ProviderErrorKind.Overloaded;
            }

            if (status.HasValue && status.Value >= 500) return ProviderErrorKind.Server;
            return status.HasValue ? ProviderErrorKind.InvalidRequest : ProviderErrorKind.Server;
        }
    }
}
