using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Settings;

namespace AIMarkdownPlusPlus.Viewer.Export
{
    /// <summary>설정의 PDF 항목(용지 이름, mm)을 인쇄 설정(인치)으로 바꾼다. Design Ref: §4.3 내보내기</summary>
    public static class PdfExporter
    {
        private const double MillimetersPerInch = 25.4;

        public static PdfPrintOptions ToPrintOptions(PluginSettings settings)
        {
            double width;
            double height;
            PageSizeMm(settings.PdfPageSize, out width, out height);

            int[] margins = settings.PdfMarginsMm;
            bool valid = margins != null && margins.Length == 4;

            return new PdfPrintOptions
            {
                Landscape = settings.PdfOrientation == PdfOrientation.Landscape,
                // 용지 크기는 세로 방향 기준으로 준다. 가로로 돌리는 것은 Landscape가 한다.
                PageWidthInches = width / MillimetersPerInch,
                PageHeightInches = height / MillimetersPerInch,
                MarginLeftInches = (valid ? margins[0] : 5) / MillimetersPerInch,
                MarginTopInches = (valid ? margins[1] : 5) / MillimetersPerInch,
                MarginRightInches = (valid ? margins[2] : 5) / MillimetersPerInch,
                MarginBottomInches = (valid ? margins[3] : 5) / MillimetersPerInch,
            };
        }

        private static void PageSizeMm(PdfPageSize size, out double width, out double height)
        {
            switch (size)
            {
                case PdfPageSize.A3: width = 297; height = 420; break;
                case PdfPageSize.A5: width = 148; height = 210; break;
                case PdfPageSize.Letter: width = 215.9; height = 279.4; break;
                case PdfPageSize.Legal: width = 215.9; height = 355.6; break;
                default: width = 210; height = 297; break;   // A4
            }
        }
    }
}
