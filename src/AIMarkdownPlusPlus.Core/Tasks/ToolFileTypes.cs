using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AIMarkdownPlusPlus.Core.Tasks
{
    /// <summary>
    /// 작업 폴더의 도구가 읽을 파일 확장자. 설정 문자열("md, .SQL, *.txt")에서 만든다. Design Ref: workspace-chat §15.1
    /// 확장자로만 판단하고, 글자·숫자·_·-·+ 로 된 16자 이하만 받는다. 쓸 만한 값이 하나도 없으면 기본값을 쓴다.
    /// </summary>
    public sealed class ToolFileTypes
    {
        /// <summary>기본값. 설정 창과 설정 파일의 기본값이기도 하다.</summary>
        public const string Default = "md, markdown, txt, sql";

        public const int MaxCount = 50;
        public const int MaxLength = 16;

        private static readonly char[] Separators = { ',', ';', ' ', '\t', '\r', '\n' };

        private readonly HashSet<string> _set;

        private ToolFileTypes(IReadOnlyList<string> extensions)
        {
            Extensions = extensions;
            _set = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
        }

        public static ToolFileTypes DefaultTypes { get; } = Parse(Default);

        /// <summary>점 없이 소문자로, 적은 순서대로.</summary>
        public IReadOnlyList<string> Extensions { get; }

        /// <summary>"md, markdown, txt, sql". 도구 설명과 오류 문구에 쓴다.</summary>
        public string Describe => string.Join(", ", Extensions);

        public static ToolFileTypes Parse(string text)
        {
            var found = new List<string>();
            foreach (string part in (text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                string extension = part.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant();
                if (!IsValid(extension) || found.Contains(extension)) continue;
                found.Add(extension);
                if (found.Count == MaxCount) break;
            }
            // Default 자체는 늘 값이 있으므로 DefaultTypes를 만들 때 이쪽으로 오지 않는다.
            return found.Count > 0 ? new ToolFileTypes(found) : DefaultTypes;
        }

        /// <summary>파일 이름(또는 경로)의 확장자가 목록에 있는가.</summary>
        public bool Includes(string fileName)
        {
            string extension = Path.GetExtension(fileName ?? "");
            return extension.Length > 1 && _set.Contains(extension.Substring(1));
        }

        private static bool IsValid(string extension)
        {
            return extension.Length > 0 && extension.Length <= MaxLength
                && extension.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '+');
        }
    }
}
