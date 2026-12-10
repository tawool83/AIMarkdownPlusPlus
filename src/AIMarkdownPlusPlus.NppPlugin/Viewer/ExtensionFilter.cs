using System;
using System.Collections.Generic;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;

namespace AIMarkdownPlusPlus.Viewer
{
    /// <summary>
    /// 어떤 파일을 렌더링할지 정한다. Design Ref: §4.3 확장자 필터
    ///
    /// 원본은 설정 문자열에 확장자가 포함되는지로 비교해서 "md"가 "cmd"에도 맞았다.
    /// 여기서는 쉼표로 나눈 뒤 정확히 일치하는지 비교한다.
    /// </summary>
    public static class ExtensionFilter
    {
        private static readonly char[] Separators = { ',', ';', ' ', '\t' };

        /// <param name="extensions">쉼표로 구분한 확장자. 비어 있으면 모든 파일.</param>
        /// <param name="includeNewFiles">저장 전 문서를 포함할지.</param>
        public static bool Includes(DocumentInfo document, string extensions, bool includeNewFiles)
        {
            if (document == null) return false;
            if (document.IsUntitled) return includeNewFiles;

            HashSet<string> allowed = Parse(extensions);
            if (allowed.Count == 0) return true;

            return allowed.Contains(document.Extension);
        }

        /// <summary>"  .MD, markdown " 같은 입력을 { "md", "markdown" }으로 정리한다.</summary>
        public static HashSet<string> Parse(string extensions)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(extensions)) return result;

            foreach (string part in extensions.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                string extension = part.Trim().TrimStart('.', '*');
                if (extension.Length > 0) result.Add(extension.ToLowerInvariant());
            }
            return result;
        }
    }
}
