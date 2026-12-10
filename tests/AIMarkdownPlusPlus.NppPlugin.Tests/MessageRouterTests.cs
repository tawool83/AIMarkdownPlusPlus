using System;
using System.Collections.Generic;
using AIMarkdownPlusPlus.Infrastructure.Web;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    public class MessageRouterTests
    {
        private readonly List<string> _sent = new List<string>();
        private readonly MessageRouter _router;

        public MessageRouterTests()
        {
            _router = new MessageRouter(json => _sent.Add(json));
        }

        private static string Message(string type, string payload = "{}")
        {
            return "{\"type\":\"" + type + "\",\"payload\":" + payload + "}";
        }

        [Fact]
        public void Dispatch_calls_the_handler_registered_for_the_type()
        {
            JObject received = null;
            _router.On("viewer.linkClicked", payload => received = payload);

            _router.Dispatch(Message("viewer.linkClicked", "{\"href\":\"https://example.com\"}"));

            Assert.NotNull(received);
            Assert.Equal("https://example.com", (string)received["href"]);
        }

        [Fact]
        public void Dispatch_ignores_unknown_types()
        {
            _router.Dispatch(Message("nobody.listens"));

            Assert.Equal(1, _router.IgnoredCount);
            Assert.Equal(0, _router.FailedCount);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[1,2,3]")]
        [InlineData("\"text\"")]
        [InlineData("{\"payload\":{}}")]
        [InlineData("{\"type\":42}")]
        [InlineData("{\"type\":\"\"}")]
        public void Dispatch_ignores_malformed_messages(string json)
        {
            bool called = false;
            _router.On("a.b", payload => called = true);

            _router.Dispatch(json);

            Assert.False(called);
            Assert.Equal(1, _router.IgnoredCount);
        }

        [Fact]
        public void Dispatch_gives_an_empty_payload_when_it_is_missing_or_not_an_object()
        {
            var payloads = new List<JObject>();
            _router.On("a.b", payload => payloads.Add(payload));

            _router.Dispatch("{\"type\":\"a.b\"}");
            _router.Dispatch("{\"type\":\"a.b\",\"payload\":5}");

            Assert.Equal(2, payloads.Count);
            Assert.All(payloads, payload => Assert.Empty(payload));
        }

        [Fact]
        public void A_failing_handler_does_not_break_the_router()
        {
            int calls = 0;
            _router.On("a.fails", payload => throw new InvalidOperationException("boom"));
            _router.On("a.works", payload => calls++);

            _router.Dispatch(Message("a.fails"));
            _router.Dispatch(Message("a.works"));

            Assert.Equal(1, _router.FailedCount);
            Assert.Equal(1, calls);
        }

        [Fact]
        public void On_rejects_a_second_handler_for_the_same_type()
        {
            _router.On("a.b", payload => { });

            Assert.Throws<InvalidOperationException>(() => _router.On("a.b", payload => { }));
        }

        [Fact]
        public void Post_before_ready_is_queued_and_sent_in_order_after_ready()
        {
            _router.Post("viewer.render", new { n = 1 });
            _router.Post("viewer.render", new { n = 2 });
            Assert.Empty(_sent);

            _router.Dispatch(Message(MessageRouter.ReadyType));

            Assert.True(_router.IsReady);
            Assert.Equal(2, _sent.Count);
            Assert.Equal(1, (int)JObject.Parse(_sent[0])["payload"]["n"]);
            Assert.Equal(2, (int)JObject.Parse(_sent[1])["payload"]["n"]);
        }

        [Fact]
        public void Messages_posted_by_the_ready_handler_go_out_before_the_queue()
        {
            _router.On(MessageRouter.ReadyType, payload => _router.Post("app.init", new { }));
            _router.Post("viewer.render", new { });

            _router.Dispatch(Message(MessageRouter.ReadyType));

            Assert.Equal(2, _sent.Count);
            Assert.Equal("app.init", (string)JObject.Parse(_sent[0])["type"]);
            Assert.Equal("viewer.render", (string)JObject.Parse(_sent[1])["type"]);
        }

        [Fact]
        public void Post_after_ready_is_sent_immediately_with_type_and_payload()
        {
            _router.Dispatch(Message(MessageRouter.ReadyType));

            _router.Post("app.theme", new { theme = "dark" });
            _router.Post("app.ping", null);

            Assert.Equal(2, _sent.Count);
            JObject first = JObject.Parse(_sent[0]);
            Assert.Equal("app.theme", (string)first["type"]);
            Assert.Equal("dark", (string)first["payload"]["theme"]);
            Assert.Equal(JTokenType.Object, JObject.Parse(_sent[1])["payload"].Type);
        }

        [Fact]
        public void Ready_without_a_handler_is_not_counted_as_ignored()
        {
            _router.Dispatch(Message(MessageRouter.ReadyType));

            Assert.Equal(0, _router.IgnoredCount);
        }

        [Fact]
        public void Reset_drops_the_queue_and_waits_for_the_next_ready()
        {
            _router.Dispatch(Message(MessageRouter.ReadyType));
            _router.Reset();

            _router.Post("viewer.render", new { n = 1 });
            Assert.False(_router.IsReady);
            Assert.Empty(_sent);

            _router.Reset();
            _router.Post("viewer.render", new { n = 2 });
            _router.Dispatch(Message(MessageRouter.ReadyType));

            Assert.Single(_sent);
            Assert.Equal(2, (int)JObject.Parse(_sent[0])["payload"]["n"]);
        }
    }
}
