using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using AIMarkdownPlusPlus.Core.Tasks;

namespace AIMarkdownPlusPlus.Core.Workspace
{
    /// <summary>작업 폴더의 파일을 센 결과. Design Ref: workspace-chat §3.4</summary>
    public sealed class WorkspaceSummary
    {
        /// <summary>폴더가 없다.</summary>
        public static readonly WorkspaceSummary Missing = new WorkspaceSummary(false, 0, 0, false, 0);

        public WorkspaceSummary(bool exists, int fileCount, int documentCount, bool truncated, int skippedFolders)
        {
            Exists = exists;
            FileCount = fileCount;
            DocumentCount = documentCount;
            Truncated = truncated;
            SkippedFolders = skippedFolders;
        }

        public bool Exists { get; }

        /// <summary>제외 규칙을 통과한 전체 파일 수.</summary>
        public int FileCount { get; }

        /// <summary>그중 문서(md, markdown, txt).</summary>
        public int DocumentCount { get; }

        /// <summary>상한(파일 수 또는 시간)에 걸려 세다 말았다.</summary>
        public bool Truncated { get; }

        /// <summary>읽을 수 없어 건너뛴 폴더 수.</summary>
        public int SkippedFolders { get; }
    }

    /// <summary>
    /// 작업 폴더의 파일을 센다. 이름과 특성만 보고 내용은 읽지 않는다. Design Ref: workspace-chat §3.4
    ///
    /// 세지 않는 것: 이름이 "."으로 시작하는 폴더(.git 등), 숨김·시스템 특성이 있는 폴더와 파일,
    /// 다른 곳을 가리키는 링크(심볼릭 링크, 정션).
    /// 시간이 걸릴 수 있으므로 UI 스레드가 아닌 곳에서 부른다.
    /// </summary>
    public static class WorkspaceScanner
    {
        public const int DefaultMaxFiles = 20000;

        public static readonly TimeSpan DefaultTimeLimit = TimeSpan.FromSeconds(2);

        private const FileAttributes Excluded = FileAttributes.Hidden | FileAttributes.System;

        /// <summary>기본 확장자(ToolFileTypes.Default)로 문서인지. 확장자로만 판단한다.</summary>
        public static bool IsDocument(string fileName)
        {
            return ToolFileTypes.DefaultTypes.Includes(fileName);
        }

        /// <summary>
        /// 폴더가 없으면 WorkspaceSummary.Missing을 돌려준다.
        /// 취소되면 OperationCanceledException을 던지고 부분 결과는 돌려주지 않는다.
        /// </summary>
        public static WorkspaceSummary Scan(
            string root, CancellationToken cancellation, int maxFiles = DefaultMaxFiles, TimeSpan? timeLimit = null,
            ToolFileTypes types = null)
        {
            // 문서로 세는 확장자는 AI가 읽을 확장자 설정과 같다. Design Ref: workspace-chat §15.1
            ToolFileTypes documentTypes = types ?? ToolFileTypes.DefaultTypes;
            if (string.IsNullOrEmpty(root)) return WorkspaceSummary.Missing;

            TimeSpan limit = timeLimit ?? DefaultTimeLimit;
            Stopwatch clock = Stopwatch.StartNew();

            int files = 0;
            int documents = 0;
            int skipped = 0;
            bool isRoot = true;

            var pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                if (clock.Elapsed > limit) return new WorkspaceSummary(true, files, documents, true, skipped);

                string directory = pending.Pop();
                bool denied;
                List<NativeEntry> entries = NativeFiles.List(directory, out denied);
                if (entries == null)
                {
                    // 세는 사이에 없어진 하위 폴더는 넘어간다. 루트가 없으면 "없음"이다.
                    if (isRoot) return WorkspaceSummary.Missing;
                    continue;
                }
                isRoot = false;
                if (denied) skipped++;

                foreach (NativeEntry entry in entries)
                {
                    if ((entry.Attributes & Excluded) != 0 || entry.IsLink) continue;

                    if (entry.IsDirectory)
                    {
                        if (!entry.Name.StartsWith(".", StringComparison.Ordinal)) pending.Push(directory + "\\" + entry.Name);
                        continue;
                    }

                    if (files >= maxFiles) return new WorkspaceSummary(true, files, documents, true, skipped);

                    files++;
                    if (documentTypes.Includes(entry.Name)) documents++;
                }
            }

            return new WorkspaceSummary(true, files, documents, false, skipped);
        }
    }
}
