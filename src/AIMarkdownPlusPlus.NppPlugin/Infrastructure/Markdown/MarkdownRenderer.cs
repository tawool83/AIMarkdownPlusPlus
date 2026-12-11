using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace AIMarkdownPlusPlus.Infrastructure.Markdown
{
    /// <summary>코드 블록 하나의 원문. 채팅의 코드 넣기가 쓴다.</summary>
    public sealed class CodeSnippet
    {
        public CodeSnippet(string language, string text)
        {
            Language = language ?? "";
            Text = text ?? "";
        }

        public string Language { get; }

        public string Text { get; }
    }

    /// <summary>
    /// Markdown을 HTML 조각으로 바꾼다. 미리보기와 채팅이 함께 쓴다.
    /// Design Ref: ai-markdown-plusplus §4.3 렌더링, workspace-chat §14.2, §14.9
    ///
    /// - 원본 MarkdownViewer++와 같은 확장 집합(UseAdvancedExtensions)을 쓴다.
    /// - 미리보기: 최상위 블록마다 data-line(0부터 세는 시작 줄)을 붙인다. 스크롤 동기화가 이 값을 쓴다.
    ///   문서에 든 HTML은 그대로 통과시킨다. 스크립트 실행은 index.html의 CSP가 막는다.
    /// - 채팅: 원시 HTML을 끈다. AI가 쓴 &lt;script&gt;, &lt;img onerror&gt; 같은 것이 글자로 보인다.
    ///   코드 블록마다 data-code(순번)를 붙이고 원문 목록을 돌려준다. 웹은 순번만 보내고, 넣을 글은 호스트의 목록에서 꺼낸다.
    ///
    /// 상태가 없어서 여러 스레드에서 함께 써도 된다.
    /// </summary>
    public sealed class MarkdownRenderer
    {
        public const string LineAttribute = "data-line";
        public const string CodeAttribute = "data-code";

        private readonly MarkdownPipeline _pipeline;
        private readonly bool _lineAttributes;

        /// <summary>미리보기용: 원시 HTML을 통과시키고 줄 번호를 붙인다.</summary>
        public MarkdownRenderer()
            : this(allowHtml: true, lineAttributes: true)
        {
        }

        public MarkdownRenderer(bool allowHtml, bool lineAttributes)
        {
            var builder = new MarkdownPipelineBuilder().UseAdvancedExtensions();
            if (!allowHtml) builder.DisableHtml();
            _pipeline = builder.Build();
            _lineAttributes = lineAttributes;
        }

        /// <summary>채팅에 쓰는 설정: 원시 HTML 끔, 줄 번호 없음.</summary>
        public static MarkdownRenderer ForChat()
        {
            return new MarkdownRenderer(allowHtml: false, lineAttributes: false);
        }

        public string Render(string markdown)
        {
            return Render(markdown, null);
        }

        /// <summary>codeBlocks가 있으면 코드 블록의 원문을 문서 순서대로 담고, HTML에 그 순번을 붙인다.</summary>
        public string Render(string markdown, IList<CodeSnippet> codeBlocks)
        {
            if (string.IsNullOrEmpty(markdown)) return "";

            MarkdownDocument document = Markdig.Markdown.Parse(markdown, _pipeline);
            if (_lineAttributes)
            {
                foreach (Block block in document)
                {
                    block.GetAttributes().AddPropertyIfNotExist(
                        LineAttribute, block.Line.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (codeBlocks != null)
            {
                foreach (CodeBlock code in document.Descendants<CodeBlock>())
                {
                    // 수식 블록처럼 코드로 그려지지 않는 것은 뺀다.
                    if (code.GetType() != typeof(CodeBlock) && code.GetType() != typeof(FencedCodeBlock)) continue;

                    var fenced = code as FencedCodeBlock;
                    string language = fenced != null ? (fenced.Info ?? "").Trim() : "";
                    code.GetAttributes().AddPropertyIfNotExist(
                        CodeAttribute, codeBlocks.Count.ToString(CultureInfo.InvariantCulture));
                    codeBlocks.Add(new CodeSnippet(language, code.Lines.ToString()));
                }
            }

            using (var writer = new StringWriter(CultureInfo.InvariantCulture))
            {
                var renderer = new HtmlRenderer(writer);
                _pipeline.Setup(renderer);
                renderer.Render(document);
                writer.Flush();
                return writer.ToString();
            }
        }
    }
}
