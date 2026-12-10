using System.Globalization;
using System.IO;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace AIMarkdownPlusPlus.Viewer
{
    /// <summary>
    /// Markdown을 HTML 조각으로 바꾼다. Design Ref: §4.3 렌더링
    ///
    /// - 원본 MarkdownViewer++와 같은 확장 집합(UseAdvancedExtensions)을 쓴다.
    /// - 최상위 블록마다 data-line(0부터 세는 시작 줄)을 붙인다. 스크롤 동기화가 이 값을 쓴다.
    /// - 문서에 든 HTML은 그대로 통과시킨다. 스크립트 실행은 index.html의 CSP가 막는다 (§7).
    ///
    /// 상태가 없어서 여러 스레드에서 함께 써도 된다.
    /// </summary>
    public sealed class MarkdownRenderer
    {
        public const string LineAttribute = "data-line";

        private readonly MarkdownPipeline _pipeline =
            new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

        public string Render(string markdown)
        {
            if (string.IsNullOrEmpty(markdown)) return "";

            MarkdownDocument document = Markdown.Parse(markdown, _pipeline);
            foreach (Block block in document)
            {
                block.GetAttributes().AddPropertyIfNotExist(
                    LineAttribute, block.Line.ToString(CultureInfo.InvariantCulture));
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
