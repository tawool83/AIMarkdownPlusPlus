using System;
using System.IO;
using System.Linq;

namespace AIMarkdownPlusPlus.Core.Tasks
{
    /// <summary>
    /// 변경안을 적용하기 전의 원본 사본. Design Ref: workspace-chat §12.3, §15.6
    /// 위치는 설정 폴더의 backups\{변경안 ID}\{순번}-{파일 이름}.orig. 작업 폴더 안에는 두지 않는다.
    /// 보관: 30일이 지났거나 최근 200개 변경안 밖인 것은 새로 남길 때 지운다. Design Ref: workspace-chat §15.7
    /// </summary>
    public sealed class BackupStore
    {
        public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

        public const int KeepCount = 200;

        private readonly string _root;
        private readonly Func<DateTime> _now;

        public BackupStore(string root, Func<DateTime> now = null)
        {
            if (string.IsNullOrEmpty(root)) throw new ArgumentException("root is empty", nameof(root));
            _root = root;
            _now = now ?? (() => DateTime.UtcNow);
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
            bool fresh = !Directory.Exists(folder);
            Directory.CreateDirectory(folder);
            if (fresh) Prune(folder);
            string name = fileIndex + "-" + Safe(Path.GetFileName((relativePath ?? "").Replace('/', '\\'))) + ".orig";
            string path = Path.Combine(folder, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        /// <summary>남긴 원본. 없으면(보관 기간이 지나 지웠으면) null.</summary>
        public byte[] Read(string backupFile)
        {
            if (string.IsNullOrEmpty(backupFile) || !IsInside(backupFile) || !File.Exists(backupFile)) return null;
            return File.ReadAllBytes(backupFile);
        }

        /// <summary>오래된 변경안의 사본을 지운다. 지우지 못한 것은 다음에 다시 본다.</summary>
        public void Prune(string keep = null)
        {
            if (!Directory.Exists(_root)) return;
            DateTime limit = _now() - KeepFor;
            var folders = new DirectoryInfo(_root).GetDirectories()
                .Where(folder => keep == null || !string.Equals(folder.FullName, Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(folder => folder.CreationTimeUtc)
                .ToList();
            int kept = keep == null ? 0 : 1;
            foreach (DirectoryInfo folder in folders)
            {
                if (kept < KeepCount && folder.CreationTimeUtc >= limit)
                {
                    kept++;
                    continue;
                }
                try
                {
                    folder.Delete(true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }

        private bool IsInside(string path)
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetFullPath(_root).TrimEnd('\\') + "\\";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private static string Safe(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string cleaned = new string((name ?? "").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
            return cleaned.Length == 0 ? "file" : cleaned;
        }
    }
}
