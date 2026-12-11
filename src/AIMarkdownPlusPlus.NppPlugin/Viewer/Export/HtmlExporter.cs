using System.Collections.Generic;
using System.Net;
using System.Text;

namespace AIMarkdownPlusPlus.Viewer.Export
{
    /// <summary>
    /// 본문과 스타일을 파일 하나짜리 HTML 문서로 조립한다. Design Ref: §4.3 내보내기
    /// 외부 파일을 참조하지 않는다(문서가 가리키는 이미지는 예외). 항상 라이트 테마다.
    /// </summary>
    public static class HtmlExporter
    {
        public const string StartFragment = "<!--StartFragment-->";
        public const string EndFragment = "<!--EndFragment-->";

        // Design Ref: §7 — 패널에서 실행되지 않던 문서 안의 스크립트가 내보낸 파일에서 실행되면 안 된다.
        // 스타일은 이 파일 안의 것만, 이미지는 어디서든(로컬 파일 포함) 허용한다.
        private const string ContentSecurityPolicy =
            "default-src 'none'; style-src 'unsafe-inline'; img-src * data: file:";

        /// <param name="title">문서 제목. 보통 파일 이름.</param>
        /// <param name="bodyHtml">웹에서 받은 본문. 하이라이팅이 적용돼 있고 버튼은 빠져 있다.</param>
        /// <param name="styles">순서대로 넣을 CSS. 뒤의 것이 앞의 것을 덮는다.</param>
        /// <param name="markFragment">본문 앞뒤에 CF_HTML의 조각 표시를 넣는다 (클립보드 복사용).</param>
        public static string Build(string title, string bodyHtml, IEnumerable<string> styles, bool markFragment = false)
        {
            var html = new StringBuilder();
            html.Append("<!DOCTYPE html>\n<html>\n<head>\n<meta charset=\"UTF-8\">\n");
            html.Append("<meta http-equiv=\"Content-Security-Policy\" content=\"")
                .Append(ContentSecurityPolicy).Append("\">\n");
            html.Append("<title>").Append(WebUtility.HtmlEncode(title ?? "")).Append("</title>\n");

            if (styles != null)
            {
                foreach (string css in styles)
                {
                    if (string.IsNullOrWhiteSpace(css)) continue;
                    html.Append("<style>\n").Append(EscapeStyle(css)).Append("\n</style>\n");
                }
            }

            html.Append("</head>\n<body>\n<main id=\"content\" class=\"markdown\">");
            if (markFragment) html.Append(StartFragment);
            html.Append(bodyHtml ?? "");
            if (markFragment) html.Append(EndFragment);
            html.Append("</main>\n</body>\n</html>\n");
            return html.ToString();
        }

        /// <summary>CSS 안의 "&lt;/style"이 style 요소를 닫아 버리지 않게 한다 (사용자 CSS).</summary>
        private static string EscapeStyle(string css)
        {
            return css.Replace("</", "<\\/");
        }
    }
}
