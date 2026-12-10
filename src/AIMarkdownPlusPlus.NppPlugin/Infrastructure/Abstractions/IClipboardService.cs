namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>클립보드 쓰기. UI 스레드에서 호출한다.</summary>
    public interface IClipboardService
    {
        void SetText(string text);

        /// <summary>CF_HTML 형식과 일반 텍스트를 함께 넣는다.</summary>
        void SetHtml(string cfHtml, string plainText);
    }
}
