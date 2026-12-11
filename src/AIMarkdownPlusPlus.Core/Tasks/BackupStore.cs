using System;
using System.IO;
using System.Linq;

namespace AIMarkdownPlusPlus.Core.Tasks
{
    /// <summary>
    /// 변경안을 적용하기 전의 원본 사본. Design Ref: workspace-chat §12.3, §15.6
    /// 위치는 설정 폴더의 backups\{변경안 ID}\{순번}-{파일 이름}.orig. 작업 폴더 안에는 두지 않는다.
    /// 되돌리기와 보관 기간은 module-13에서 붙인다.
    /// </summary>
    public sealed class BackupStore
    {
        private readonly string _root;

        public BackupStore(string root)
        {
            if (string.IsNullOrEmpty(root)) throw new ArgumentException("root is empty", nameof(root));
            _root = root;
        }

        /// <summary>설정 폴더 아래의 backups.</summary>
        public static BackupStore InConfig(string configDirectory)
        {
            return new BackupStore(Path.Combine(configDirectory, "backups"));
        }

        public string Root => _root;

        /// <summary>원본 바이트를 남기고 그 파일의 경로를 돌려준다.</summary>
        public string Save(string proposalId, int fileIndex, string relativePath, byte[] bytes)
        {
            string folder = Path.Combine(_root, Safe(proposalId));
            Directory.CreateDirectory(folder);
            string name = fileIndex + "-" + Safe(Path.GetFileName((relativePath ?? "").Replace('/', '\\'))) + ".orig";
            string path = Path.Combine(folder, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static string Safe(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string cleaned = new string((name ?? "").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
            return cleaned.Length == 0 ? "file" : cleaned;
        }
    }
}
