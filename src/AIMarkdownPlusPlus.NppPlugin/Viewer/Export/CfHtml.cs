using System;
using System.Globalization;
using System.Text;

namespace AIMarkdownPlusPlus.Viewer.Export
{
    /// <summary>
    /// 클립보드의 "HTML Format"(CF_HTML) 문자열을 만든다.
    /// 앞에 붙는 헤더가 문서와 조각의 위치를 UTF-8 바이트 오프셋으로 알려 준다.
    /// Word나 메일 프로그램은 조각(StartFragment~EndFragment)을 붙여넣고, 문서의 style을 서식에 쓴다.
    /// </summary>
    public static class CfHtml
    {
        private const string HeaderFormat =
            "Version:0.9\r\n" +
            "StartHTML:{0:D10}\r\n" +
            "EndHTML:{1:D10}\r\n" +
            "StartFragment:{2:D10}\r\n" +
            "EndFragment:{3:D10}\r\n";

        /// <param name="html">
        /// HtmlExporter.StartFragment와 EndFragment 표시가 들어 있는 HTML 문서.
        /// 표시가 없으면 문서 전체를 조각으로 본다.
        /// </param>
        public static string Build(string html)
        {
            html = html ?? "";

            // 헤더의 숫자는 자릿수가 고정이라 길이가 값에 따라 달라지지 않는다.
            int headerBytes = Encoding.UTF8.GetByteCount(string.Format(CultureInfo.InvariantCulture, HeaderFormat, 0, 0, 0, 0));

            int startMarker = html.IndexOf(HtmlExporter.StartFragment, StringComparison.Ordinal);
            int endMarker = html.LastIndexOf(HtmlExporter.EndFragment, StringComparison.Ordinal);

            int fragmentStartChars;
            int fragmentEndChars;
            if (startMarker >= 0 && endMarker > startMarker)
            {
                fragmentStartChars = startMarker + HtmlExporter.StartFragment.Length;
                fragmentEndChars = endMarker;
            }
            else
            {
                fragmentStartChars = 0;
                fragmentEndChars = html.Length;
            }

            int startHtml = headerBytes;
            int endHtml = headerBytes + Encoding.UTF8.GetByteCount(html);
            int startFragment = headerBytes + Encoding.UTF8.GetByteCount(html.Substring(0, fragmentStartChars));
            int endFragment = headerBytes + Encoding.UTF8.GetByteCount(html.Substring(0, fragmentEndChars));

            return string.Format(
                CultureInfo.InvariantCulture, HeaderFormat, startHtml, endHtml, startFragment, endFragment) + html;
        }
    }
}
