using System.Threading.Tasks;

namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>PDF 인쇄 설정. 길이는 인치다 (WebView2의 단위).</summary>
    public sealed class PdfPrintOptions
    {
        public bool Landscape { get; set; }

        /// <summary>세로 방향 기준의 용지 너비.</summary>
        public double PageWidthInches { get; set; }

        /// <summary>세로 방향 기준의 용지 높이.</summary>
        public double PageHeightInches { get; set; }

        public double MarginLeftInches { get; set; }

        public double MarginTopInches { get; set; }

        public double MarginRightInches { get; set; }

        public double MarginBottomInches { get; set; }
    }

    /// <summary>
    /// 패널에 떠 있는 웹 페이지에 대한 요청-응답 방식의 접근. 내보내기에 쓴다.
    /// 메시지(IWebBridge)와 달리 결과를 기다려서 받는다. 모든 멤버는 UI 스레드에서 호출한다.
    /// </summary>
    public interface IWebPage
    {
        /// <summary>
        /// JavaScript 식을 평가하고 결과를 JSON 문자열로 돌려준다.
        /// 페이지가 준비되지 않았으면 null을 돌려준다.
        /// </summary>
        Task<string> EvaluateAsync(string expression);

        /// <summary>지금 화면의 페이지를 PDF 파일로 저장한다. 페이지가 준비되지 않았거나 실패하면 false.</summary>
        Task<bool> PrintToPdfAsync(string path, PdfPrintOptions options);
    }
}
