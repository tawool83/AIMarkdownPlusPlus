using System.Globalization;

namespace AIMarkdownPlusPlus.Infrastructure.Localization
{
    /// <summary>
    /// 화면 글의 언어(한국어, 영어). Notepad++가 켜질 때 한 번 정한다. 메뉴 이름이 그때 등록되므로
    /// 설정에서 바꾸면 다시 켤 때 적용된다. Core 쪽은 같은 값을 CoreText가 따로 가진다(Core는 이 어셈블리를 모른다).
    /// 기본은 한국어다(테스트도 한국어 글을 본다).
    /// </summary>
    public static class UiText
    {
        public const string Auto = "auto";
        public const string Korean = "ko";
        public const string EnglishCode = "en";

        public static bool English { get; private set; }

        /// <summary>"ko" 또는 "en". 웹 페이지의 app.init에 실린다.</summary>
        public static string Language => English ? EnglishCode : Korean;

        /// <summary>설정값(auto, ko, en)을 실제 언어로. auto는 Windows 표시 언어가 한국어면 한국어, 아니면 영어.</summary>
        public static string Resolve(string setting)
        {
            if (setting == Korean || setting == EnglishCode) return setting;
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko" ? Korean : EnglishCode;
        }

        public static void Use(string language)
        {
            English = language == EnglishCode;
        }

        /// <summary>지금 언어의 글.</summary>
        public static string T(string korean, string english)
        {
            return English ? english : korean;
        }
    }
}
