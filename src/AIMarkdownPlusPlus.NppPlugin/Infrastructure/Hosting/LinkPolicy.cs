using System;

namespace AIMarkdownPlusPlus.Infrastructure.Hosting
{
    /// <summary>패널 안의 링크를 기본 브라우저로 열어도 되는지. 미리보기와 채팅이 함께 쓴다. Design Ref: §7</summary>
    public static class LinkPolicy
    {
        /// <summary>http, https, mailto만 연다. file:, javascript: 같은 것은 열지 않는다.</summary>
        public static bool IsAllowed(string href)
        {
            if (string.IsNullOrWhiteSpace(href)) return false;

            Uri uri;
            if (!Uri.TryCreate(href.Trim(), UriKind.Absolute, out uri)) return false;

            return uri.Scheme == Uri.UriSchemeHttp ||
                   uri.Scheme == Uri.UriSchemeHttps ||
                   uri.Scheme == Uri.UriSchemeMailto;
        }
    }
}
