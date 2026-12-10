using System;
using System.IO;

namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>
    /// 에디터에 열려 있는 문서 하나의 식별 정보. Design Ref: §3.3
    /// </summary>
    public sealed class DocumentInfo
    {
        public DocumentInfo(string bufferId, string fullPath)
        {
            BufferId = bufferId ?? "";
            FullPath = fullPath ?? "";

            // 저장 전 문서는 Notepad++가 "new 1" 같은 이름만 돌려준다.
            IsUntitled = !IsRootedPath(FullPath);
            Directory = IsUntitled ? null : Path.GetDirectoryName(FullPath);
            FileName = IsUntitled ? FullPath : Path.GetFileName(FullPath);

            string extension = IsUntitled ? "" : Path.GetExtension(FullPath);
            Extension = extension.TrimStart('.').ToLowerInvariant();
        }

        /// <summary>Notepad++ 버퍼 ID. 같은 문서인지 판단하는 데 쓴다.</summary>
        public string BufferId { get; }

        public string FullPath { get; }

        /// <summary>문서가 있는 폴더. 저장 전 문서는 null.</summary>
        public string Directory { get; }

        public string FileName { get; }

        /// <summary>점 없는 소문자 확장자. 없으면 빈 문자열.</summary>
        public string Extension { get; }

        public bool IsUntitled { get; }

        private static bool IsRootedPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                return Path.IsPathRooted(path);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
