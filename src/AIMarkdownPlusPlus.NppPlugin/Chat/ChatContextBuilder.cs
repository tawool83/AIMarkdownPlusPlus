using System.Collections.Generic;
using System.Text;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>질문에 붙인 자료 하나. 내용은 보낼 때와 기록에만 쓰고, 화면에는 이름과 줄 수만 보인다.</summary>
    public sealed class ChatAttachment
    {
        public const string DocumentKind = "document";
        public const string SelectionKind = "selection";

        /// <summary>변경안을 적용했는지 거절했는지 모델에게 알리는 글. 다음 질문 앞에 붙는다. Design Ref: workspace-chat §15.6</summary>
        public const string ChangesKind = "changes";

        public ChatAttachment(string kind, string name, string content)
        {
            Kind = kind == SelectionKind || kind == ChangesKind ? kind : DocumentKind;
            Name = string.IsNullOrEmpty(name) ? UiText.T("문서", "document") : name;
            Content = content ?? "";
            Lines = CountLines(Content);
        }

        public string Kind { get; }

        public string Name { get; }

        public string Content { get; }

        public int Lines { get; }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;

            int lines = 1;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\n' || (c == '\r' && (i + 1 == text.Length || text[i + 1] != '\n'))) lines++;
            }
            // 끝의 줄바꿈 뒤는 줄로 세지 않는다.
            char last = text[text.Length - 1];
            return last == '\n' || last == '\r' ? lines - 1 : lines;
        }
    }

    /// <summary>
    /// 현재 문서와 선택 영역을 질문에 붙인다. Design Ref: workspace-chat §14.7 맥락 첨부 (FR-14)
    ///
    /// 형식: 질문 앞에 &lt;document name="…"&gt;…&lt;/document&gt;, &lt;selection name="…"&gt;…&lt;/selection&gt;.
    /// 크기를 넘으면 보내지 않는다. 조용히 자르지 않는다.
    /// </summary>
    public static class ChatContextBuilder
    {
        /// <summary>한 질문에 붙일 수 있는 글자 수(모든 첨부의 합).</summary>
        public const int MaxChars = 400000;

        /// <summary>UTF-8 한 글자는 최대 3바이트(BMP 밖은 4바이트에 두 글자)다. 이보다 크면 읽지 않고도 넘는다.</summary>
        public const long MaxBytesBeforeReading = MaxChars * 3L;

        /// <summary>공급자에게 보낼 user 메시지 글.</summary>
        public static string Compose(IReadOnlyList<ChatAttachment> attachments, string question)
        {
            if (attachments == null || attachments.Count == 0) return question ?? "";

            var text = new StringBuilder();
            foreach (ChatAttachment attachment in attachments)
            {
                text.Append('<').Append(attachment.Kind).Append(" name=\"").Append(EscapeAttribute(attachment.Name)).Append("\">\n");
                text.Append(attachment.Content);
                if (attachment.Content.Length > 0 && !attachment.Content.EndsWith("\n")) text.Append('\n');
                text.Append("</").Append(attachment.Kind).Append(">\n\n");
            }
            text.Append(question ?? "");
            return text.ToString();
        }

        public static int TotalChars(IReadOnlyList<ChatAttachment> attachments)
        {
            int total = 0;
            if (attachments == null) return 0;
            foreach (ChatAttachment attachment in attachments) total += attachment.Content.Length;
            return total;
        }

        public static string TooLarge(int chars)
        {
            return UiText.T("붙일 내용이 너무 큽니다(", "The attachment is too large (") + chars.ToString("N0") + UiText.T("자). 한 번에 ", " characters). You can attach up to ") + MaxChars.ToString("N0") +
                   UiText.T("자까지 붙일 수 있습니다. 선택 영역으로 줄여 주세요.", " characters at a time. Attach a selection instead.");
        }

        private static string EscapeAttribute(string value)
        {
            return value.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;")
                        .Replace("\r", " ").Replace("\n", " ");
        }
    }
}
