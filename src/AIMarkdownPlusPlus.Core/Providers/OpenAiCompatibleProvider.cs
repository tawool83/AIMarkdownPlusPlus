using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Core.Providers
{
    /// <summary>
    /// OpenAI 호환 Chat Completions(POST {base}/chat/completions, SSE). Ollama, LM Studio, OpenAI.
    /// Design Ref: workspace-chat §14.5
    ///
    /// - baseUrl은 /v1까지 포함한다(Ollama http://localhost:11434/v1).
    /// - 키가 있으면 Authorization: Bearer, 없으면 보내지 않는다(로컬 서버).
    /// - 서버마다 받는 선택 옵션이 달라 model, messages, stream 말고는 보내지 않는다.
    /// - Raw는 쓰지 않는다. 이력은 글만 보낸다.
    /// </summary>
    public sealed class OpenAiCompatibleProvider : IAiProvider
    {
        public const string ProviderName = "openai-compatible";

        private readonly HttpSender _sender;
        private readonly string _baseUrl;
        private readonly string _apiKey;
        private readonly TimeSpan _idleTimeout;

        public OpenAiCompatibleProvider(HttpSender sender, string baseUrl, string apiKey, TimeSpan? idleTimeout = null)
        {
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            if (string.IsNullOrWhiteSpace(baseUrl)) throw new ArgumentException("base URL is required", nameof(baseUrl));
            _baseUrl = baseUrl.Trim().TrimEnd('/');
            _apiKey = apiKey ?? "";
            _idleTimeout = idleTimeout ?? TimeSpan.FromSeconds(120);
        }

        public string Name => ProviderName;

        /// <summary>엔드포인트로 쓸 수 있는 주소인가: http 또는 https의 절대 주소.</summary>
        public static bool IsValidBaseUrl(string baseUrl)
        {
            Uri uri;
            return Uri.TryCreate((baseUrl ?? "").Trim(), UriKind.Absolute, out uri) &&
                   (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                   string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);
        }

        /// <summary>이 PC 안의 서버인가(localhost, 127.0.0.1, ::1). 외부 전송 고지와 안내 문구가 이것으로 갈린다.</summary>
        public static bool IsLocal(string baseUrl)
        {
            Uri uri;
            if (!Uri.TryCreate((baseUrl ?? "").Trim(), UriKind.Absolute, out uri)) return false;
            return uri.IsLoopback;
        }

        // ── 요청 ─────────────────────────────────────────────────────────────

        public static JObject BuildBody(ChatRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var messages = new JArray();
            if (!string.IsNullOrEmpty(request.System))
            {
                messages.Add(new JObject { ["role"] = "system", ["content"] = request.System });
            }
            IReadOnlyList<ChatTurn> turns = request.Turns ?? new ChatTurn[0];
            for (int i = 0; i < turns.Count; i++)
            {
                ChatTurn turn = turns[i];
                // 도구 차례(도구를 부른 assistant 차례와 그 결과)는 보내지 않는다. 글로 된 답만으로 이어진다.
                // 도구 호출은 module-14에서 붙인다. Design Ref: workspace-chat §15.2
                if (turn.ToolResults != null) continue;
                if (turn.Role == ChatRole.Assistant && i + 1 < turns.Count && turns[i + 1].ToolResults != null) continue;

                messages.Add(new JObject
                {
                    ["role"] = turn.Role == ChatRole.User ? "user" : "assistant",
                    ["content"] = turn.Text,
                });
            }

            return new JObject
            {
                ["model"] = request.Model,
                ["messages"] = messages,
                ["stream"] = true,
            };
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, string path, string json)
        {
            var request = new HttpRequestMessage(method, _baseUrl + path);
            if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            if (_apiKey.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            if (json != null) request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            return request;
        }

        // ── 응답 ─────────────────────────────────────────────────────────────

        public async Task<ChatResult> StreamAsync(ChatRequest request, IChatStreamSink sink, CancellationToken cancellation)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (sink == null) throw new ArgumentNullException(nameof(sink));

            string json = BuildBody(request).ToString(Formatting.None);
            HttpResponseMessage response = await _sender
                .SendAsync(() => CreateRequest(HttpMethod.Post, "/chat/completions", json), DescribeHttpError, cancellation)
                .ConfigureAwait(false);

            using (response)
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                var state = new StreamState(sink);
                state.Result.RequestId = RequestIdOf(response.Headers);

                try
                {
                    using (idle.Token.Register(() => response.Dispose()))
                    {
                        idle.CancelAfter(_idleTimeout);
                        using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {
                            await SseReader.ReadAsync(
                                stream,
                                (name, data) => state.Handle(data),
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
                    throw new ProviderException(kind, null, ex) { Retryable = false, RequestId = state.Result.RequestId };
                }

                if (cancellation.IsCancellationRequested) throw new OperationCanceledException(cancellation);

                // [DONE]을 보내지 않는 서버도 있다. 끝난 이유를 받았으면 끝난 것으로 본다.
                if (!state.Done && state.FinishReason == null)
                {
                    throw new ProviderException(ProviderErrorKind.Network) { Retryable = false, RequestId = state.Result.RequestId };
                }
                return state.Finish();
            }
        }

        private sealed class StreamState
        {
            private readonly IChatStreamSink _sink;
            private readonly StringBuilder _text = new StringBuilder();
            private bool _thinking;

            public StreamState(IChatStreamSink sink)
            {
                _sink = sink;
            }

            public ChatResult Result { get; } = new ChatResult();

            public bool Done { get; private set; }

            public string FinishReason { get; private set; }

            public void Handle(string data)
            {
                if (data.Trim() == "[DONE]")
                {
                    Done = true;
                    return;
                }

                JObject json = JObject.Parse(data);
                if (json["error"] != null) throw DescribeError(null, json);

                string model = (string)json["model"];
                if (!string.IsNullOrEmpty(model)) Result.Model = model;
                ReadUsage(json["usage"]);

                var choices = json["choices"] as JArray;
                if (choices == null || choices.Count == 0) return;

                JToken choice = choices[0];
                JToken delta = choice["delta"];
                if (delta != null && delta.Type == JTokenType.Object)
                {
                    // 생각하는 모델(Ollama의 reasoning, 일부 서버의 reasoning_content)은 생각을 따로 흘려보낸다. 내용은 쓰지 않는다.
                    string reasoning = (string)delta["reasoning_content"] ?? (string)delta["reasoning"];
                    if (!string.IsNullOrEmpty(reasoning)) SetThinking(true);

                    string content = delta["content"] != null && delta["content"].Type == JTokenType.String ? (string)delta["content"] : null;
                    if (!string.IsNullOrEmpty(content))
                    {
                        SetThinking(false);
                        _text.Append(content);
                        _sink.OnText(content);
                    }
                }

                string finish = (string)choice["finish_reason"];
                if (!string.IsNullOrEmpty(finish)) FinishReason = finish;
            }

            public ChatResult Finish()
            {
                SetThinking(false);
                Result.Text = _text.ToString();
                switch (FinishReason)
                {
                    case "length":
                        Result.Stop = StopKind.MaxTokens;
                        break;
                    case "content_filter":
                        Result.Stop = StopKind.Refused;
                        break;
                    case "stop":
                    case null:
                        Result.Stop = StopKind.Completed;
                        break;
                    default:
                        Result.Stop = StopKind.Completed;
                        Result.Diagnostics.Add("finish_reason:" + FinishReason);
                        break;
                }
                return Result;
            }

            private void SetThinking(bool active)
            {
                if (_thinking == active) return;
                _thinking = active;
                _sink.OnThinking(active);
            }

            private void ReadUsage(JToken usage)
            {
                if (usage == null || usage.Type != JTokenType.Object) return;
                long? input = (long?)usage["prompt_tokens"];
                long? output = (long?)usage["completion_tokens"];
                if (input.HasValue) Result.InputTokens = input.Value;
                if (output.HasValue) Result.OutputTokens = output.Value;
            }
        }

        // ── 모델 목록 ─────────────────────────────────────────────────────────

        /// <summary>GET {base}/models의 data[].id. Design Ref: workspace-chat §14.5</summary>
        public async Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancellation)
        {
            using (HttpResponseMessage response = await _sender
                       .SendAsync(() => CreateRequest(HttpMethod.Get, "/models", null), DescribeHttpError, cancellation, maxRetries: 0)
                       .ConfigureAwait(false))
            {
                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                JObject json;
                try
                {
                    json = JObject.Parse(body);
                }
                catch (JsonException ex)
                {
                    // 주소가 OpenAI 호환 서버가 아니다(웹 페이지 등).
                    throw new ProviderException(ProviderErrorKind.Protocol, null, ex);
                }

                var data = json["data"] as JArray ?? new JArray();
                return data
                    .Select(item => (string)item["id"])
                    .Where(id => !string.IsNullOrEmpty(id))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                    .Select(id => new ModelInfo(id))
                    .ToArray();
            }
        }

        // ── 오류 ─────────────────────────────────────────────────────────────

        private static string RequestIdOf(HttpResponseHeaders headers)
        {
            IEnumerable<string> values;
            if (headers != null && headers.TryGetValues("x-request-id", out values))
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
            }

            ProviderException exception = DescribeError(status, json);
            if (exception.RequestId == null) exception.RequestId = RequestIdOf(headers);
            return exception;
        }

        /// <summary>
        /// 오류 본문. OpenAI는 { error: { message, type, code } }, Ollama는 { error: "글" }이다.
        /// </summary>
        internal static ProviderException DescribeError(int? status, JObject json)
        {
            JToken error = json?["error"];
            string type = null;
            string code = null;
            string message = null;
            if (error != null && error.Type == JTokenType.Object)
            {
                type = (string)error["type"];
                code = error["code"] != null && error["code"].Type != JTokenType.Null ? error["code"].ToString() : null;
                message = (string)error["message"];
            }
            else if (error != null && error.Type == JTokenType.String)
            {
                message = (string)error;
            }

            return new ProviderException(KindOf(status, type, code, message), status)
            {
                ErrorType = type,
                ErrorCode = code,
                ServerMessage = message,
            };
        }

        private static ProviderErrorKind KindOf(int? status, string type, string code, string message)
        {
            if (code == "model_not_found") return ProviderErrorKind.ModelNotFound;
            if (code == "insufficient_quota") return ProviderErrorKind.Billing;
            if (code == "context_length_exceeded") return ProviderErrorKind.TooLarge;
            if (type == "authentication_error" || code == "invalid_api_key") return ProviderErrorKind.Auth;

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
                case 503:
                case 529:
                    return ProviderErrorKind.Overloaded;
            }

            if (status.HasValue && status.Value >= 500) return ProviderErrorKind.Server;
            // 스트림 안의 오류(상태 없음)는 서버 문제로 본다. 상태가 있으면 요청이 거절된 것이다.
            return status.HasValue ? ProviderErrorKind.InvalidRequest : ProviderErrorKind.Server;
        }
    }
}
