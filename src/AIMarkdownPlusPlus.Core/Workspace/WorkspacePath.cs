using System;
using System.IO;
using AIMarkdownPlusPlus.Core;

namespace AIMarkdownPlusPlus.Core.Workspace
{
    /// <summary>
    /// 작업 폴더의 경로. Design Ref: workspace-chat §3.4, §7
    ///
    /// "이 경로가 작업 폴더 안인가"를 판단하는 곳은 여기 하나다. 다른 곳에서 문자열을 따로 비교하지 않는다.
    /// E 단계의 파일 작업(Plan FR-24)이 TryResolve를 통과한 경로만 다룬다.
    /// </summary>
    public sealed class WorkspacePath
    {
        private static readonly char[] Separators = { '\\', '/' };

        // 경로에 올 수 없는 글자. 콜론은 드라이브 글자 뒤에만 올 수 있어 따로 본다.
        private static readonly char[] ForbiddenChars = { '<', '>', '"', '|', '?', '*' };

        private readonly string _prefix;

        private WorkspacePath(string root)
        {
            Root = root;
            _prefix = root + "\\";
        }

        /// <summary>정규화된 절대 경로. 끝에 구분자가 없다.</summary>
        public string Root { get; }

        /// <summary>폴더 이름. 화면에 보여준다.</summary>
        public string Name => Path.GetFileName(Root);

        /// <summary>폴더가 지금 있는지. 연결이 끊긴 드라이브처럼 잠시 없을 수 있다.</summary>
        public bool Exists()
        {
            return Directory.Exists(Root);
        }

        /// <summary>
        /// 작업 폴더로 쓸 수 있는 경로인지 검사한다. 폴더가 실제로 있는지는 보지 않는다.
        /// 안 되는 것: 빈 값, 상대 경로, 드라이브 전체, 사용자 폴더 전체, 네트워크 경로, 잘못된 글자.
        /// </summary>
        public static bool TryCreate(string path, out WorkspacePath workspace, out string reason)
        {
            workspace = null;

            if (string.IsNullOrWhiteSpace(path))
            {
                reason = CoreText.T("폴더 경로가 비어 있습니다.", "The folder path is empty.");
                return false;
            }

            string trimmed = path.Trim();
            if (IsNetworkPath(trimmed))
            {
                reason = CoreText.T("네트워크 경로(\\\\서버\\공유)는 작업 폴더로 쓸 수 없습니다.", "A network path (\\\\server\\share) cannot be a work folder.");
                return false;
            }
            if (!StartsWithDrive(trimmed))
            {
                reason = CoreText.T("드라이브 글자로 시작하는 전체 경로를 넣어 주세요 (예: C:\\work\\notes).", "Enter a full path that starts with a drive letter (for example C:\\work\\notes).");
                return false;
            }

            string full = Normalize(trimmed);
            if (full == null)
            {
                reason = CoreText.T("경로에 쓸 수 없는 글자가 있습니다.", "The path contains characters that are not allowed.");
                return false;
            }
            if (full.Length <= 2)
            {
                reason = CoreText.T("드라이브 전체는 작업 폴더로 쓸 수 없습니다. 그 안의 폴더를 지정해 주세요.", "A whole drive cannot be a work folder. Choose a folder inside it.");
                return false;
            }

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile) &&
                string.Equals(full, profile.TrimEnd(Separators), StringComparison.OrdinalIgnoreCase))
            {
                reason = CoreText.T("사용자 폴더 전체는 작업 폴더로 쓸 수 없습니다. 그 안의 폴더를 지정해 주세요.", "Your whole user folder cannot be a work folder. Choose a folder inside it.");
                return false;
            }

            workspace = new WorkspacePath(full);
            reason = null;
            return true;
        }

        /// <summary>
        /// 작업 폴더 안의 상대 경로나 절대 경로를 받아, 폴더 안이면 절대 경로를 돌려준다.
        /// 폴더 밖("..", 다른 드라이브, 네트워크 경로)이거나 중간에 링크(심볼릭 링크, 정션)가 있으면 false.
        /// 대상이 실제로 있는지는 보지 않는다(새로 만들 파일의 경로도 검사할 수 있어야 한다).
        /// </summary>
        public bool TryResolve(string path, out string fullPath)
        {
            fullPath = null;
            if (string.IsNullOrWhiteSpace(path)) return false;

            string trimmed = path.Trim();
            if (IsNetworkPath(trimmed)) return false;

            string candidate;
            if (StartsWithDrive(trimmed))
            {
                candidate = trimmed;
            }
            else
            {
                // "\폴더"(드라이브 루트 기준)와 "C:폴더"(드라이브의 현재 폴더 기준)는 받지 않는다.
                if (trimmed[0] == '\\' || trimmed[0] == '/' || trimmed.IndexOf(':') >= 0) return false;
                candidate = _prefix + trimmed;
            }

            string full = Normalize(candidate);
            if (full == null) return false;

            bool isRoot = string.Equals(full, Root, StringComparison.OrdinalIgnoreCase);
            if (!isRoot && !full.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase)) return false;
            if (!isRoot && PassesThroughLink(full)) return false;

            fullPath = full;
            return true;
        }

        /// <summary>작업 폴더 기준의 상대 경로. 구분자는 "/"다. 폴더 밖이면 받은 값을 그대로 돌려준다.</summary>
        public string ToRelative(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return "";
            if (string.Equals(fullPath.TrimEnd(Separators), Root, StringComparison.OrdinalIgnoreCase)) return "";
            if (!fullPath.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase)) return fullPath;

            return fullPath.Substring(_prefix.Length).Replace('\\', '/');
        }

        /// <summary>루트 아래에서 대상까지 내려가며, 링크인 폴더나 파일이 하나라도 있는지 본다.</summary>
        private bool PassesThroughLink(string full)
        {
            string current = Root;
            foreach (string part in full.Substring(_prefix.Length).Split('\\'))
            {
                current = current + "\\" + part;
                if (NativeFiles.IsLink(current)) return true;
            }
            return false;
        }

        private static bool IsNetworkPath(string path)
        {
            // "\\서버\공유"와 "\\?\C:\..." 같은 장치 경로를 모두 막는다.
            return path.Length >= 2 && IsSeparator(path[0]) && IsSeparator(path[1]);
        }

        private static bool StartsWithDrive(string path)
        {
            return path.Length >= 3 && IsDriveLetter(path[0]) && path[1] == ':' && IsSeparator(path[2]);
        }

        private static bool IsDriveLetter(char value)
        {
            return (value >= 'A' && value <= 'Z') || (value >= 'a' && value <= 'z');
        }

        private static bool IsSeparator(char value)
        {
            return value == '\\' || value == '/';
        }

        /// <summary>"C:\..." 꼴의 경로를 정규화한다(".."을 풀고 끝의 구분자를 뗀다). 잘못된 경로면 null.</summary>
        private static string Normalize(string path)
        {
            if (path.IndexOfAny(ForbiddenChars) >= 0 || path.IndexOf(':', 2) >= 0) return null;
            foreach (char value in path)
            {
                if (value < ' ') return null;
            }

            string full;
            try
            {
                full = Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException)
            {
                return null;
            }

            if (IsNetworkPath(full)) return null;
            return full.TrimEnd(Separators);
        }
    }
}
