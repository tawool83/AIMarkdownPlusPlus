using System.Collections.Generic;
using AIMarkdownPlusPlus.Infrastructure.Markdown;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>답 하나를 그린 결과: HTML과 코드 블록의 원문 목록(순번 = HTML의 data-code).</summary>
    public sealed class RenderedAnswer
    {
        public static readonly RenderedAnswer Empty = new RenderedAnswer("", new CodeSnippet[0]);

        public RenderedAnswer(string html, IReadOnlyList<CodeSnippet> codeBlocks)
        {
            Html = html ?? "";
            CodeBlocks = codeBlocks;
        }

        public string Html { get; }

        public IReadOnlyList<CodeSnippet> CodeBlocks { get; }
    }

    /// <summary>
    /// 답의 Markdown → HTML. 원시 HTML은 끈다. Design Ref: workspace-chat §14.9
    /// 상태가 없어서 여러 스레드에서 함께 써도 된다.
    /// </summary>
    public sealed class ChatRenderer
    {
        private readonly MarkdownRenderer _renderer = MarkdownRenderer.ForChat();

        public RenderedAnswer Render(string markdown)
        {
            if (string.IsNullOrEmpty(markdown)) return RenderedAnswer.Empty;

            var codeBlocks = new List<CodeSnippet>();
            string html = _renderer.Render(markdown, codeBlocks);
            return new RenderedAnswer(html, codeBlocks);
        }
    }
}
