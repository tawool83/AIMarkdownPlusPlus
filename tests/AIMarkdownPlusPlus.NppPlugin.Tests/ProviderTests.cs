using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Core.Providers;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    /// <summary>요청을 기록하고 정해 둔 응답을 차례로 돌려주는 가짜 서버. 실제 API는 부르지 않는다.</summary>
    internal sealed class FakeHandler : HttpMessageHandler
    {
        public sealed class Seen
        {
            public string Method;
            public string Url;
            public string Body;
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public readonly List<Seen> Requests = new List<Seen>();
        public readonly Queue<Func<HttpResponseMessage>> Responses = new Queue<Func<HttpResponseMessage>>();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            var seen = new Seen { Method = request.Method.Method, Url = request.RequestUri.ToString() };
            foreach (var header in request.Headers) seen.Headers[header.Key] = string.Join(",", header.Value);
            if (request.Content != null) seen.Body = await request.Content.ReadAsStringAsync();
            Requests.Add(seen);

            if (Responses.Count == 0) throw new HttpRequestException("no response queued");
            return Responses.Dequeue()();
        }

        public void Reply(HttpStatusCode status, string body, Action<HttpResponseMessage> change = null)
        {
            Responses.Enqueue(() =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                response.Headers.TryAddWithoutValidation("request-id", "req_header");
                if (change != null) change(response);
                return response;
            });
        }

        public void ReplyStream(Stream stream)
        {
            Responses.Enqueue(() =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
                response.Headers.TryAddWithoutValidation("request-id", "req_header");
                return response;
            });
        }

        public void ReplyEvents(string events)
        {
            ReplyStream(new ChunkedStream(Encoding.UTF8.GetBytes(events), 7));
        }
    }

    /// <summary>한 번에 몇 바이트씩만 내주는 스트림. 조각난 입력을 흉내 낸다.</summary>
    internal sealed class ChunkedStream : Stream
    {
        private readonly byte[] _data;
        private readonly int _chunk;
        private readonly bool _hangAtEnd;
        private int _position;

        public ChunkedStream(byte[] data, int chunk, bool hangAtEnd = false)
        {
            _data = data;
            _chunk = chunk;
            _hangAtEnd = hangAtEnd;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int take = Math.Min(Math.Min(count, _chunk), _data.Length - _position);
            Array.Copy(_data, _position, buffer, offset, take);
            _position += take;
            return take;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellation)
        {
            if (_position >= _data.Length && _hangAtEnd)
            {
                // 서버가 아무것도 보내지 않는 상태. 취소될 때까지 돌아오지 않는다.
                await Task.Delay(Timeout.Infinite, cancellation);
            }
            return Read(buffer, offset, count);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }

    internal sealed class RecordingSink : IChatStreamSink
    {
        public readonly StringBuilder Text = new StringBuilder();
        public readonly List<bool> Thinking = new List<bool>();
        public void OnText(string text) { Text.Append(text); }
        public void OnThinking(bool active) { Thinking.Add(active); }
    }

    /// <summary>Design Ref: workspace-chat §14.14의 C1</summary>
    public class SseParserTests
    {
        private static List<string> Parse(string input, int chunk = int.MaxValue)
        {
            var events = new List<string>();
            var parser = new SseParser((name, data) => events.Add(name + "|" + data));
            for (int i = 0; i < input.Length; i += Math.Min(chunk, input.Length))
            {
                char[] part = input.Substring(i, Math.Min(chunk, input.Length - i)).ToCharArray();
                parser.Feed(part, part.Length);
                if (chunk == int.MaxValue) break;
            }
            parser.Complete();
            return events;
        }

        [Fact]
        public void Events_carry_their_name_and_data()
        {
            Assert.Equal(new[] { "start|{\"a\":1}", "message|plain" },
                Parse("event: start\ndata: {\"a\":1}\n\ndata: plain\n\n"));
        }

        [Fact]
        public void Data_over_several_lines_is_joined_with_newlines()
        {
            Assert.Equal(new[] { "message|one\ntwo\n" }, Parse("data: one\ndata: two\ndata:\n\n"));
        }

        [Fact]
        public void Comments_unknown_fields_and_empty_events_are_ignored()
        {
            Assert.Equal(new[] { "message|x" }, Parse(": keep-alive\n\nid: 7\nretry: 5\nevent: nothing\n\ndata: x\n\n"));
        }

        [Fact]
        public void Only_one_leading_space_is_removed_from_a_value()
        {
            Assert.Equal(new[] { "message|  two spaces", "message|none" }, Parse("data:   two spaces\n\ndata:none\n\n"));
        }

        [Theory]
        [InlineData("\r\n")]
        [InlineData("\r")]
        [InlineData("\n")]
        public void Every_line_ending_works(string newline)
        {
            string input = "event: a" + newline + "data: 1" + newline + newline + "data: 2" + newline + newline;

            Assert.Equal(new[] { "a|1", "message|2" }, Parse(input));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(5)]
        public void The_result_does_not_depend_on_where_the_input_is_cut(int chunk)
        {
            const string input = "event: a\r\ndata: 한글 데이터\r\n\r\n: ping\r\ndata: 2\r\ndata: 3\r\n\r\n";

            Assert.Equal(Parse(input), Parse(input, chunk));
            Assert.Equal(new[] { "a|한글 데이터", "message|2\n3" }, Parse(input, chunk));
        }

        [Fact]
        public void An_event_without_a_final_blank_line_is_still_delivered()
        {
            Assert.Equal(new[] { "message|[DONE]" }, Parse("data: [DONE]"));
        }

        [Fact]
        public async Task The_reader_decodes_characters_split_across_reads()
        {
            var events = new List<string>();
            int activity = 0;
            byte[] bytes = Encoding.UTF8.GetBytes("data: 가나다라마바사\n\n");

            await SseReader.ReadAsync(new ChunkedStream(bytes, 1), (name, data) => events.Add(data), () => activity++, CancellationToken.None);

            Assert.Equal(new[] { "가나다라마바사" }, events);
            Assert.Equal(bytes.Length, activity);
        }
    }

    /// <summary>Design Ref: workspace-chat §14.14의 C2 ~ C6. 녹화한 모양의 응답을 가짜 서버가 돌려준다.</summary>
    public class ClaudeProviderTests
    {
        private const string Key = "sk-ant-test-key";

        private const string TextStream =
            "event: message_start\n" +
            "data: {\"type\":\"message_start\",\"message\":{\"id\":\"msg_1\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-opus-5-5\",\"content\":[],\"stop_reason\":null,\"usage\":{\"input_tokens\":12,\"cache_read_input_tokens\":3,\"output_tokens\":1}}}\n\n" +
            "event: content_block_start\n" +
            "data: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n" +
            "event: ping\ndata: {\"type\":\"ping\"}\n\n" +
            "event: content_block_delta\n" +
            "data: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"안녕\"}}\n\n" +
            "event: content_block_delta\n" +
            "data: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"하세요\"}}\n\n" +
            "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n" +
            "event: message_delta\n" +
            "data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":7}}\n\n" +
            "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";

        private const string ThinkingStream =
            "event: message_start\n" +
            "data: {\"type\":\"message_start\",\"message\":{\"model\":\"claude-opus-5-5\",\"usage\":{\"input_tokens\":5}}}\n\n" +
            "event: content_block_start\n" +
            "data: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"thinking\",\"thinking\":\"\",\"signature\":\"\"}}\n\n" +
            "event: content_block_delta\n" +
            "data: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"signature_delta\",\"signature\":\"SIG==\"}}\n\n" +
            "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n" +
            "event: content_block_start\n" +
            "data: {\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n" +
            "event: content_block_delta\n" +
            "data: {\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"text_delta\",\"text\":\"답\"}}\n\n" +
            "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":1}\n\n" +
            "event: message_delta\n" +
            "data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"STOP\"},\"usage\":{\"output_tokens\":2}}\n\n" +
            "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";

        private readonly FakeHandler _handler = new FakeHandler();
        private readonly List<TimeSpan> _waits = new List<TimeSpan>();
        private readonly RecordingSink _sink = new RecordingSink();

        private ClaudeProvider Provider(TimeSpan? idle = null)
        {
            var sender = new HttpSender(_handler, (time, cancellation) =>
            {
                _waits.Add(time);
                return Task.CompletedTask;
            });
            return new ClaudeProvider(sender, Key, null, idle);
        }

        private static ChatRequest Request(string model = "claude-opus-5-5", params ChatTurn[] turns)
        {
            return new ChatRequest
            {
                Model = model,
                System = "system text",
                MaxTokens = 64000,
                Turns = turns.Length > 0 ? turns : new[] { new ChatTurn(ChatRole.User, "질문") },
            };
        }

        private async Task<ProviderException> Fails(ClaudeProvider provider = null)
        {
            return await Assert.ThrowsAsync<ProviderException>(
                () => (provider ?? Provider()).StreamAsync(Request(), _sink, CancellationToken.None));
        }

        private const string ToolUseStream =
            "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"model\":\"claude-opus-5-5\",\"usage\":{\"input_tokens\":5}}}\n\n" +
            "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n" +
            "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"찾아볼게요\"}}\n\n" +
            "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n" +
            "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"tool_use\",\"id\":\"toolu_9\",\"name\":\"search_text\",\"input\":{}}}\n\n" +
            "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{\\\"query\\\": \\\"장\"}}\n\n" +
            "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"애\\\"}\"}}\n\n" +
            "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":1}\n\n" +
            "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"tool_use\"},\"usage\":{\"output_tokens\":9}}\n\n" +
            "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";

        /// <summary>Design Ref: workspace-chat §15.2 - 도구 호출로 멈춘 답.</summary>
        [Fact]
        public async Task A_tool_use_stop_returns_the_calls_and_the_raw_blocks()
        {
            _handler.ReplyEvents(ToolUseStream);

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal(StopKind.ToolUse, result.Stop);
            Assert.Equal("찾아볼게요", result.Text);
            ToolCall call = result.ToolCalls.Single();
            Assert.Equal("toolu_9", call.Id);
            Assert.Equal("search_text", call.Name);
            Assert.Equal("장애", (string)call.Input["query"]);
            Assert.Equal("tool_use", (string)result.Raw[1]["type"]);
            Assert.Equal("장애", (string)result.Raw[1]["input"]["query"]);
        }

        // ── 요청 (C2, C3) ────────────────────────────────────────────────────

        [Fact]
        public async Task The_request_has_the_documented_headers_and_fields()
        {
            _handler.ReplyEvents(TextStream);

            await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            FakeHandler.Seen seen = _handler.Requests.Single();
            Assert.Equal("POST", seen.Method);
            Assert.Equal("https://api.anthropic.com/v1/messages", seen.Url);
            Assert.Equal(Key, seen.Headers["x-api-key"]);
            Assert.Equal("2026-10-21", seen.Headers["anthropic-version"]);
            Assert.Equal("server-side-fallback-2026-07-01", seen.Headers["anthropic-beta"]);

            JObject body = JObject.Parse(seen.Body);
            Assert.Equal("claude-opus-5-5", (string)body["model"]);
            Assert.Equal(64000, (int)body["max_tokens"]);
            Assert.True((bool)body["stream"]);
            Assert.Equal("system text", (string)body["system"]);
            Assert.Equal("ephemeral", (string)body["cache_control"]["type"]);
            Assert.Equal("default", (string)body["fallbacks"]);
            Assert.Equal("user", (string)body["messages"][0]["role"]);
            Assert.Equal("질문", (string)body["messages"][0]["content"]);
        }

        [Fact]
        public void Options_that_some_models_reject_are_never_sent()
        {
            JObject body = ClaudeProvider.BuildBody(Request());

            foreach (string name in new[] { "thinking", "temperature", "top_p", "top_k", "output_config", "tool_choice" })
            {
                Assert.Null(body[name]);
            }
        }

        [Theory]
        [InlineData("claude-haiku-5-5")]
        [InlineData("claude-opus-4-8")]
        [InlineData("some-future-model")]
        public async Task Fallbacks_are_only_sent_to_the_models_that_take_them(string model)
        {
            _handler.ReplyEvents(TextStream);

            await Provider().StreamAsync(Request(model), _sink, CancellationToken.None);

            Assert.False(_handler.Requests[0].Headers.ContainsKey("anthropic-beta"));
            Assert.Null(JObject.Parse(_handler.Requests[0].Body)["fallbacks"]);
        }

        [Fact]
        public void An_earlier_answer_goes_back_exactly_as_it_came()
        {
            var raw = JArray.Parse(
                "[{\"type\":\"thinking\",\"thinking\":\"\",\"signature\":\"SIG==\"},{\"type\":\"text\",\"text\":\"답\"}]");

            JObject body = ClaudeProvider.BuildBody(Request("claude-opus-5-5",
                new ChatTurn(ChatRole.User, "첫 질문"),
                new ChatTurn(ChatRole.Assistant, "답", ClaudeProvider.ProviderName, raw),
                new ChatTurn(ChatRole.User, "둘째 질문")));

            Assert.True(JToken.DeepEquals(raw, body["messages"][1]["content"]));
            Assert.Equal("둘째 질문", (string)body["messages"][2]["content"]);
        }

        [Fact]
        public void An_answer_from_another_provider_goes_back_as_text_only()
        {
            var raw = JArray.Parse("[{\"type\":\"something\",\"value\":1}]");

            JObject body = ClaudeProvider.BuildBody(Request("claude-opus-5-5",
                new ChatTurn(ChatRole.User, "q"),
                new ChatTurn(ChatRole.Assistant, "다른 공급자의 답", "openai-compatible", raw),
                new ChatTurn(ChatRole.User, "q2")));

            Assert.Equal("다른 공급자의 답", (string)body["messages"][1]["content"]);
        }

        [Fact]
        public void Blocks_before_a_fallback_keep_only_text_and_the_fallback_block_stays_in_place()
        {
            var raw = JArray.Parse(
                "[{\"type\":\"thinking\",\"thinking\":\"\",\"signature\":\"A\"},{\"type\":\"text\",\"text\":\"앞\"}," +
                "{\"type\":\"fallback\",\"from\":{\"model\":\"a\"},\"to\":{\"model\":\"b\"}}," +
                "{\"type\":\"thinking\",\"thinking\":\"\",\"signature\":\"B\"},{\"type\":\"text\",\"text\":\"뒤\"}]");

            JArray echoed = ClaudeProvider.EchoBlocks(raw);

            Assert.Equal(new[] { "text", "fallback", "thinking", "text" }, echoed.Select(block => (string)block["type"]));
            Assert.Equal("B", (string)echoed[2]["signature"]);
            Assert.Equal(5, raw.Count);   // 받은 것은 고치지 않는다
        }

        // ── 스트림 (C4) ──────────────────────────────────────────────────────

        [Fact]
        public async Task A_text_answer_streams_to_the_sink_and_comes_back_whole()
        {
            _handler.ReplyEvents(TextStream);

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal("안녕하세요", _sink.Text.ToString());
            Assert.Equal("안녕하세요", result.Text);
            Assert.Equal(StopKind.Completed, result.Stop);
            Assert.Equal("claude-opus-5-5", result.Model);
            Assert.Equal(12, result.InputTokens);
            Assert.Equal(7, result.OutputTokens);
            Assert.Equal(3, result.CacheReadTokens);
            Assert.Equal("req_header", result.RequestId);
            Assert.Equal("[{\"type\":\"text\",\"text\":\"안녕하세요\"}]", result.Raw.ToString(Newtonsoft.Json.Formatting.None));
            Assert.Empty(result.Diagnostics);
        }

        [Theory]
        [InlineData("end_turn", StopKind.Completed)]
        [InlineData("max_tokens", StopKind.MaxTokens)]
        [InlineData("refusal", StopKind.Refused)]
        public async Task Thinking_is_reported_without_its_content_and_kept_for_the_next_request(string reason, StopKind expected)
        {
            _handler.ReplyEvents(ThinkingStream.Replace("STOP", reason));

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal(new[] { true, false }, _sink.Thinking);
            Assert.Equal("답", _sink.Text.ToString());
            Assert.Equal(expected, result.Stop);
            Assert.Equal("thinking", (string)result.Raw[0]["type"]);
            Assert.Equal("SIG==", (string)result.Raw[0]["signature"]);
            Assert.Equal("답", (string)result.Raw[1]["text"]);
        }

        [Fact]
        public async Task Unknown_events_and_deltas_are_skipped_and_named()
        {
            string stream = TextStream
                .Replace("event: ping\ndata: {\"type\":\"ping\"}\n\n",
                    "event: brand_new\ndata: {\"type\":\"brand_new\",\"x\":1}\n\n" +
                    "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"odd_delta\"}}\n\n")
                .Replace("end_turn", "new_reason");
            _handler.ReplyEvents(stream);

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal("안녕하세요", result.Text);
            Assert.Equal(StopKind.Completed, result.Stop);
            Assert.Equal(new[] { "event:brand_new", "delta:odd_delta", "stop_reason:new_reason" }, result.Diagnostics);
        }

        [Fact]
        public async Task An_error_inside_the_stream_is_classified_by_its_type_and_not_retried()
        {
            _handler.ReplyEvents(
                TextStream.Substring(0, TextStream.IndexOf("event: content_block_stop", StringComparison.Ordinal)) +
                "event: error\ndata: {\"type\":\"error\",\"error\":{\"type\":\"overloaded_error\",\"message\":\"Overloaded\"}}\n\n");

            ProviderException error = await Fails();

            Assert.Equal(ProviderErrorKind.Overloaded, error.Kind);
            Assert.Equal("req_header", error.RequestId);
            Assert.Equal("안녕하세요", _sink.Text.ToString());   // 받은 데까지는 전달됐다
            Assert.Single(_handler.Requests);
        }

        [Fact]
        public async Task A_stream_that_ends_without_saying_so_is_a_network_failure()
        {
            _handler.ReplyEvents(TextStream.Substring(0, TextStream.IndexOf("event: message_delta", StringComparison.Ordinal)));

            ProviderException error = await Fails();

            Assert.Equal(ProviderErrorKind.Network, error.Kind);
            Assert.False(error.Retryable);
        }

        [Fact]
        public async Task Broken_event_data_is_a_protocol_failure()
        {
            _handler.ReplyEvents("event: message_start\ndata: {not json\n\n");

            Assert.Equal(ProviderErrorKind.Protocol, (await Fails()).Kind);
        }

        // ── 오류 (C5) ────────────────────────────────────────────────────────

        [Theory]
        [InlineData(401, "authentication_error", ProviderErrorKind.Auth)]
        [InlineData(402, "billing_error", ProviderErrorKind.Billing)]
        [InlineData(403, "permission_error", ProviderErrorKind.Auth)]
        [InlineData(404, "not_found_error", ProviderErrorKind.ModelNotFound)]
        [InlineData(413, "request_too_large", ProviderErrorKind.TooLarge)]
        [InlineData(400, "invalid_request_error", ProviderErrorKind.InvalidRequest)]
        public async Task Errors_that_will_not_go_away_are_not_retried(int status, string type, ProviderErrorKind kind)
        {
            _handler.Reply((HttpStatusCode)status,
                "{\"type\":\"error\",\"error\":{\"type\":\"" + type + "\",\"message\":\"server words\"},\"request_id\":\"req_body\"}");

            ProviderException error = await Fails();

            Assert.Equal(kind, error.Kind);
            Assert.Equal(status, error.StatusCode);
            Assert.Equal(type, error.ErrorType);
            Assert.Equal("req_body", error.RequestId);
            Assert.Equal("server words", error.ServerMessage);
            Assert.DoesNotContain("server words", error.Message);
            Assert.Single(_handler.Requests);
            Assert.Empty(_waits);
        }

        [Theory]
        [InlineData(429, "rate_limit_error", ProviderErrorKind.RateLimit)]
        [InlineData(500, "api_error", ProviderErrorKind.Server)]
        [InlineData(504, "timeout_error", ProviderErrorKind.Server)]
        [InlineData(529, "overloaded_error", ProviderErrorKind.Overloaded)]
        public async Task Passing_errors_are_retried_twice_before_giving_up(int status, string type, ProviderErrorKind kind)
        {
            for (int i = 0; i < 3; i++)
            {
                _handler.Reply((HttpStatusCode)status, "{\"type\":\"error\",\"error\":{\"type\":\"" + type + "\",\"message\":\"m\"}}");
            }

            ProviderException error = await Fails();

            Assert.Equal(kind, error.Kind);
            Assert.Equal(3, _handler.Requests.Count);
            Assert.Equal(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3) }, _waits);
        }

        [Fact]
        public async Task A_retry_waits_as_long_as_the_server_asks_and_then_succeeds()
        {
            _handler.Reply((HttpStatusCode)429, "{\"type\":\"error\",\"error\":{\"type\":\"rate_limit_error\",\"message\":\"m\"}}",
                response => response.Headers.TryAddWithoutValidation("retry-after", "7"));
            _handler.ReplyEvents(TextStream);

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal("안녕하세요", result.Text);
            Assert.Equal(new[] { TimeSpan.FromSeconds(7) }, _waits);
            Assert.Equal(_handler.Requests[0].Body, _handler.Requests[1].Body);
        }

        [Fact]
        public async Task A_long_wait_or_a_spend_limit_is_not_retried()
        {
            _handler.Reply((HttpStatusCode)429, "{\"type\":\"error\",\"error\":{\"type\":\"rate_limit_error\",\"message\":\"m\"}}",
                response => response.Headers.TryAddWithoutValidation("retry-after", "600"));
            Assert.Equal(ProviderErrorKind.RateLimit, (await Fails()).Kind);
            Assert.Single(_handler.Requests);

            _handler.Reply((HttpStatusCode)429,
                "{\"type\":\"error\",\"error\":{\"type\":\"rate_limit_error\",\"message\":\"m\",\"details\":{\"error_code\":\"enforced_spend_limit_reached\"}}}");
            ProviderException error = await Fails();
            Assert.Equal("enforced_spend_limit_reached", error.ErrorCode);
            Assert.Equal(2, _handler.Requests.Count);
            Assert.Empty(_waits);
        }

        [Fact]
        public async Task A_reply_that_is_not_JSON_is_classified_by_its_status()
        {
            _handler.Reply((HttpStatusCode)403, "<html>blocked by proxy</html>");

            ProviderException error = await Fails();

            Assert.Equal(ProviderErrorKind.Auth, error.Kind);
            Assert.Equal("req_header", error.RequestId);
        }

        [Fact]
        public async Task A_connection_failure_is_retried_and_reported_as_a_network_failure()
        {
            ProviderException error = await Fails();   // 준비한 응답이 없으면 가짜 서버가 연결 실패를 낸다

            Assert.Equal(ProviderErrorKind.Network, error.Kind);
            Assert.Equal(3, _handler.Requests.Count);
        }

        // ── 취소와 시간 제한 (C6) ────────────────────────────────────────────

        [Fact]
        public async Task Cancelling_while_receiving_ends_with_cancellation_and_keeps_what_arrived()
        {
            string partial = TextStream.Substring(0, TextStream.IndexOf("event: content_block_stop", StringComparison.Ordinal));
            _handler.ReplyStream(new ChunkedStream(Encoding.UTF8.GetBytes(partial), 64, hangAtEnd: true));
            var cancellation = new CancellationTokenSource();
            cancellation.CancelAfter(300);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => Provider().StreamAsync(Request(), _sink, cancellation.Token));

            Assert.Equal("안녕하세요", _sink.Text.ToString());
        }

        [Fact]
        public async Task Silence_on_the_stream_ends_with_a_timeout()
        {
            string partial = TextStream.Substring(0, TextStream.IndexOf("event: content_block_stop", StringComparison.Ordinal));
            _handler.ReplyStream(new ChunkedStream(Encoding.UTF8.GetBytes(partial), 64, hangAtEnd: true));

            ProviderException error = await Fails(Provider(TimeSpan.FromMilliseconds(200)));

            Assert.Equal(ProviderErrorKind.Timeout, error.Kind);
            Assert.False(error.Retryable);
            Assert.Single(_handler.Requests);
        }

        [Fact]
        public async Task No_first_response_in_time_is_a_timeout()
        {
            var handler = new HangingHandler();
            var sender = new HttpSender(handler, (time, cancellation) => Task.CompletedTask, TimeSpan.FromMilliseconds(100));

            ProviderException error = await Assert.ThrowsAsync<ProviderException>(
                () => new ClaudeProvider(sender, Key).StreamAsync(Request(), _sink, CancellationToken.None));

            Assert.Equal(ProviderErrorKind.Timeout, error.Kind);
            Assert.Equal(3, handler.Calls);
        }

        private sealed class HangingHandler : HttpMessageHandler
        {
            public int Calls;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
            {
                Calls++;
                await Task.Delay(Timeout.Infinite, cancellation);
                return null;
            }
        }
    }

    /// <summary>Design Ref: workspace-chat §14.5, §14.14의 C7 - OpenAI 호환 공급자. 가짜 서버로만 시험한다.</summary>
    public class OpenAiCompatibleProviderTests
    {
        private const string Base = "http://localhost:11434/v1";

        private const string TextStream =
            "data: {\"model\":\"llama3.2\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"\"}}]}\n\n" +
            "data: {\"model\":\"llama3.2\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"안녕\"}}]}\n\n" +
            "data: {\"model\":\"llama3.2\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"하세요\"},\"finish_reason\":null}]}\n\n" +
            "data: {\"model\":\"llama3.2\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]," +
            "\"usage\":{\"prompt_tokens\":12,\"completion_tokens\":3}}\n\n" +
            "data: [DONE]\n\n";

        private readonly FakeHandler _handler = new FakeHandler();
        private readonly RecordingSink _sink = new RecordingSink();
        private readonly List<TimeSpan> _waits = new List<TimeSpan>();

        private OpenAiCompatibleProvider Provider(string key = "", string baseUrl = Base)
        {
            var sender = new HttpSender(_handler, (time, cancellation) =>
            {
                _waits.Add(time);
                return Task.CompletedTask;
            });
            return new OpenAiCompatibleProvider(sender, baseUrl, key);
        }

        private static ChatRequest Request()
        {
            return new ChatRequest
            {
                Model = "llama3.2",
                System = "system text",
                MaxTokens = 64000,
                Turns = new[]
                {
                    new ChatTurn(ChatRole.User, "첫 질문"),
                    new ChatTurn(ChatRole.Assistant, "첫 답", "claude", JArray.Parse("[{\"type\":\"thinking\",\"thinking\":\"x\"}]")),
                    new ChatTurn(ChatRole.User, "둘째 질문"),
                },
            };
        }

        [Fact]
        public async Task The_request_has_only_model_messages_and_stream_and_no_key_header_without_a_key()
        {
            _handler.ReplyEvents(TextStream);

            await Provider(baseUrl: Base + "/").StreamAsync(Request(), _sink, CancellationToken.None);

            FakeHandler.Seen seen = _handler.Requests.Single();
            Assert.Equal("POST", seen.Method);
            Assert.Equal(Base + "/chat/completions", seen.Url);
            Assert.False(seen.Headers.ContainsKey("Authorization"));

            JObject body = JObject.Parse(seen.Body);
            Assert.Equal(new[] { "model", "messages", "stream" }, body.Properties().Select(property => property.Name));
            Assert.Equal("llama3.2", (string)body["model"]);
            Assert.True((bool)body["stream"]);
            Assert.Equal(new[] { "system", "user", "assistant", "user" }, body["messages"].Select(message => (string)message["role"]));
            Assert.Equal("system text", (string)body["messages"][0]["content"]);
            Assert.Equal("첫 답", (string)body["messages"][2]["content"]);   // 다른 공급자의 블록은 보내지 않는다
        }

        [Fact]
        public async Task A_key_goes_in_the_bearer_header()
        {
            _handler.ReplyEvents(TextStream);

            await Provider("sk-test").StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal("Bearer sk-test", _handler.Requests.Single().Headers["Authorization"]);
        }

        [Fact]
        public async Task Content_streams_to_the_sink_until_DONE()
        {
            _handler.ReplyEvents(TextStream);

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal("안녕하세요", _sink.Text.ToString());
            Assert.Equal("안녕하세요", result.Text);
            Assert.Equal(StopKind.Completed, result.Stop);
            Assert.Equal("llama3.2", result.Model);
            Assert.Equal(12, result.InputTokens);
            Assert.Equal(3, result.OutputTokens);
            Assert.Null(result.Raw);
        }

        [Theory]
        [InlineData("length", StopKind.MaxTokens)]
        [InlineData("content_filter", StopKind.Refused)]
        [InlineData("tool_calls", StopKind.Completed)]
        public async Task The_finish_reason_decides_how_the_answer_ended(string reason, StopKind expected)
        {
            _handler.ReplyEvents(
                "data: {\"choices\":[{\"delta\":{\"content\":\"a\"}}]}\n\n" +
                "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"" + reason + "\"}]}\n\n");   // [DONE] 없이 끝나는 서버도 있다

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal(expected, result.Stop);
        }

        [Fact]
        public async Task Reasoning_is_reported_as_thinking_without_its_content()
        {
            _handler.ReplyEvents(
                "data: {\"choices\":[{\"delta\":{\"reasoning\":\"생각 중\"}}]}\n\n" +
                "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"더 생각\"}}]}\n\n" +
                "data: {\"choices\":[{\"delta\":{\"content\":\"답\"},\"finish_reason\":\"stop\"}]}\n\n" +
                "data: [DONE]\n\n");

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal(new[] { true, false }, _sink.Thinking);
            Assert.Equal("답", result.Text);
        }

        [Fact]
        public async Task A_stream_that_stops_without_finishing_is_a_network_failure()
        {
            _handler.ReplyEvents("data: {\"choices\":[{\"delta\":{\"content\":\"반쯤\"}}]}\n\n");

            ProviderException error = await Assert.ThrowsAsync<ProviderException>(
                () => Provider().StreamAsync(Request(), _sink, CancellationToken.None));

            Assert.Equal(ProviderErrorKind.Network, error.Kind);
            Assert.False(error.Retryable);
        }

        [Fact]
        public async Task An_error_inside_the_stream_is_reported()
        {
            _handler.ReplyEvents("data: {\"error\":{\"message\":\"boom\",\"type\":\"server_error\"}}\n\n");

            ProviderException error = await Assert.ThrowsAsync<ProviderException>(
                () => Provider().StreamAsync(Request(), _sink, CancellationToken.None));

            Assert.Equal(ProviderErrorKind.Server, error.Kind);
            Assert.Equal("boom", error.ServerMessage);
        }

        [Theory]
        [InlineData(404, "{\"error\":\"model \\\"llama9\\\" not found, try pulling it first\"}", ProviderErrorKind.ModelNotFound)]
        [InlineData(401, "{\"error\":{\"message\":\"Incorrect API key\",\"type\":\"invalid_request_error\",\"code\":\"invalid_api_key\"}}", ProviderErrorKind.Auth)]
        [InlineData(429, "{\"error\":{\"message\":\"quota\",\"type\":\"insufficient_quota\",\"code\":\"insufficient_quota\"}}", ProviderErrorKind.Billing)]
        [InlineData(400, "{\"error\":{\"message\":\"too long\",\"code\":\"context_length_exceeded\"}}", ProviderErrorKind.TooLarge)]
        [InlineData(400, "not json", ProviderErrorKind.InvalidRequest)]
        public async Task Errors_from_OpenAI_and_Ollama_are_classified(int status, string body, ProviderErrorKind kind)
        {
            _handler.Reply((HttpStatusCode)status, body);

            ProviderException error = await Assert.ThrowsAsync<ProviderException>(
                () => Provider().StreamAsync(Request(), _sink, CancellationToken.None));

            Assert.Equal(kind, error.Kind);
        }

        [Fact]
        public async Task The_model_list_is_read_sorted_and_without_retries()
        {
            _handler.Reply(HttpStatusCode.OK,
                "{\"object\":\"list\",\"data\":[{\"id\":\"qwen3:8b\",\"object\":\"model\"},{\"id\":\"llama3.2\"},{\"id\":\"\"},{\"id\":\"llama3.2\"}]}");

            IReadOnlyList<ModelInfo> models = await Provider().ListModelsAsync(CancellationToken.None);

            Assert.Equal(new[] { "llama3.2", "qwen3:8b" }, models.Select(model => model.Id));
            Assert.Equal("GET", _handler.Requests.Single().Method);
            Assert.Equal(Base + "/models", _handler.Requests.Single().Url);

            // 연결 실패는 다시 시도하지 않는다: 사람이 설정 창에서 기다리고 있다.
            ProviderException error = await Assert.ThrowsAsync<ProviderException>(() => Provider().ListModelsAsync(CancellationToken.None));
            Assert.Equal(ProviderErrorKind.Network, error.Kind);
            Assert.Equal(2, _handler.Requests.Count);
            Assert.Empty(_waits);
        }

        [Fact]
        public async Task A_page_that_is_not_an_OpenAI_server_is_a_protocol_failure()
        {
            _handler.Reply(HttpStatusCode.OK, "<html>welcome</html>");

            ProviderException error = await Assert.ThrowsAsync<ProviderException>(() => Provider().ListModelsAsync(CancellationToken.None));

            Assert.Equal(ProviderErrorKind.Protocol, error.Kind);
        }

        [Theory]
        [InlineData("http://localhost:11434/v1", true, true)]
        [InlineData("http://127.0.0.1:1234/v1", true, true)]
        [InlineData("http://[::1]:8080/v1", true, true)]
        [InlineData("https://api.openai.com/v1", true, false)]
        [InlineData("ftp://localhost/v1", false, true)]
        [InlineData("localhost:11434/v1", false, false)]
        [InlineData("http://localhost:11434/v1?x=1", false, true)]
        [InlineData("", false, false)]
        public void Endpoints_are_checked_and_local_ones_recognised(string baseUrl, bool valid, bool local)
        {
            Assert.Equal(valid, OpenAiCompatibleProvider.IsValidBaseUrl(baseUrl));
            if (valid) Assert.Equal(local, OpenAiCompatibleProvider.IsLocal(baseUrl));
        }

        // ── 도구 호출. Design Ref: workspace-chat §15.8 ─────────────────────────

        private static string Chunk(string delta, string finish = null)
        {
            return "data: {\"model\":\"qwen3\",\"choices\":[{\"index\":0,\"delta\":" + delta + ",\"finish_reason\":" +
                   (finish == null ? "null" : "\"" + finish + "\"") + "}]}\n\n";
        }

        [Fact]
        public async Task Streamed_tool_call_parts_are_joined_into_calls_and_raw_blocks()
        {
            _handler.ReplyEvents(
                Chunk("{\"content\":\"찾아볼게요\"}") +
                Chunk("{\"tool_calls\":[{\"index\":0,\"id\":\"call_a\",\"type\":\"function\",\"function\":{\"name\":\"search_text\",\"arguments\":\"\"}}]}") +
                Chunk("{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"{\\\"query\\\":\"}}]}") +
                Chunk("{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"\\\"장애\\\"}\"}}]}") +
                Chunk("{\"tool_calls\":[{\"index\":1,\"id\":\"call_b\",\"function\":{\"name\":\"list_files\",\"arguments\":\"\"}}]}") +
                Chunk("{}", "tool_calls") +
                "data: [DONE]\n\n");

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal(StopKind.ToolUse, result.Stop);
            Assert.Equal("찾아볼게요", result.Text);
            Assert.Equal(new[] { "call_a", "call_b" }, result.ToolCalls.Select(call => call.Id));
            Assert.Equal("search_text", result.ToolCalls[0].Name);
            Assert.Equal("장애", (string)result.ToolCalls[0].Input["query"]);
            Assert.Empty(result.ToolCalls[1].Input.Properties());
            Assert.Equal(new[] { "text", "tool_use", "tool_use" }, result.Raw.Select(block => (string)block["type"]));
            Assert.Equal("call_b", (string)result.Raw[2]["id"]);
        }

        [Fact]
        public async Task Whole_calls_with_object_arguments_and_a_stop_reason_still_count_as_tool_use()
        {
            // Ollama는 호출을 한 조각에 통째로 보내고, index가 모두 0이며, finish_reason을 "stop"으로 주기도 한다.
            _handler.ReplyEvents(
                Chunk("{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"function\":{\"name\":\"read_file\",\"arguments\":{\"path\":\"a.md\"}}}," +
                      "{\"index\":0,\"id\":\"call_2\",\"function\":{\"name\":\"read_file\",\"arguments\":\"{\\\"path\\\":\\\"b.md\\\"}\"}}]}") +
                Chunk("{\"tool_calls\":[{\"index\":1,\"id\":\"call_3\",\"function\":{\"name\":\"list_files\",\"arguments\":\"not json\"}}]}") +
                Chunk("{}", "stop") +
                "data: [DONE]\n\n");

            ChatResult result = await Provider().StreamAsync(Request(), _sink, CancellationToken.None);

            Assert.Equal(StopKind.ToolUse, result.Stop);
            Assert.Equal(new[] { "a.md", "b.md" }, result.ToolCalls.Take(2).Select(call => (string)call.Input["path"]));
            Assert.Equal(new[] { "call_1", "call_2" }, result.ToolCalls.Take(2).Select(call => call.Id));
            Assert.Equal(3, result.ToolCalls.Count);
            Assert.Null(result.ToolCalls[2].Input);   // 못 읽은 인자는 도구가 오류 결과로 돌려준다
        }

        [Fact]
        public async Task A_model_without_tool_support_is_its_own_error_kind()
        {
            _handler.Reply(HttpStatusCode.BadRequest,
                "{\"error\":{\"message\":\"registry.ollama.ai/library/gemma2:latest does not support tools\",\"type\":\"api_error\"}}");

            var ex = await Assert.ThrowsAsync<ProviderException>(() => Provider().StreamAsync(Request(), _sink, CancellationToken.None));

            Assert.Equal(ProviderErrorKind.ToolsUnsupported, ex.Kind);
        }
    }

    /// <summary>Claude의 모델 목록. Design Ref: workspace-chat §14.4 모델 목록</summary>
    public class ClaudeModelListTests
    {
        [Fact]
        public async Task Every_page_is_read()
        {
            var handler = new FakeHandler();
            handler.Reply(HttpStatusCode.OK,
                "{\"data\":[{\"id\":\"claude-opus-5-5\",\"display_name\":\"Claude Opus 5.5\"}],\"has_more\":true,\"last_id\":\"claude-opus-5-5\"}");
            handler.Reply(HttpStatusCode.OK,
                "{\"data\":[{\"id\":\"claude-sonnet-5-5\",\"display_name\":\"Claude Sonnet 5.5\"}],\"has_more\":false,\"last_id\":\"claude-sonnet-5-5\"}");
            var provider = new ClaudeProvider(new HttpSender(handler, (time, cancellation) => Task.CompletedTask), "sk-ant-test");

            IReadOnlyList<ModelInfo> models = await provider.ListModelsAsync(CancellationToken.None);

            Assert.Equal(new[] { "claude-opus-5-5", "claude-sonnet-5-5" }, models.Select(model => model.Id));
            Assert.Equal("Claude Opus 5.5", models[0].DisplayName);
            Assert.Equal("https://api.anthropic.com/v1/models?limit=100", handler.Requests[0].Url);
            Assert.Equal("https://api.anthropic.com/v1/models?limit=100&after_id=claude-opus-5-5", handler.Requests[1].Url);
            Assert.Equal("sk-ant-test", handler.Requests[0].Headers["x-api-key"]);
            Assert.Equal("2026-10-21", handler.Requests[0].Headers["anthropic-version"]);
        }
    }
}
