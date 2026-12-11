using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AIMarkdownPlusPlus.Core.Providers
{
    /// <summary>
    /// Server-Sent Events의 줄 단위 해석기. 글자를 넣으면 완성된 이벤트마다 콜백을 부른다.
    /// 입력이 어디서 끊겨 오든 결과는 같다.
    /// </summary>
    public sealed class SseParser
    {
        private readonly Action<string, string> _onEvent;
        private readonly StringBuilder _line = new StringBuilder();
        private readonly StringBuilder _data = new StringBuilder();
        private string _event = "";
        private bool _hasData;
        private bool _lastWasCarriageReturn;
        private bool _started;

        /// <param name="onEvent">(이벤트 이름, 데이터). 이름이 없는 이벤트는 "message"다.</param>
        public SseParser(Action<string, string> onEvent)
        {
            _onEvent = onEvent ?? throw new ArgumentNullException(nameof(onEvent));
        }

        public void Feed(char[] buffer, int count)
        {
            for (int i = 0; i < count; i++)
            {
                char c = buffer[i];

                if (!_started)
                {
                    _started = true;
                    if (c == '﻿') continue;
                }

                if (c == '\n')
                {
                    // CRLF의 LF는 앞의 CR이 이미 줄을 끝냈다.
                    if (!_lastWasCarriageReturn) EndLine();
                    _lastWasCarriageReturn = false;
                }
                else if (c == '\r')
                {
                    EndLine();
                    _lastWasCarriageReturn = true;
                }
                else
                {
                    _lastWasCarriageReturn = false;
                    _line.Append(c);
                }
            }
        }

        /// <summary>입력이 끝났다. 빈 줄 없이 끝난 마지막 이벤트도 내보낸다.</summary>
        public void Complete()
        {
            if (_line.Length > 0) EndLine();
            Dispatch();
        }

        private void EndLine()
        {
            if (_line.Length == 0)
            {
                Dispatch();
                return;
            }

            string line = _line.ToString();
            _line.Clear();

            if (line[0] == ':') return;   // 주석

            int colon = line.IndexOf(':');
            string field = colon < 0 ? line : line.Substring(0, colon);
            string value = colon < 0 ? "" : line.Substring(colon + 1);
            if (value.Length > 0 && value[0] == ' ') value = value.Substring(1);

            if (field == "event")
            {
                _event = value;
            }
            else if (field == "data")
            {
                if (_hasData) _data.Append('\n');
                _data.Append(value);
                _hasData = true;
            }
        }

        private void Dispatch()
        {
            if (_hasData) _onEvent(_event.Length == 0 ? "message" : _event, _data.ToString());

            _event = "";
            _data.Clear();
            _hasData = false;
        }
    }

    public static class SseReader
    {
        /// <summary>
        /// 스트림을 끝까지 읽으며 이벤트마다 onEvent를 부른다.
        /// onActivity는 바이트를 받을 때마다 불린다(주석 줄과 ping도 포함). 끊긴 연결을 알아채는 데 쓴다.
        /// </summary>
        public static async Task ReadAsync(
            Stream stream, Action<string, string> onEvent, Action onActivity, CancellationToken cancellation)
        {
            var parser = new SseParser(onEvent);
            Decoder decoder = new UTF8Encoding(false).GetDecoder();
            var bytes = new byte[8192];
            var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];

            while (true)
            {
                int read = await stream.ReadAsync(bytes, 0, bytes.Length, cancellation).ConfigureAwait(false);
                if (read == 0) break;

                if (onActivity != null) onActivity();
                int count = decoder.GetChars(bytes, 0, read, chars, 0);
                parser.Feed(chars, count);
            }

            parser.Complete();
        }
    }
}
