using System;
using System.Collections.Generic;
using System.IO;

namespace AIMarkdownPlusPlus.Infrastructure.Web
{
    /// <summary>문서 이미지 요청의 처리 결과.</summary>
    internal sealed class DocResource
    {
        private DocResource(bool found, string filePath, string contentType)
        {
            Found = found;
            FilePath = filePath;
            ContentType = contentType;
        }

        public static readonly DocResource NotFound = new DocResource(false, null, null);

        public static DocResource File(string path, string contentType)
        {
            return new DocResource(true, path, contentType);
        }

        public bool Found { get; }

        public string FilePath { get; }

        public string ContentType { get; }
    }

    /// <summary>
    /// 문서가 가리키는 로컬 이미지의 요청 주소를 파일 경로로 바꾼다. Design Ref: §4.3 상대경로 이미지
    ///
    /// viewer.js가 이미지 주소를 https://doc.aimdpp.example/r?p={원래 주소} 로 바꿔 요청한다.
    /// 원래 주소를 경로가 아니라 쿼리에 담는 이유: 브라우저가 URL 경로의 "../"를 미리 접어 버려서
    /// 문서 폴더 밖(../images/a.png)을 가리킬 수 없기 때문이다.
    ///
    /// Design Ref: §7 — 이미지 확장자만 응답한다. 그 밖의 파일은 찾지 못한 것으로 처리한다.
    /// Design Ref: §7 네트워크 — 문서가 가리킨 네트워크 공유(\\host\share, file://host/)에는 연결하지 않는다.
    /// 문서 자체가 공유 폴더에 있을 때만 같은 공유 안의 이미지를 허용한다.
    ///
    /// Resolve는 파일이 있는지 확인하므로 UI 스레드 밖에서 부른다.
    /// </summary>
    internal static class DocResourceHandler
    {
        public const string RequestPath = "/r";
        public const string PathParameter = "p";

        private static readonly Dictionary<string, string> ContentTypes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { ".png", "image/png" },
                { ".jpg", "image/jpeg" },
                { ".jpeg", "image/jpeg" },
                { ".gif", "image/gif" },
                { ".svg", "image/svg+xml" },
                { ".webp", "image/webp" },
                { ".bmp", "image/bmp" },
                { ".ico", "image/x-icon" },
            };

        /// <param name="baseDirectory">현재 문서의 폴더. 저장 전 문서는 null.</param>
        /// <param name="requestUri">WebView2가 넘겨준 요청 주소.</param>
        public static DocResource Resolve(string baseDirectory, string requestUri)
        {
            string source = ExtractSource(requestUri);
            if (string.IsNullOrWhiteSpace(source)) return DocResource.NotFound;

            // 문서에 "my%20image.png"처럼 적혀 있을 수도, "my image.png"로 적혀 있을 수도 있다.
            DocResource resource = TryResolve(baseDirectory, source);
            if (!resource.Found && source.IndexOf('%') >= 0)
            {
                resource = TryResolve(baseDirectory, SafeUnescape(source));
            }
            return resource;
        }

        private static DocResource TryResolve(string baseDirectory, string source)
        {
            try
            {
                string path = StripQueryAndFragment(source);

                if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                {
                    path = new Uri(path).LocalPath;
                }

                path = path.Replace('/', Path.DirectorySeparatorChar);

                if (!Path.IsPathRooted(path) || path.StartsWith(@"\", StringComparison.Ordinal) &&
                    !path.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    // 상대 경로(또는 드라이브 없는 "\img\a.png")는 문서 폴더가 있어야 풀 수 있다.
                    if (string.IsNullOrEmpty(baseDirectory)) return DocResource.NotFound;
                    path = Path.Combine(baseDirectory, path.TrimStart('\\'));
                }

                string fullPath = Path.GetFullPath(path);
                if (IsNetworkPath(fullPath) && !IsOnSameShare(fullPath, baseDirectory))
                {
                    return DocResource.NotFound;
                }

                string contentType;
                if (!ContentTypes.TryGetValue(Path.GetExtension(fullPath), out contentType))
                {
                    return DocResource.NotFound;
                }

                return System.IO.File.Exists(fullPath)
                    ? DocResource.File(fullPath, contentType)
                    : DocResource.NotFound;
            }
            catch (Exception ex) when (
                ex is ArgumentException || ex is NotSupportedException ||
                ex is PathTooLongException || ex is UriFormatException ||
                ex is System.Security.SecurityException)
            {
                return DocResource.NotFound;
            }
        }

        private static bool IsNetworkPath(string fullPath)
        {
            return fullPath.StartsWith(@"\\", StringComparison.Ordinal);
        }

        private static bool IsOnSameShare(string fullPath, string baseDirectory)
        {
            if (string.IsNullOrEmpty(baseDirectory)) return false;

            string baseRoot = Path.GetPathRoot(Path.GetFullPath(baseDirectory));
            if (string.IsNullOrEmpty(baseRoot) || !IsNetworkPath(baseRoot)) return false;

            return string.Equals(Path.GetPathRoot(fullPath), baseRoot, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>요청 주소의 p 매개변수를 꺼내 디코딩한다.</summary>
        private static string ExtractSource(string requestUri)
        {
            Uri uri;
            if (!Uri.TryCreate(requestUri, UriKind.Absolute, out uri)) return null;
            if (!string.Equals(uri.AbsolutePath, RequestPath, StringComparison.Ordinal)) return null;

            string query = uri.Query.TrimStart('?');
            foreach (string pair in query.Split('&'))
            {
                int equals = pair.IndexOf('=');
                if (equals <= 0) continue;
                if (pair.Substring(0, equals) != PathParameter) continue;

                return SafeUnescape(pair.Substring(equals + 1).Replace('+', ' '));
            }
            return null;
        }

        private static string StripQueryAndFragment(string source)
        {
            int cut = source.IndexOfAny(new[] { '?', '#' });
            return cut >= 0 ? source.Substring(0, cut) : source;
        }

        private static string SafeUnescape(string value)
        {
            try
            {
                return Uri.UnescapeDataString(value);
            }
            catch (UriFormatException)
            {
                return value;
            }
        }
    }
}
