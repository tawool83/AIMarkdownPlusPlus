using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Core.Workspace;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Core.Tasks
{
    /// <summary>도구 결과가 가리키는 곳 하나(파일과 줄). 화면에서 누르면 그 줄을 연다.</summary>
    public sealed class ToolReference
    {
        public ToolReference(string path, int line)
        {
            Path = path;
            Line = line;
        }

        /// <summary>작업 폴더 기준 상대 경로("/").</summary>
        public string Path { get; }

        /// <summary>1부터. 0이면 줄을 정하지 않는다.</summary>
        public int Line { get; }

        public string Label => Line > 0 ? Path + ":" + Line.ToString(CultureInfo.InvariantCulture) : Path;
    }

    /// <summary>도구 한 번의 결과.</summary>
    public sealed class ToolOutcome
    {
        public ToolOutcome(string content, bool isError, string summary, IReadOnlyList<ToolReference> references = null)
        {
            Content = content ?? "";
            IsError = isError;
            Summary = summary ?? "";
            References = references ?? new ToolReference[0];
        }

        /// <summary>모델에게 돌려줄 글.</summary>
        public string Content { get; }

        public bool IsError { get; }

        /// <summary>화면에 보일 한 줄 요약. 파일 내용은 넣지 않는다.</summary>
        public string Summary { get; }

        public IReadOnlyList<ToolReference> References { get; }
    }

    /// <summary>
    /// 작업 폴더를 읽는 도구: list_files, search_text, read_file. Design Ref: workspace-chat §15.3
    ///
    /// 모든 경로는 WorkspacePath.TryResolve를 거친다. 다루는 파일은 설정한 확장자(ToolFileTypes)뿐이고,
    /// 점 폴더, 숨김·시스템 항목, 링크는 WorkspaceScanner와 같이 건너뛴다. 쓰는 도구는 없다.
    /// 시간이 걸리므로 UI 스레드가 아닌 곳에서 부른다. 예외를 내지 않고 오류 결과를 돌려준다(취소만 예외).
    /// </summary>
    public sealed class WorkspaceTools
    {
        public const string ListFiles = "list_files";
        public const string SearchText = "search_text";
        public const string ReadFile = "read_file";

        public const int MaxListed = 500;
        public const int MaxMatches = 100;
        public const int MaxMatchLine = 200;
        public const long MaxSearchFileBytes = 2 * 1024 * 1024;
        public const long MaxReadFileBytes = 10 * 1024 * 1024;
        /// <summary>read_file 한 번에 읽는 줄 수: 기본값과 설정할 수 있는 범위. Design Ref: workspace-chat §15.1</summary>
        public const int DefaultReadLines = 2000;
        public const int MinReadLines = 50;
        public const int MaxReadLinesLimit = 10000;

        /// <summary>read_file 한 번의 글자 수 상한. 줄이 아주 긴 파일(한 줄 덤프 등)은 줄 수보다 이것에 먼저 닿는다.</summary>
        public const int MaxReadChars = 150000;
        public const int MaxReferences = 20;
        private const int MaxWalkedFiles = 20000;

        private const FileAttributes Excluded = FileAttributes.Hidden | FileAttributes.System;
        private static readonly TimeSpan ListTimeLimit = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan SearchTimeLimit = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(500);

        private readonly WorkspacePath _workspace;
        private readonly ToolFileTypes _types;
        private readonly int _readLines;

        /// <param name="types">읽을 확장자. null이면 ToolFileTypes.DefaultTypes.</param>
        /// <param name="readLines">read_file 한 번에 읽는 줄 수. MinReadLines~MaxReadLinesLimit로 맞춘다.</param>
        public WorkspaceTools(WorkspacePath workspace, ToolFileTypes types = null, int readLines = DefaultReadLines)
        {
            _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
            _types = types ?? ToolFileTypes.DefaultTypes;
            _readLines = ClampReadLines(readLines);
            Definitions = BuildDefinitions(_types, _readLines);
        }

        /// <summary>범위 밖의 값을 맞춘다. 0 이하는 기본값.</summary>
        public static int ClampReadLines(int lines)
        {
            if (lines <= 0) return DefaultReadLines;
            return Math.Max(MinReadLines, Math.Min(MaxReadLinesLimit, lines));
        }

        public int ReadLines => _readLines;

        /// <summary>모델에게 알려 줄 도구 정의. strict에 맞게 additionalProperties: false로 쓴다. 설명에 읽을 확장자가 들어간다.</summary>
        public IReadOnlyList<ToolDefinition> Definitions { get; }

        public ToolFileTypes Types => _types;

        private static IReadOnlyList<ToolDefinition> BuildDefinitions(ToolFileTypes types, int readLines) => new[]
        {
            new ToolDefinition(
                ListFiles,
                "작업 폴더의 파일(" + types.Describe + ") 목록을 크기와 수정 날짜와 함께 돌려준다. " +
                "어떤 문서가 있는지 모를 때 먼저 쓴다. 최대 " + MaxListed + "개.",
                Schema(
                    new JObject
                    {
                        ["path"] = Prop("string", "이 폴더 아래만 본다. 작업 폴더 기준 상대 경로. 비우면 작업 폴더 전체"),
                        ["pattern"] = Prop("string", "파일 이름 조건. '*.md' 같은 와일드카드, 또는 경로에 들어 있는 글자"),
                    })),
            new ToolDefinition(
                SearchText,
                "작업 폴더의 파일(" + types.Describe + ")에서 글자나 정규식을 찾아 '경로:줄: 내용' 꼴로 돌려준다. 최대 " + MaxMatches + "건. " +
                "찾은 뒤 앞뒤 내용이 필요하면 read_file로 그 줄 근처를 읽는다.",
                Schema(
                    new JObject
                    {
                        ["query"] = Prop("string", "찾을 글자. regex가 true면 .NET 정규식"),
                        ["regex"] = Prop("boolean", "query를 정규식으로 본다. 기본 false"),
                        ["case_sensitive"] = Prop("boolean", "대소문자를 가린다. 기본 false"),
                        ["path"] = Prop("string", "이 폴더나 파일 안에서만 찾는다. 작업 폴더 기준 상대 경로"),
                    },
                    "query")),
            new ToolDefinition(
                ReadFile,
                "파일(" + types.Describe + ") 하나를 줄 번호와 함께 읽는다. 한 번에 최대 " + readLines + "줄. " +
                "더 남았으면 결과 끝에 다음에 읽을 start_line을 알려 준다.",
                Schema(
                    new JObject
                    {
                        ["path"] = Prop("string", "작업 폴더 기준 상대 경로"),
                        ["start_line"] = Prop("integer", "읽기 시작할 줄(1부터). 기본 1"),
                        ["end_line"] = Prop("integer", "마지막 줄(포함). 기본 start_line + " + (readLines - 1)),
                    },
                    "path")),
        };

        /// <summary>도구를 돌린다. 모르는 도구, 잘못된 입력, 폴더 밖 경로는 오류 결과다.</summary>
        public ToolOutcome Run(string name, JObject input, CancellationToken cancellation)
        {
            if (input == null) return Error(name, "도구 입력을 읽지 못했습니다. 입력을 JSON 객체로 다시 보내 주세요.");

            try
            {
                switch (name)
                {
                    case ListFiles: return RunList(input, cancellation);
                    case SearchText: return RunSearch(input, cancellation);
                    case ReadFile: return RunRead(input);
                    default: return Error(name, "모르는 도구입니다: " + name + ". list_files, search_text, read_file 중에서 쓰세요.");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Error(name, "파일을 읽지 못했습니다(" + ex.GetType().Name + "). 다른 파일로 해 보세요.");
            }
        }

        // ── list_files ───────────────────────────────────────────────────────

        private ToolOutcome RunList(JObject input, CancellationToken cancellation)
        {
            string folder;
            string problem;
            if (!TryFolder((string)input["path"], out folder, out problem)) return Error(ListFiles, problem);

            Func<string, bool> filter = NameFilter((string)input["pattern"]);
            bool truncated;
            List<FoundFile> files = Walk(folder, ListTimeLimit, cancellation, out truncated)
                .Where(file => filter(file.Relative))
                .ToList();

            var text = new StringBuilder();
            text.Append("파일 ").Append(files.Count).Append("개");
            if (files.Count > MaxListed) text.Append(" (앞의 ").Append(MaxListed).Append("개만 보인다. path나 pattern으로 좁혀라)");
            if (truncated) text.Append(" (폴더가 커서 다 세지 못했다)");
            text.Append('\n');
            foreach (FoundFile file in files.Take(MaxListed))
            {
                text.Append(file.Relative).Append("  (").Append(Size(file.Size)).Append(", ")
                    .Append(file.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(")\n");
            }

            return new ToolOutcome(text.ToString(), false, "파일 " + files.Count + "개");
        }

        // ── search_text ──────────────────────────────────────────────────────

        private ToolOutcome RunSearch(JObject input, CancellationToken cancellation)
        {
            string query = (string)input["query"];
            if (string.IsNullOrEmpty(query)) return Error(SearchText, "query가 비어 있습니다. 찾을 글자를 넣어 주세요.");

            bool regex = (bool?)input["regex"] == true;
            bool caseSensitive = (bool?)input["case_sensitive"] == true;
            RegexOptions options = RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            Regex pattern;
            try
            {
                pattern = new Regex(regex ? query : Regex.Escape(query), options, RegexTimeout);
            }
            catch (ArgumentException ex)
            {
                return Error(SearchText, "정규식이 올바르지 않습니다: " + ex.Message);
            }

            // path는 폴더일 수도, 파일 하나일 수도 있다.
            string scope = (string)input["path"];
            List<FoundFile> files;
            bool truncated = false;
            string single;
            string problem;
            if (TryDocument(scope, out single, out problem, quiet: true))
            {
                var info = new FileInfo(single);
                files = new List<FoundFile> { new FoundFile(single, _workspace.ToRelative(single), info.Length, info.LastWriteTimeUtc) };
            }
            else
            {
                string folder;
                if (!TryFolder(scope, out folder, out problem)) return Error(SearchText, problem);
                files = Walk(folder, SearchTimeLimit, cancellation, out truncated);
            }

            Stopwatch clock = Stopwatch.StartNew();
            var text = new StringBuilder();
            var references = new List<ToolReference>();
            int matches = 0;
            var matchedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int skippedLarge = 0;
            bool more = false;
            bool slow = false;

            foreach (FoundFile file in files)
            {
                cancellation.ThrowIfCancellationRequested();
                if (clock.Elapsed > SearchTimeLimit)
                {
                    truncated = true;
                    break;
                }
                if (file.Size > MaxSearchFileBytes)
                {
                    skippedLarge++;
                    continue;
                }

                string[] lines = SplitLines(TextFiles.Read(file.Full));
                for (int i = 0; i < lines.Length; i++)
                {
                    bool hit;
                    try
                    {
                        hit = pattern.IsMatch(lines[i]);
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        slow = true;
                        break;
                    }
                    if (!hit) continue;

                    if (matches >= MaxMatches)
                    {
                        more = true;
                        break;
                    }
                    matches++;
                    matchedFiles.Add(file.Relative);
                    string line = lines[i].Trim();
                    if (line.Length > MaxMatchLine) line = line.Substring(0, MaxMatchLine) + "…";
                    text.Append(file.Relative).Append(':').Append(i + 1).Append(": ").Append(line).Append('\n');
                    if (references.Count < MaxReferences) references.Add(new ToolReference(file.Relative, i + 1));
                }
                if (more) break;
            }

            var header = new StringBuilder();
            header.Append(matches).Append("건, 파일 ").Append(matchedFiles.Count).Append("개");
            if (more) header.Append(" (").Append(MaxMatches).Append("건에서 멈췄다. 더 좁은 query나 path를 써라)");
            if (truncated) header.Append(" (시간이나 파일 수 상한으로 일부만 찾았다. path로 좁혀라)");
            if (skippedLarge > 0) header.Append(" (2MB가 넘는 파일 ").Append(skippedLarge).Append("개는 건너뛰었다)");
            if (slow) header.Append(" (정규식이 너무 오래 걸려 일부 파일을 건너뛰었다)");
            header.Append('\n');

            string summary = "\"" + Shorten(query, 30) + "\" → " + matches + "건" + (more ? "+" : "") +
                             (matchedFiles.Count > 0 ? " (파일 " + matchedFiles.Count + "개)" : "");
            return new ToolOutcome(header.ToString() + text, false, summary, references);
        }

        // ── read_file ────────────────────────────────────────────────────────

        private ToolOutcome RunRead(JObject input)
        {
            string full;
            string problem;
            if (!TryDocument((string)input["path"], out full, out problem, quiet: false)) return Error(ReadFile, problem);

            var info = new FileInfo(full);
            if (info.Length > MaxReadFileBytes) return Error(ReadFile, "파일이 너무 큽니다(10MB 초과). search_text로 필요한 줄을 찾아 주세요.");

            string relative = _workspace.ToRelative(full);
            string[] lines = SplitLines(TextFiles.Read(full));
            int total = lines.Length;

            int start = Math.Max(1, (int?)input["start_line"] ?? 1);
            if (start > total && total > 0)
            {
                return Error(ReadFile, relative + "는 " + total + "줄입니다. start_line을 " + total + " 이하로 주세요.");
            }
            int end = (int?)input["end_line"] ?? start + _readLines - 1;
            end = Math.Min(Math.Min(end, total), start + _readLines - 1);
            if (end < start) end = Math.Min(total, start);

            var body = new StringBuilder();
            int last = start - 1;
            for (int line = start; line <= end; line++)
            {
                string text = lines[line - 1];
                if (body.Length + text.Length > MaxReadChars && line > start) break;
                body.Append(line.ToString(CultureInfo.InvariantCulture).PadLeft(5)).Append("| ").Append(text).Append('\n');
                last = line;
            }

            var result = new StringBuilder();
            result.Append(relative).Append(" (전체 ").Append(total).Append("줄) ").Append(start).Append('~').Append(last).Append("줄\n");
            result.Append(body);
            if (last < total) result.Append("(더 있다. 다음은 start_line=").Append(last + 1).Append(")\n");

            return new ToolOutcome(
                result.ToString(), false, relative + " (" + start + "~" + last + "줄)",
                new[] { new ToolReference(relative, start) });
        }

        // ── 경로와 파일 ──────────────────────────────────────────────────────

        private sealed class FoundFile
        {
            public FoundFile(string full, string relative, long size, DateTime lastWriteUtc)
            {
                Full = full;
                Relative = relative;
                Size = size;
                LastWriteUtc = lastWriteUtc;
            }

            public string Full { get; }
            public string Relative { get; }
            public long Size { get; }
            public DateTime LastWriteUtc { get; }
        }

        /// <summary>폴더 인자. 비었거나 "."이면 작업 폴더 전체.</summary>
        private bool TryFolder(string path, out string folder, out string problem)
        {
            folder = null;
            string trimmed = (path ?? "").Trim();
            if (trimmed.Length == 0 || trimmed == "." || trimmed == "./" || trimmed == "/")
            {
                folder = _workspace.Root;
                problem = null;
                return true;
            }

            if (!_workspace.TryResolve(trimmed, out folder) || IsExcluded(folder))
            {
                problem = "작업 폴더 밖이거나 볼 수 없는 경로입니다: " + trimmed + ". 작업 폴더 기준 상대 경로를 쓰세요.";
                return false;
            }
            if (!Directory.Exists(folder))
            {
                problem = "폴더가 없습니다: " + trimmed + ". list_files로 경로를 확인하세요.";
                return false;
            }
            problem = null;
            return true;
        }

        /// <summary>읽을 파일 인자. quiet이면 파일이 아닐 때 문구를 만들지 않는다(search_text가 폴더인지 먼저 본다).</summary>
        private bool TryDocument(string path, out string full, out string problem, bool quiet)
        {
            full = null;
            problem = null;
            string trimmed = (path ?? "").Trim();
            if (trimmed.Length == 0)
            {
                if (!quiet) problem = "path가 비어 있습니다. list_files로 경로를 확인하세요.";
                return false;
            }

            string resolved;
            if (!_workspace.TryResolve(trimmed, out resolved) || IsExcluded(resolved))
            {
                if (!quiet) problem = "작업 폴더 밖이거나 볼 수 없는 경로입니다: " + trimmed + ". 작업 폴더 기준 상대 경로를 쓰세요.";
                return false;
            }
            if (!File.Exists(resolved))
            {
                if (!quiet) problem = "파일이 없습니다: " + trimmed + ". list_files나 search_text로 경로를 확인하세요.";
                return false;
            }
            if (!_types.Includes(resolved))
            {
                if (!quiet) problem = "이 확장자의 파일만 읽을 수 있습니다(" + _types.Describe + "): " + trimmed + ". 다른 확장자는 사용자가 설정에서 더할 수 있습니다.";
                return false;
            }
            if ((File.GetAttributes(resolved) & Excluded) != 0)
            {
                if (!quiet) problem = "숨김 파일은 읽지 않습니다: " + trimmed;
                return false;
            }

            full = resolved;
            return true;
        }

        /// <summary>점으로 시작하는 폴더나 파일을 거친다(.git 등). WorkspaceScanner가 세지 않는 것과 맞춘다.</summary>
        private bool IsExcluded(string full)
        {
            string relative = _workspace.ToRelative(full);
            return relative.Split('/').Any(part => part.StartsWith(".", StringComparison.Ordinal));
        }

        /// <summary>폴더 아래의 문서. 상대 경로 순으로 정렬한다.</summary>
        private List<FoundFile> Walk(string folder, TimeSpan limit, CancellationToken cancellation, out bool truncated)
        {
            truncated = false;
            Stopwatch clock = Stopwatch.StartNew();
            var found = new List<FoundFile>();
            var pending = new Stack<string>();
            pending.Push(folder);
            int walked = 0;

            while (pending.Count > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                if (clock.Elapsed > limit || walked >= MaxWalkedFiles)
                {
                    truncated = true;
                    break;
                }

                string directory = pending.Pop();
                bool denied;
                List<NativeEntry> entries = NativeFiles.List(directory, out denied);
                if (entries == null) continue;

                foreach (NativeEntry entry in entries)
                {
                    if ((entry.Attributes & Excluded) != 0 || entry.IsLink) continue;
                    if (entry.Name.StartsWith(".", StringComparison.Ordinal)) continue;

                    string full = directory + "\\" + entry.Name;
                    if (entry.IsDirectory)
                    {
                        pending.Push(full);
                        continue;
                    }

                    walked++;
                    if (!_types.Includes(entry.Name)) continue;
                    found.Add(new FoundFile(full, _workspace.ToRelative(full), entry.Size, entry.LastWriteUtc));
                }
            }

            found.Sort((a, b) => string.Compare(a.Relative, b.Relative, StringComparison.OrdinalIgnoreCase));
            return found;
        }

        /// <summary>'*.md' 같은 와일드카드면 이름에, 아니면 상대 경로 전체에 글자가 들어 있는지 본다.</summary>
        private static Func<string, bool> NameFilter(string pattern)
        {
            string trimmed = (pattern ?? "").Trim();
            if (trimmed.Length == 0) return relative => true;

            if (trimmed.IndexOf('*') >= 0 || trimmed.IndexOf('?') >= 0)
            {
                var wildcard = new Regex(
                    "^" + Regex.Escape(trimmed).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                return relative => wildcard.IsMatch(relative.Substring(relative.LastIndexOf('/') + 1));
            }
            return relative => relative.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static string[] SplitLines(string text)
        {
            if (text.Length == 0) return new string[0];
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            // 끝의 줄바꿈 뒤에 생기는 빈 줄은 줄로 세지 않는다(에디터와 같다).
            return lines.Length > 1 && lines[lines.Length - 1].Length == 0 ? lines.Take(lines.Length - 1).ToArray() : lines;
        }

        private static string Size(long bytes)
        {
            if (bytes < 1024) return bytes + "B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + "KB";
            return (bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + "MB";
        }

        private static string Shorten(string text, int max)
        {
            string single = text.Replace('\n', ' ').Replace('\r', ' ');
            return single.Length > max ? single.Substring(0, max) + "…" : single;
        }

        private static ToolOutcome Error(string name, string message)
        {
            return new ToolOutcome(message, true, "실패: " + Shorten(message, 60));
        }

        private static JObject Prop(string type, string description)
        {
            return new JObject { ["type"] = type, ["description"] = description };
        }

        private static JObject Schema(JObject properties, params string[] required)
        {
            var schema = new JObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["additionalProperties"] = false,
            };
            if (required.Length > 0) schema["required"] = new JArray(required.Cast<object>().ToArray());
            return schema;
        }
    }

    /// <summary>문서 파일 읽기. Notepad++처럼 BOM, UTF-8, 시스템 코드 페이지 순으로 본다. Design Ref: workspace-chat §15.3</summary>
    public static class TextFiles
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static string Read(string path)
        {
            return Decode(File.ReadAllBytes(path));
        }

        public static string Decode(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                // UTF-8이 아니면 ANSI(한국어 Windows는 CP949)로 본다.
                return Encoding.Default.GetString(bytes);
            }
        }
    }
}
