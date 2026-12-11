namespace AIMarkdownPlusPlus.Core
{
    /// <summary>
    /// Core가 내는 글(도구 결과, 경로 검사의 이유)의 언어. 플러그인이 시작할 때 UiText와 같은 값으로 정한다.
    /// 도구 결과는 모델이 읽고 사용자에게 옮기기도 하므로 화면 언어를 따른다. 기본은 한국어다.
    /// </summary>
    public static class CoreText
    {
        public static bool English { get; set; }

        public static string T(string korean, string english)
        {
            return English ? english : korean;
        }
    }
}
