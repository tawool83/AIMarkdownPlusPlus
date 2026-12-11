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
        public ToolOutcome(string content, bool isError, string summary, IReadOnlyList<ToolReference> references = null,
            ChangeProposal proposal = null)
        {
            Content = content ?? "";
            IsError = isError;
            Summary = summary ?? "";
            References = references ?? new ToolReference[0];
            Proposal = proposal;
        }

        /// <summary>propose_changes가 만든 변경안. 다른 도구는 null.</summary>
        public ChangeProposal Proposal { get; }

        /// <summary>모델에게 돌려줄 글.</summary>
        public string Content { get; }

        public bool IsError { get; }

        /// <summary>화면에 보일 한 줄 요약. 파일 내용은 넣지 않는다.</summary>
        public string Summary { get; }

        public IReadOnlyList<ToolReference> References { get; }
    }

    /// <summary>
    /// 작업 폴더를 읽는 도구: list_files, search_text, read_file. 그리고 변경안을 내는 propose_changes.
    /// 파일을 쓰는 것은 사용자가 승인한 뒤의 ApplyChange뿐이다. Design Ref: workspace-chat §15.3, §15.6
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
        public const string ProposeChanges = "propose_changes";

        /// <summary>변경안 하나의 파일 수와 파일 하나의 편집 수.</summary>
        public const int MaxProposalFiles = 20;
        public const int MaxEditsPerFile = 50;

        /// <summary>새 파일 하나의 글자 수 상한.</summary>
        public const int MaxNewFileChars = 500000;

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

        /// <summary>파일 수를 세는 말. 결과의 머리와 요약이 함께 쓴다.</summary>
        private static string FileCount(int files)
        {
            return CoreText.T("파일 " + files + "개", files + " file(s)");
        }

        /// <summary>작업 폴더 밖의 경로. list_files와 read_file이 같은 글을 쓴다.</summary>
        private static string OutsideWorkFolder(string path)
        {
            return CoreText.T(
                "작업 폴더 밖이거나 볼 수 없는 경로입니다: " + path + ". 작업 폴더 기준 상대 경로를 쓰세요.",
                "That path is outside the work folder, or cannot be looked at: " + path +
                ". Use a path relative to the work folder.");
        }

        /// <summary>TryNewFile이 "이미 있다"고 한 것을 CreateFile이 알아보는 조각.</summary>
        private static string ExistsMarker => CoreText.T("이미 있", "already exists");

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
                CoreText.T(
                    "작업 폴더의 파일(" + types.Describe + ") 목록을 크기와 수정 날짜와 함께 돌려준다. " +
                    "어떤 문서가 있는지 모를 때 먼저 쓴다. 최대 " + MaxListed + "개.",
                    "Lists the files in the work folder (" + types.Describe + ") with their size and modification date. " +
                    "Use this first when you do not know what documents are there. At most " + MaxListed + " of them."),
                Schema(
                    new JObject
                    {
                        ["path"] = Prop("string", CoreText.T(
                            "이 폴더 아래만 본다. 작업 폴더 기준 상대 경로. 비우면 작업 폴더 전체",
                            "Look only under this folder. A path relative to the work folder. Empty means the whole work folder")),
                        ["pattern"] = Prop("string", CoreText.T(
                            "파일 이름 조건. '*.md' 같은 와일드카드, 또는 경로에 들어 있는 글자",
                            "A file name condition: a wildcard such as '*.md', or text contained in the path")),
                    })),
            new ToolDefinition(
                SearchText,
                CoreText.T(
                    "작업 폴더의 파일(" + types.Describe + ")에서 글자나 정규식을 찾아 '경로:줄: 내용' 꼴로 돌려준다. 최대 " + MaxMatches + "건. " +
                    "찾은 뒤 앞뒤 내용이 필요하면 read_file로 그 줄 근처를 읽는다.",
                    "Searches the files in the work folder (" + types.Describe + ") for text or a regular expression and returns " +
                    "'path:line: content' lines. At most " + MaxMatches + " of them. " +
                    "When you need what surrounds a hit, read around that line with read_file."),
                Schema(
                    new JObject
                    {
                        ["query"] = Prop("string", CoreText.T(
                            "찾을 글자. regex가 true면 .NET 정규식",
                            "The text to find. A .NET regular expression when regex is true")),
                        ["regex"] = Prop("boolean", CoreText.T(
                            "query를 정규식으로 본다. 기본 false", "Treat query as a regular expression. Default false")),
                        ["case_sensitive"] = Prop("boolean", CoreText.T(
                            "대소문자를 가린다. 기본 false", "Match case. Default false")),
                        ["path"] = Prop("string", CoreText.T(
                            "이 폴더나 파일 안에서만 찾는다. 작업 폴더 기준 상대 경로",
                            "Search only inside this folder or file. A path relative to the work folder")),
                    },
                    "query")),
            new ToolDefinition(
                ReadFile,
                CoreText.T(
                    "파일(" + types.Describe + ") 하나를 줄 번호와 함께 읽는다. 한 번에 최대 " + readLines + "줄. " +
                    "더 남았으면 결과 끝에 다음에 읽을 start_line을 알려 준다.",
                    "Reads one file (" + types.Describe + ") with line numbers. At most " + readLines + " lines at a time. " +
                    "When more is left, the end of the result tells you the start_line to read next."),
                Schema(
                    new JObject
                    {
                        ["path"] = Prop("string", CoreText.T("작업 폴더 기준 상대 경로", "A path relative to the work folder")),
                        ["start_line"] = Prop("integer", CoreText.T(
                            "읽기 시작할 줄(1부터). 기본 1", "The line to start at (from 1). Default 1")),
                        ["end_line"] = Prop("integer", CoreText.T(
                            "마지막 줄(포함). 기본 start_line + " + (readLines - 1),
                            "The last line (included). Default start_line + " + (readLines - 1))),
                    },
                    "path")),
            new ToolDefinition(
                ProposeChanges,
                CoreText.T(
                    "파일을 고치는 변경안을 사용자에게 보인다. 파일은 바로 바뀌지 않고, 사용자가 비교 화면을 보고 파일마다 적용하거나 거절한다. " +
                    "편집은 찾아 바꾸기다: find는 파일에 정확히 한 번 있는 글(read_file 결과에서 줄 번호 접두사를 뺀 그대로, 공백 포함), " +
                    "replace는 그 자리에 넣을 글. 앞의 편집을 적용한 뒤의 글에서 다음 편집을 찾는다. " +
                    "find는 바꿀 곳을 하나로 정할 만큼만 짧게. 한 파일은 한 항목에 모은다. " +
                    "새 파일은 new_files에 경로와 전체 내용으로 넣는다(없는 폴더는 만든다. 이미 있는 파일은 안 된다). " +
                    "files와 new_files를 합쳐 최대 " + MaxProposalFiles + "개, 파일마다 편집 최대 " + MaxEditsPerFile + "개. 파일 지우기는 못 한다.",
                    "Shows the user a proposal that changes files. Nothing changes right away: the user reviews a diff and applies or " +
                    "rejects each file. An edit is a find and replace: find is text that appears exactly once in the file (copied from " +
                    "the read_file result without the line-number prefix, whitespace included), replace is what goes in its place. " +
                    "Each edit is found in the text left by the edits before it. Keep find just long enough to pin down one place. " +
                    "Put all edits for one file in one entry. New files go in new_files with their path and whole content " +
                    "(missing folders are created; an existing file is not allowed). " +
                    "At most " + MaxProposalFiles + " files in files and new_files together, and at most " + MaxEditsPerFile + " edits per file. " +
                    "Deleting files is not possible."),
                Schema(
                    new JObject
                    {
                        ["summary"] = Prop("string", CoreText.T(
                            "무엇을 왜 바꾸는지 한두 문장. 사용자에게 보인다",
                            "One or two sentences on what changes and why. The user sees this")),
                        ["files"] = new JObject
                        {
                            ["type"] = "array",
                            ["description"] = CoreText.T("고칠 파일들", "The files to change"),
                            ["items"] = Schema(
                                new JObject
                                {
                                    ["path"] = Prop("string", CoreText.T("작업 폴더 기준 상대 경로", "A path relative to the work folder")),
                                    ["edits"] = new JObject
                                    {
                                        ["type"] = "array",
                                        ["description"] = CoreText.T("차례로 적용할 찾아 바꾸기", "Find and replace edits, applied in order"),
                                        ["items"] = Schema(
                                            new JObject
                                            {
                                                ["find"] = Prop("string", CoreText.T(
                                                    "파일에 정확히 한 번 있는 글", "Text that appears exactly once in the file")),
                                                ["replace"] = Prop("string", CoreText.T(
                                                    "그 자리에 넣을 글. 지우려면 빈 글", "What goes in its place. Empty text deletes it")),
                                            },
                                            "find", "replace"),
                                    },
                                },
                                "path", "edits"),
                        },
                        ["new_files"] = new JObject
                        {
                            ["type"] = "array",
                            ["description"] = CoreText.T("새로 만들 파일들. 없으면 빈 배열", "The files to create. An empty array when there are none"),
                            ["items"] = Schema(
                                new JObject
                                {
                                    ["path"] = Prop("string", CoreText.T(
                                        "작업 폴더 기준 상대 경로. 읽을 수 있는 확장자여야 한다",
                                        "A path relative to the work folder. Its extension must be one that can be read")),
                                    ["content"] = Prop("string", CoreText.T("파일의 전체 내용", "The whole content of the file")),
                                },
                                "path", "content"),
                        },
                    },
                    "summary", "files", "new_files")),
        };

        /// <summary>도구를 돌린다. 모르는 도구, 잘못된 입력, 폴더 밖 경로는 오류 결과다.</summary>
        public ToolOutcome Run(string name, JObject input, CancellationToken cancellation)
        {
            if (input == null) return Error(name, CoreText.T(
                "도구 입력을 읽지 못했습니다. 입력을 JSON 객체로 다시 보내 주세요.",
                "The tool input could not be read. Send the input again as a JSON object."));

            try
            {
                switch (name)
                {
                    case ListFiles: return RunList(input, cancellation);
                    case SearchText: return RunSearch(input, cancellation);
                    case ReadFile: return RunRead(input);
                    case ProposeChanges: return RunPropose(input, cancellation);
                    default: return Error(name, CoreText.T(
                        "모르는 도구입니다: " + name + ". list_files, search_text, read_file, propose_changes 중에서 쓰세요.",
                        "Unknown tool: " + name + ". Use one of list_files, search_text, read_file, propose_changes."));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Error(name, CoreText.T(
                    "파일을 읽지 못했습니다(" + ex.GetType().Name + "). 다른 파일로 해 보세요.",
                    "The file could not be read (" + ex.GetType().Name + "). Try another file."));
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
            text.Append(FileCount(files.Count));
            if (files.Count > MaxListed)
            {
                text.Append(CoreText.T(
                    " (앞의 " + MaxListed + "개만 보인다. path나 pattern으로 좁혀라)",
                    " (only the first " + MaxListed + " are shown; narrow it down with path or pattern)"));
            }
            if (truncated) text.Append(CoreText.T(" (폴더가 커서 다 세지 못했다)", " (the folder is large, so not all were counted)"));
            text.Append('\n');
            foreach (FoundFile file in files.Take(MaxListed))
            {
                text.Append(file.Relative).Append("  (").Append(Size(file.Size)).Append(", ")
                    .Append(file.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(")\n");
            }

            return new ToolOutcome(text.ToString(), false, FileCount(files.Count));
        }

        // ── search_text ──────────────────────────────────────────────────────

        private ToolOutcome RunSearch(JObject input, CancellationToken cancellation)
        {
            string query = (string)input["query"];
            if (string.IsNullOrEmpty(query))
            {
                return Error(SearchText, CoreText.T("query가 비어 있습니다. 찾을 글자를 넣어 주세요.", "query is empty. Put in the text to find."));
            }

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
                return Error(SearchText, CoreText.T(
                    "정규식이 올바르지 않습니다: ", "The regular expression is not valid: ") + ex.Message);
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
            header.Append(CoreText.T(
                matches + "건, 파일 " + matchedFiles.Count + "개",
                matches + " hit(s) in " + matchedFiles.Count + " file(s)"));
            if (more)
            {
                header.Append(CoreText.T(
                    " (" + MaxMatches + "건에서 멈췄다. 더 좁은 query나 path를 써라)",
                    " (stopped at " + MaxMatches + " hits; use a narrower query or path)"));
            }
            if (truncated)
            {
                header.Append(CoreText.T(
                    " (시간이나 파일 수 상한으로 일부만 찾았다. path로 좁혀라)",
                    " (only part was searched because of the time or file count limit; narrow it down with path)"));
            }
            if (skippedLarge > 0)
            {
                header.Append(CoreText.T(
                    " (2MB가 넘는 파일 " + skippedLarge + "개는 건너뛰었다)",
                    " (skipped " + skippedLarge + " file(s) larger than 2MB)"));
            }
            if (slow)
            {
                header.Append(CoreText.T(
                    " (정규식이 너무 오래 걸려 일부 파일을 건너뛰었다)",
                    " (the regular expression took too long, so some files were skipped)"));
            }
            header.Append('\n');

            string hits = CoreText.T(matches + "건", matches + " hit(s)");
            string summary = "\"" + Shorten(query, 30) + "\" → " + hits + (more ? "+" : "") +
                             (matchedFiles.Count > 0 ? " (" + FileCount(matchedFiles.Count) + ")" : "");
            return new ToolOutcome(header.ToString() + text, false, summary, references);
        }

        // ── read_file ────────────────────────────────────────────────────────

        private ToolOutcome RunRead(JObject input)
        {
            string full;
            string problem;
            if (!TryDocument((string)input["path"], out full, out problem, quiet: false)) return Error(ReadFile, problem);

            var info = new FileInfo(full);
            if (info.Length > MaxReadFileBytes)
            {
                return Error(ReadFile, CoreText.T(
                    "파일이 너무 큽니다(10MB 초과). search_text로 필요한 줄을 찾아 주세요.",
                    "The file is too large (over 10MB). Find the lines you need with search_text."));
            }

            string relative = _workspace.ToRelative(full);
            string[] lines = SplitLines(TextFiles.Read(full));
            int total = lines.Length;

            int start = Math.Max(1, (int?)input["start_line"] ?? 1);
            if (start > total && total > 0)
            {
                return Error(ReadFile, CoreText.T(
                    relative + "는 " + total + "줄입니다. start_line을 " + total + " 이하로 주세요.",
                    relative + " has " + total + " lines. Give a start_line of " + total + " or less."));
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
            result.Append(relative).Append(CoreText.T(
                " (전체 " + total + "줄) " + start + "~" + last + "줄\n",
                " (" + total + " lines in all) lines " + start + "-" + last + "\n"));
            result.Append(body);
            if (last < total)
            {
                result.Append(CoreText.T(
                    "(더 있다. 다음은 start_line=" + (last + 1) + ")\n",
                    "(There is more. Next: start_line=" + (last + 1) + ")\n"));
            }

            return new ToolOutcome(
                result.ToString(), false, relative + CoreText.T(" (" + start + "~" + last + "줄)", " (lines " + start + "-" + last + ")"),
                new[] { new ToolReference(relative, start) });
        }

        // ── propose_changes ─────────────────────────────────────────────────

        /// <summary>
        /// 변경안을 검사하고 만든다. 파일은 쓰지 않는다. 하나라도 못 하면 변경안 전체가 오류다(일부만 보이지 않는다).
        /// 원본 해시는 여기서 읽은 파일로 정한다. 적용할 때 파일이 그새 바뀌었으면 적용하지 않는다.
        /// </summary>
        private ToolOutcome RunPropose(JObject input, CancellationToken cancellation)
        {
            string summary = ((string)input["summary"] ?? "").Trim();
            var files = input["files"] as JArray ?? new JArray();
            var newFiles = input["new_files"] as JArray ?? new JArray();
            if (files.Count + newFiles.Count == 0)
            {
                return Error(ProposeChanges, CoreText.T(
                    "files와 new_files가 비어 있습니다. 고칠 파일이나 만들 파일을 넣으세요.",
                    "files and new_files are both empty. Put in the files to change or create."));
            }
            if (files.Count + newFiles.Count > MaxProposalFiles)
            {
                return Error(ProposeChanges, CoreText.T(
                    "파일이 " + (files.Count + newFiles.Count) + "개입니다. 한 변경안에 " + MaxProposalFiles + "개까지입니다. 나눠서 제안하세요.",
                    "That is " + (files.Count + newFiles.Count) + " files. One proposal holds at most " + MaxProposalFiles +
                    ". Propose them in several steps."));
            }

            var problems = new List<string>();
            var changes = new List<FileChange>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JObject file in files.OfType<JObject>())
            {
                cancellation.ThrowIfCancellationRequested();
                string path = ((string)file["path"] ?? "").Trim();
                string full;
                string problem;
                if (!TryDocument(path, out full, out problem, quiet: false))
                {
                    problems.Add(problem);
                    continue;
                }
                string relative = _workspace.ToRelative(full);
                if (!seen.Add(relative))
                {
                    problems.Add(relative + CoreText.T(
                        ": 같은 파일이 두 번 나온다. 편집을 한 항목에 모아라.",
                        ": the same file appears twice. Put all its edits in one entry."));
                    continue;
                }

                var edits = (file["edits"] as JArray ?? new JArray()).OfType<JObject>()
                    .Select(edit => new TextEdit((string)edit["find"], (string)edit["replace"]))
                    .ToList();
                if (edits.Count == 0)
                {
                    problems.Add(relative + CoreText.T(": edits가 비어 있다.", ": edits is empty."));
                    continue;
                }
                if (edits.Count > MaxEditsPerFile)
                {
                    problems.Add(relative + CoreText.T(
                        ": 편집이 " + edits.Count + "개다. 파일마다 " + MaxEditsPerFile + "개까지다.",
                        ": that is " + edits.Count + " edits. One file holds at most " + MaxEditsPerFile + "."));
                    continue;
                }
                if (new FileInfo(full).Length > MaxReadFileBytes)
                {
                    problems.Add(relative + CoreText.T(": 파일이 너무 크다(10MB 초과).", ": the file is too large (over 10MB)."));
                    continue;
                }

                byte[] bytes = File.ReadAllBytes(full);
                DecodedText decoded = TextFiles.DecodeDetailed(bytes);
                string after;
                if (!TextEditor.TryApply(decoded, edits, out after, out problem))
                {
                    problems.Add(relative + " " + problem);
                    continue;
                }
                if (TextFiles.Encode(after, decoded.Encoding) == null)
                {
                    problems.Add(relative + CoreText.T(
                        ": 이 파일은 ANSI(시스템 코드 페이지)로 저장되어 있어 바꿀 글의 일부 글자(이모지 등)를 쓸 수 없다. 그 글자를 빼라.",
                        ": this file is stored as ANSI (the system code page), so some characters in the replacement (emoji and the like) " +
                        "cannot be written. Leave those characters out."));
                    continue;
                }

                LineDiff.Result diff = LineDiff.Unified(relative, decoded.Text, after);
                changes.Add(new FileChange(relative, TextFiles.Hash(bytes), edits, diff.Added, diff.Removed, diff.Text));
            }

            foreach (JObject file in newFiles.OfType<JObject>())
            {
                cancellation.ThrowIfCancellationRequested();
                string path = ((string)file["path"] ?? "").Trim();
                string full;
                string problem;
                if (!TryNewFile(path, out full, out problem))
                {
                    problems.Add(problem);
                    continue;
                }
                string relative = _workspace.ToRelative(full);
                if (!seen.Add(relative))
                {
                    problems.Add(relative + CoreText.T(": 같은 파일이 두 번 나온다.", ": the same file appears twice."));
                    continue;
                }
                string body = NewFileText((string)file["content"]);
                if (body.Length > MaxNewFileChars)
                {
                    problems.Add(relative + CoreText.T(
                        ": 내용이 너무 길다(" + MaxNewFileChars.ToString("N0") + "자까지).",
                        ": the content is too long (at most " + MaxNewFileChars.ToString("N0") + " characters)."));
                    continue;
                }

                LineDiff.Result diff = LineDiff.Unified(relative, "", body);
                string text = "--- /dev/null" + diff.Text.Substring(diff.Text.IndexOf('\n'));
                changes.Add(FileChange.ForNewFile(relative, body, diff.Added, text));
            }

            if (problems.Count > 0)
            {
                return Error(ProposeChanges, CoreText.T(
                    "변경안을 만들지 못했다. 사용자에게는 아무것도 보이지 않았다. 아래를 고쳐 전체를 다시 제안하라.\n- ",
                    "The proposal could not be made. The user saw nothing. Fix the following and propose the whole thing again.\n- ") +
                    string.Join("\n- ", problems));
            }

            var proposal = new ChangeProposal(ChangeProposal.NewId(), summary, changes);
            int added = changes.Sum(change => change.Added);
            int removed = changes.Sum(change => change.Removed);
            string content = CoreText.T(
                "변경안 " + proposal.Id + "를 사용자에게 보였다: 파일 " + changes.Count + "개 (+" + added + " -" + removed + "줄). " +
                "아직 적용되지 않았다. 사용자가 비교 화면을 보고 파일마다 적용하거나 거절한다. " +
                "결과는 사용자의 다음 메시지 앞에 <changes> 태그로 알려 준다. " +
                "같은 변경을 다시 제안하지 말고, 무엇을 바꾸는지 짧게 설명한 뒤 답을 마쳐라. 적용되었다고 말하지 마라.",
                "Proposal " + proposal.Id + " was shown to the user: " + changes.Count + " file(s) (+" + added + " -" + removed + " lines). " +
                "Nothing has been applied yet. The user reviews a diff and applies or rejects each file. " +
                "The outcome comes back in a <changes> block before the user's next message. " +
                "Do not propose the same change again: say briefly what it changes and end your answer. Do not say it was applied.");
            return new ToolOutcome(
                content, false,
                CoreText.T("변경안: 파일 " + changes.Count + "개", "Proposal: " + changes.Count + " file(s)") +
                " (+" + added + " −" + removed + ")",
                changes.Select(change => new ToolReference(change.Path, 0)).Take(MaxReferences).ToArray(),
                proposal);
        }

        /// <summary>
        /// 사용자가 승인한 파일 하나를 쓴다. 원본은 backups에 남기고, 인코딩(BOM 포함)과 줄바꿈은 그대로 둔다.
        /// 제안한 뒤에 파일이 바뀌었으면 쓰지 않는다. 에디터에 열린 파일인지는 부르는 쪽이 먼저 본다.
        /// 성공하면 change.State = Applied, 실패하면 Failed와 까닭. full은 쓴 파일의 절대 경로(성공했을 때).
        /// </summary>
        public bool ApplyChange(string proposalId, int fileIndex, FileChange change, BackupStore backups, out string full)
        {
            full = null;
            string problem;
            // 원본을 남기지 못하면 쓰지 않는다. Design Ref: workspace-chat §15.7
            if (backups == null)
            {
                return Fail(change, CoreText.T(
                    "백업 폴더를 쓸 수 없어 적용하지 않았습니다.",
                    "Not applied: the backup folder cannot be used."), out full);
            }
            if (change.Created) return CreateFile(change, out full);
            if (!TryDocument(change.Path, out full, out problem, quiet: false))
            {
                return Fail(change, CoreText.T(
                    "파일을 찾지 못했습니다. 옮겼거나 지웠을 수 있습니다.",
                    "The file was not found. It may have been moved or deleted."), out full);
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(full);
                if (!string.Equals(TextFiles.Hash(bytes), change.OriginalHash, StringComparison.Ordinal))
                {
                    return Fail(change, CoreText.T(
                        "제안한 뒤에 파일이 바뀌어 적용하지 않았습니다. AI에게 다시 제안해 달라고 하세요.",
                        "Not applied: the file changed after it was proposed. Ask the AI to propose it again."), out full);
                }

                DecodedText decoded = TextFiles.DecodeDetailed(bytes);
                string after;
                if (!TextEditor.TryApply(decoded, change.Edits, out after, out problem))
                {
                    return Fail(change, CoreText.T("변경안을 적용하지 못했습니다.", "The proposal could not be applied."), out full);
                }
                byte[] output = TextFiles.Encode(after, decoded.Encoding);
                if (output == null)
                {
                    return Fail(change, CoreText.T(
                        "파일의 인코딩(ANSI)으로 쓸 수 없는 글자가 있습니다.",
                        "Some characters cannot be written in the file's encoding (ANSI)."), out full);
                }

                change.BackupFile = backups.Save(proposalId, fileIndex, change.Path, bytes);
                WriteReplacing(full, output);
                change.AppliedHash = TextFiles.Hash(output);
            }
            catch (UnauthorizedAccessException)
            {
                return Fail(change, CoreText.T(
                    "파일에 쓸 수 없습니다(읽기 전용이거나 권한이 없음).",
                    "The file cannot be written to (read-only, or no permission)."), out full);
            }
            catch (IOException ex)
            {
                return Fail(change, CoreText.T(
                    "파일에 쓰지 못했습니다(" + ex.GetType().Name + "). 다른 프로그램이 쓰고 있는지 확인하세요.",
                    "Writing to the file failed (" + ex.GetType().Name + "). Check whether another program is using it."), out full);
            }

            change.State = ChangeState.Applied;
            change.Message = CoreText.T("적용함", "Applied");
            return true;
        }

        /// <summary>새 파일을 만든다(UTF-8, BOM 없음). 그새 같은 이름의 파일이 생겼으면 만들지 않는다.</summary>
        private bool CreateFile(FileChange change, out string full)
        {
            string problem;
            if (!TryNewFile(change.Path, out full, out problem))
            {
                bool exists = File.Exists(full ?? "") || problem.Contains(ExistsMarker);
                return Fail(change, exists
                    ? CoreText.T("같은 이름의 파일이 이미 있어 만들지 않았습니다.", "Not created: a file with that name already exists.")
                    : CoreText.T("만들 수 없는 경로입니다.", "That path cannot be created."), out full);
            }

            byte[] bytes = TextFiles.Encode(change.Content, TextEncodingKind.Utf8);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                using (var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write))
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (UnauthorizedAccessException)
            {
                return Fail(change, CoreText.T(
                    "그 폴더에 파일을 만들 수 없습니다(권한이 없음).",
                    "A file cannot be created in that folder (no permission)."), out full);
            }
            catch (IOException)
            {
                return Fail(change, CoreText.T(
                    "같은 이름의 파일이 이미 있거나 만들지 못했습니다.",
                    "A file with that name already exists, or it could not be created."), out full);
            }

            change.AppliedHash = TextFiles.Hash(bytes);
            change.State = ChangeState.Applied;
            change.Message = CoreText.T("만듦", "Created");
            return true;
        }

        /// <summary>
        /// 적용한 파일 하나를 적용 전으로 되돌린다. 원본 사본을 다시 쓰고, 새로 만든 파일은 지운다.
        /// 적용한 뒤에 파일이 바뀌었으면 되돌리지 않는다(그 수정을 덮지 않는다). 에디터에 열린 파일인지는 부르는 쪽이 먼저 본다.
        /// 성공하면 Reverted, 못 하면 Applied 그대로 두고 Message에 까닭. Design Ref: workspace-chat §15.7
        /// </summary>
        public bool RevertChange(FileChange change, BackupStore backups, out string full, out string problem)
        {
            full = null;
            problem = null;
            if (change.State != ChangeState.Applied) return false;

            string resolved;
            if (!_workspace.TryResolve(change.Path, out resolved) || !File.Exists(resolved))
            {
                problem = CoreText.T(
                    "파일이 없어 되돌리지 않았습니다(옮겼거나 지웠을 수 있습니다).",
                    "Not taken back: the file is gone (it may have been moved or deleted).");
                return KeepApplied(change, problem);
            }

            try
            {
                byte[] now = File.ReadAllBytes(resolved);
                if (!string.Equals(TextFiles.Hash(now), change.AppliedHash, StringComparison.Ordinal))
                {
                    problem = CoreText.T(
                        "적용한 뒤에 파일이 바뀌어 되돌리지 않았습니다.",
                        "Not taken back: the file changed after it was applied.");
                    return KeepApplied(change, problem);
                }

                if (change.Created)
                {
                    File.Delete(resolved);
                }
                else
                {
                    byte[] original = backups?.Read(change.BackupFile);
                    if (original == null)
                    {
                        problem = CoreText.T(
                            "원본 사본이 없어 되돌리지 않았습니다(보관 기간 " + BackupStore.KeepFor.Days + "일이 지났을 수 있습니다).",
                            "Not taken back: the copy of the original is gone (it is kept for " + BackupStore.KeepFor.Days + " days).");
                        return KeepApplied(change, problem);
                    }
                    WriteReplacing(resolved, original);
                }
            }
            catch (UnauthorizedAccessException)
            {
                problem = CoreText.T(
                    "파일에 쓸 수 없어 되돌리지 않았습니다(읽기 전용이거나 권한이 없음).",
                    "Not taken back: the file cannot be written to (read-only, or no permission).");
                return KeepApplied(change, problem);
            }
            catch (IOException ex)
            {
                problem = CoreText.T(
                    "파일에 쓰지 못해 되돌리지 않았습니다(" + ex.GetType().Name + ").",
                    "Not taken back: writing to the file failed (" + ex.GetType().Name + ").");
                return KeepApplied(change, problem);
            }

            full = resolved;
            change.State = ChangeState.Reverted;
            change.Message = change.Created
                ? CoreText.T("되돌림(지움)", "Taken back (deleted)")
                : CoreText.T("되돌림", "Taken back");
            return true;
        }

        private static bool KeepApplied(FileChange change, string problem)
        {
            change.Message = CoreText.T("적용함 · ", "Applied · ") + problem;
            return false;
        }

        /// <summary>새로 만들 파일의 경로. 폴더 안, 점 폴더 아님, 읽을 확장자, 아직 없음.</summary>
        private bool TryNewFile(string path, out string full, out string problem)
        {
            full = null;
            problem = null;
            string trimmed = (path ?? "").Trim();
            string resolved;
            if (trimmed.Length == 0 || !_workspace.TryResolve(trimmed, out resolved) || IsExcluded(resolved) ||
                string.Equals(resolved, _workspace.Root, StringComparison.OrdinalIgnoreCase))
            {
                problem = CoreText.T(
                    "작업 폴더 밖이거나 만들 수 없는 경로다: " + trimmed + ". 작업 폴더 기준 상대 경로를 쓰라.",
                    "That path is outside the work folder, or cannot be created: " + trimmed +
                    ". Use a path relative to the work folder.");
                return false;
            }
            full = resolved;
            if (!_types.Includes(resolved))
            {
                problem = trimmed + CoreText.T(
                    ": 이 확장자의 파일만 만들 수 있다(" + _types.Describe + ").",
                    ": only files with these extensions can be created (" + _types.Describe + ").");
                return false;
            }
            if (File.Exists(resolved) || Directory.Exists(resolved))
            {
                problem = trimmed + CoreText.T(
                    ": 이미 있다. 있는 파일은 files의 편집으로 고쳐라.",
                    ": it already exists. Change existing files with edits in files.");
                return false;
            }
            return true;
        }

        /// <summary>새 파일의 글. 줄바꿈을 CRLF로 맞추고 마지막 줄바꿈을 하나 둔다.</summary>
        private static string NewFileText(string content)
        {
            string text = (content ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            if (text.Length > 0 && !text.EndsWith("\n", StringComparison.Ordinal)) text += "\n";
            return text.Replace("\n", "\r\n");
        }

        private static bool Fail(FileChange change, string message, out string full)
        {
            full = null;
            change.State = ChangeState.Failed;
            change.Message = message;
            return false;
        }

        /// <summary>같은 폴더의 임시 파일에 쓴 뒤 바꿔 넣는다. 도중에 멈춰도 원본이 반쯤 쓰인 채로 남지 않는다.</summary>
        private static void WriteReplacing(string full, byte[] bytes)
        {
            string temp = Path.Combine(Path.GetDirectoryName(full), "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            File.WriteAllBytes(temp, bytes);
            try
            {
                File.Replace(temp, full, null, true);
            }
            catch (Exception ex) when (ex is IOException || ex is PlatformNotSupportedException)
            {
                // 바꿔 넣기를 못 하는 드라이브(일부 네트워크 드라이브)는 그대로 덮어쓴다.
                File.WriteAllBytes(full, bytes);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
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
                problem = OutsideWorkFolder(trimmed);
                return false;
            }
            if (!Directory.Exists(folder))
            {
                problem = CoreText.T(
                    "폴더가 없습니다: " + trimmed + ". list_files로 경로를 확인하세요.",
                    "There is no such folder: " + trimmed + ". Check the path with list_files.");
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
                if (!quiet) problem = CoreText.T(
                    "path가 비어 있습니다. list_files로 경로를 확인하세요.",
                    "path is empty. Check the path with list_files.");
                return false;
            }

            string resolved;
            if (!_workspace.TryResolve(trimmed, out resolved) || IsExcluded(resolved))
            {
                if (!quiet) problem = OutsideWorkFolder(trimmed);
                return false;
            }
            if (!File.Exists(resolved))
            {
                if (!quiet) problem = CoreText.T(
                    "파일이 없습니다: " + trimmed + ". list_files나 search_text로 경로를 확인하세요.",
                    "There is no such file: " + trimmed + ". Check the path with list_files or search_text.");
                return false;
            }
            if (!_types.Includes(resolved))
            {
                if (!quiet) problem = CoreText.T(
                    "이 확장자의 파일만 읽을 수 있습니다(" + _types.Describe + "): " + trimmed +
                    ". 다른 확장자는 사용자가 설정에서 더할 수 있습니다.",
                    "Only files with these extensions can be read (" + _types.Describe + "): " + trimmed +
                    ". The user can add more extensions in the settings.");
                return false;
            }
            if ((File.GetAttributes(resolved) & Excluded) != 0)
            {
                if (!quiet) problem = CoreText.T("숨김 파일은 읽지 않습니다: ", "Hidden files are not read: ") + trimmed;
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
            return new ToolOutcome(message, true, CoreText.T("실패: ", "failed: ") + Shorten(message, 60));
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

}
