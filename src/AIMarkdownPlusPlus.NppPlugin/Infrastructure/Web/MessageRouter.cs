using System;
using System.Collections.Generic;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Infrastructure.Web
{
    /// <summary>
    /// 호스트와 웹 사이의 메시지를 type별 처리기로 나눠 준다. Design Ref: §4.1
    ///
    /// - 메시지는 { "type": "영역.동작", "payload": { } } 형식이다.
    /// - 등록되지 않은 type과 형식이 틀린 메시지는 무시하고 로그만 남긴다.
    /// - 처리기 안에서 난 예외는 여기서 잡는다. 메시지 하나가 플러그인을 멈추지 않는다.
    /// - 웹이 app.ready를 보내기 전에 Post한 메시지는 모아 두었다가 준비된 뒤에 순서대로 보낸다.
    ///
    /// UI 스레드에서만 쓴다. 동기화하지 않는다.
    /// </summary>
    public sealed class MessageRouter : IWebBridge
    {
        public const string ReadyType = "app.ready";

        private const int MaxQueuedMessages = 200;

        private readonly Action<string> _send;
        private readonly Dictionary<string, Action<JObject>> _handlers =
            new Dictionary<string, Action<JObject>>(StringComparer.Ordinal);
        private readonly Queue<string> _queue = new Queue<string>();

        /// <param name="send">JSON 문자열 하나를 웹으로 보내는 함수.</param>
        public MessageRouter(Action<string> send)
        {
            _send = send ?? throw new ArgumentNullException(nameof(send));
        }

        /// <summary>웹이 app.ready를 보냈는지.</summary>
        public bool IsReady { get; private set; }

        /// <summary>무시한 메시지 수. 진단과 테스트에 쓴다.</summary>
        public int IgnoredCount { get; private set; }

        /// <summary>처리기가 예외를 던진 횟수. 진단과 테스트에 쓴다.</summary>
        public int FailedCount { get; private set; }

        public void On(string type, Action<JObject> handler)
        {
            if (string.IsNullOrEmpty(type)) throw new ArgumentException("type is required", nameof(type));
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (_handlers.ContainsKey(type))
            {
                throw new InvalidOperationException("A handler is already registered for '" + type + "'.");
            }
            _handlers.Add(type, handler);
        }

        public void Post(string type, object payload)
        {
            if (string.IsNullOrEmpty(type)) throw new ArgumentException("type is required", nameof(type));

            string json = JsonConvert.SerializeObject(new WebMessage
            {
                Type = type,
                Payload = payload == null ? new JObject() : JToken.FromObject(payload),
            });

            if (IsReady)
            {
                _send(json);
                return;
            }

            if (_queue.Count >= MaxQueuedMessages)
            {
                _queue.Dequeue();
                Logger.Warn("Message queue is full, dropped the oldest message");
            }
            _queue.Enqueue(json);
        }

        /// <summary>웹에서 받은 JSON 문자열 하나를 처리한다.</summary>
        public void Dispatch(string json)
        {
            WebMessage message = Parse(json);
            if (message == null)
            {
                IgnoredCount++;
                Logger.Warn("Ignored a malformed web message");
                return;
            }

            bool isReadyMessage = message.Type == ReadyType;
            if (isReadyMessage) IsReady = true;

            Action<JObject> handler;
            if (_handlers.TryGetValue(message.Type, out handler))
            {
                try
                {
                    handler(message.Payload as JObject ?? new JObject());
                }
                catch (Exception ex)
                {
                    FailedCount++;
                    Logger.Error("Handler for '" + message.Type + "' failed", ex);
                }
            }
            else if (!isReadyMessage)
            {
                IgnoredCount++;
                Logger.Warn("No handler for web message type '" + message.Type + "'");
            }

            // app.ready 처리기가 보낸 메시지(app.init)가 먼저 나가고, 그 전에 쌓인 메시지가 뒤따른다.
            if (isReadyMessage) Flush();
        }

        /// <summary>
        /// 웹 페이지가 다시 로드된다. 새 페이지가 app.ready를 보낼 때까지 다시 모은다.
        /// 이전 페이지에 보내려던 메시지는 버린다. 모듈이 준비 알림을 받고 상태를 다시 보낸다.
        /// </summary>
        public void Reset()
        {
            IsReady = false;
            _queue.Clear();
        }

        private void Flush()
        {
            while (_queue.Count > 0)
            {
                _send(_queue.Dequeue());
            }
        }

        private static WebMessage Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            try
            {
                var root = JToken.Parse(json) as JObject;
                if (root == null) return null;

                JToken type = root["type"];
                if (type == null || type.Type != JTokenType.String) return null;

                string typeName = (string)type;
                if (string.IsNullOrEmpty(typeName)) return null;

                return new WebMessage { Type = typeName, Payload = root["payload"] };
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
