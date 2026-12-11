using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Core.Tasks;
using AIMarkdownPlusPlus.Core.Workspace;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    /// <summary>Design Ref: workspace-chat §15.3, §15.5 - 작업 폴더를 읽는 도구. 폴더 밖과 문서가 아닌 것은 읽지 않는다.</summary>
    public sealed class WorkspaceToolTests : TempFolderTests
    {
        private readonly string _root;
        private readonly WorkspaceTools _tools;

        public WorkspaceToolTests()
        {
            _root = MakeFolder("notes");
            Write("db/장애-2026.md", "# 장애 기록\n\nDB 장애가 났다.\n복구했다.\n");
            Write("db/tuning.txt", "index tuning\nquery plan\n");
            Write("readme.md", "첫 줄\n장애 대응 절차는 db 폴더에\n");
            Write("image.png", "not a document");
            Write("db/schema.sql", "-- 장애 테이블\nCREATE TABLE incident (id int);\n");
            Write(".git/notes.md", "장애 숨은 폴더");
            Write("secret.md", "장애 숨김 파일");
            File.SetAttributes(Path.Combine(_root, "secret.md"), FileAttributes.Hidden);

            WorkspacePath workspace;
            string reason;
            Assert.True(WorkspacePath.TryCreate(_root, out workspace, out reason));
            _tools = new WorkspaceTools(workspace);
        }

        private void Write(string relative, string text, Encoding encoding = null)
        {
            string path = Path.Combine(_root, relative.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        }

        private ToolOutcome Run(string name, object input)
        {
            return _tools.Run(name, JObject.FromObject(input), CancellationToken.None);
        }

        [Fact]
        public void The_definitions_are_strict_schemas()
        {
            Assert.Equal(new[] { "list_files", "search_text", "read_file", "propose_changes" }, _tools.Definitions.Select(tool => tool.Name));
            Assert.All(_tools.Definitions.Take(3), tool => Assert.Contains("md, markdown, txt, sql", tool.Description));
            JObject edit = (JObject)_tools.Definitions[3].InputSchema["properties"]["files"]["items"]["properties"]["edits"]["items"];
            Assert.False((bool)edit["additionalProperties"]);   // strict는 안쪽 객체에도 필요하다
            foreach (ToolDefinition tool in _tools.Definitions)
            {
                Assert.Equal("object", (string)tool.InputSchema["type"]);
                Assert.False((bool)tool.InputSchema["additionalProperties"]);
            }
        }

        [Fact]
        public void Listing_shows_only_visible_documents()
        {
            ToolOutcome outcome = Run("list_files", new { });

            Assert.False(outcome.IsError);
            Assert.Contains("db/장애-2026.md", outcome.Content);
            Assert.Contains("db/tuning.txt", outcome.Content);
            Assert.Contains("readme.md", outcome.Content);
            Assert.Contains("db/schema.sql", outcome.Content);
            Assert.DoesNotContain("image.png", outcome.Content);
            Assert.DoesNotContain(".git", outcome.Content);
            Assert.DoesNotContain("secret.md", outcome.Content);
            Assert.Equal("파일 4개", outcome.Summary);
        }

        [Fact]
        public void Listing_can_be_narrowed_by_folder_and_pattern()
        {
            Assert.Equal("파일 3개", Run("list_files", new { path = "db" }).Summary);
            Assert.Equal("파일 1개", Run("list_files", new { pattern = "*.txt" }).Summary);
            Assert.Equal("파일 1개", Run("list_files", new { pattern = "장애" }).Summary);
        }

        [Theory]
        [InlineData("..")]
        [InlineData("..\\..")]
        [InlineData("C:\\Windows")]
        [InlineData("\\\\server\\share")]
        [InlineData(".git")]
        public void Paths_outside_the_folder_are_refused(string path)
        {
            Assert.True(Run("list_files", new { path }).IsError);
            Assert.True(Run("read_file", new { path = path + "\\x.md" }).IsError);
            Assert.True(Run("search_text", new { query = "장애", path }).IsError);
        }

        [Fact]
        public void Search_finds_lines_with_their_place_and_references()
        {
            ToolOutcome outcome = Run("search_text", new { query = "장애" });

            Assert.False(outcome.IsError);
            Assert.StartsWith("4건, 파일 3개", outcome.Content);
            Assert.Contains("db/장애-2026.md:1: # 장애 기록", outcome.Content);
            Assert.Contains("db/장애-2026.md:3: DB 장애가 났다.", outcome.Content);
            Assert.Contains("readme.md:2:", outcome.Content);
            Assert.Contains("db/schema.sql:1: -- 장애 테이블", outcome.Content);
            Assert.DoesNotContain("숨은", outcome.Content);
            Assert.DoesNotContain("숨김", outcome.Content);
            Assert.Equal(new[] { "db/schema.sql:1", "db/장애-2026.md:1", "db/장애-2026.md:3", "readme.md:2" }, outcome.References.Select(item => item.Label));
            Assert.Equal("\"장애\" → 4건 (파일 3개)", outcome.Summary);
        }

        [Fact]
        public void Search_takes_a_regex_a_case_option_and_a_single_file()
        {
            Assert.StartsWith("2건", Run("search_text", new { query = "^(index|query) ", regex = true }).Content);
            Assert.StartsWith("1건", Run("search_text", new { query = "DB", case_sensitive = true, path = "db/장애-2026.md" }).Content);
            Assert.StartsWith("0건", Run("search_text", new { query = "db", case_sensitive = true, path = "db/장애-2026.md" }).Content);

            ToolOutcome bad = Run("search_text", new { query = "(", regex = true });
            Assert.True(bad.IsError);
            Assert.Contains("정규식", bad.Content);
        }

        [Fact]
        public void Search_stops_at_the_match_limit()
        {
            Write("many.md", string.Join("\n", Enumerable.Range(1, 150).Select(i => "hit " + i)));

            ToolOutcome outcome = Run("search_text", new { query = "hit" });

            Assert.StartsWith(WorkspaceTools.MaxMatches + "건", outcome.Content);
            Assert.Contains("멈췄다", outcome.Content);
            Assert.Equal(WorkspaceTools.MaxReferences, outcome.References.Count);
        }

        [Fact]
        public void Reading_numbers_the_lines_and_says_where_to_continue()
        {
            Write("long.md", string.Join("\n", Enumerable.Range(1, 3000).Select(i => "line " + i)));

            ToolOutcome first = Run("read_file", new { path = "long.md" });
            Assert.StartsWith("long.md (전체 3000줄) 1~2000줄", first.Content);   // 기본 2000줄
            Assert.Contains("    1| line 1\n", first.Content);
            Assert.Contains("start_line=2001", first.Content);
            Assert.Equal("long.md:1", first.References.Single().Label);

            ToolOutcome middle = Run("read_file", new { path = "long.md", start_line = 2990, end_line = 9000 });
            Assert.StartsWith("long.md (전체 3000줄) 2990~3000줄", middle.Content);
            Assert.DoesNotContain("start_line=", middle.Content);

            Assert.True(Run("read_file", new { path = "long.md", start_line = 5000 }).IsError);
        }

        [Fact]
        public void The_lines_per_read_follow_the_setting_within_limits()
        {
            Write("long.md", string.Join("\n", Enumerable.Range(1, 300).Select(i => "line " + i)));
            WorkspacePath workspace;
            string reason;
            Assert.True(WorkspacePath.TryCreate(_root, out workspace, out reason));

            var tools = new WorkspaceTools(workspace, null, 100);
            Assert.StartsWith("long.md (전체 300줄) 1~100줄", tools.Run("read_file", JObject.FromObject(new { path = "long.md" }), CancellationToken.None).Content);
            Assert.Contains("최대 100줄", tools.Definitions[2].Description);

            Assert.Equal(WorkspaceTools.MinReadLines, new WorkspaceTools(workspace, null, 1).ReadLines);
            Assert.Equal(WorkspaceTools.MaxReadLinesLimit, new WorkspaceTools(workspace, null, 1000000).ReadLines);
            Assert.Equal(WorkspaceTools.DefaultReadLines, new WorkspaceTools(workspace, null, 0).ReadLines);
        }

        [Fact]
        public void Very_long_lines_stop_a_read_at_the_character_limit()
        {
            string wide = new string('x', 1000);
            Write("wide.sql", string.Join("\n", Enumerable.Range(1, 500).Select(i => wide)));

            ToolOutcome outcome = Run("read_file", new { path = "wide.sql" });

            Assert.False(outcome.IsError);
            Assert.True(outcome.Content.Length <= WorkspaceTools.MaxReadChars + 5000);
            Assert.Contains("start_line=", outcome.Content);   // 남은 줄은 이어서 읽는다
        }

        [Fact]
        public void Only_visible_documents_can_be_read()
        {
            Assert.True(Run("read_file", new { path = "image.png" }).IsError);
            Assert.True(Run("read_file", new { path = "secret.md" }).IsError);
            Assert.True(Run("read_file", new { path = "nothing.md" }).IsError);
            Assert.True(Run("read_file", new { path = "" }).IsError);
            Assert.False(Run("read_file", new { path = "db\\tuning.txt" }).IsError);
            Assert.Contains("CREATE TABLE incident", Run("read_file", new { path = "db/schema.sql" }).Content);
        }

        [Fact]
        public void The_readable_extensions_follow_the_setting()
        {
            WorkspacePath workspace;
            string reason;
            Assert.True(WorkspacePath.TryCreate(_root, out workspace, out reason));
            var tools = new WorkspaceTools(workspace, ToolFileTypes.Parse("txt, png"));

            Assert.Equal("파일 2개", tools.Run("list_files", new JObject(), CancellationToken.None).Summary);
            ToolOutcome refused = tools.Run("read_file", JObject.FromObject(new { path = "readme.md" }), CancellationToken.None);
            Assert.True(refused.IsError);
            Assert.Contains("(txt, png)", refused.Content);
            Assert.StartsWith("0건", tools.Run("search_text", JObject.FromObject(new { query = "장애" }), CancellationToken.None).Content);
            Assert.Contains("txt, png", tools.Definitions[0].Description);
        }

        [Fact]
        public void Unknown_tools_and_missing_input_are_errors_not_exceptions()
        {
            Assert.True(_tools.Run("delete_everything", new JObject(), CancellationToken.None).IsError);
            Assert.True(_tools.Run("read_file", null, CancellationToken.None).IsError);
            Assert.True(Run("search_text", new { query = "" }).IsError);
        }

        [Fact]
        public void Files_are_decoded_like_Notepad_plus_plus()
        {
            Write("bom.md", "BOM 한글", new UTF8Encoding(true));
            Write("ansi.txt", "ANSI 한글", Encoding.Default);
            Write("utf16.md", "UTF16 한글", Encoding.Unicode);

            Assert.Contains("BOM 한글", Run("read_file", new { path = "bom.md" }).Content);
            Assert.Contains("ANSI 한글", Run("read_file", new { path = "ansi.txt" }).Content);
            Assert.Contains("UTF16 한글", Run("read_file", new { path = "utf16.md" }).Content);
            // 문화권 비교는 폭 없는 문자를 무시하므로 서수로 본다.
            Assert.Equal(-1, Run("read_file", new { path = "bom.md" }).Content.IndexOf('\uFEFF'));
        }

        [Fact]
        public void A_junction_inside_the_folder_is_not_followed()
        {
            string outside = MakeFolder("outside");
            File.WriteAllText(Path.Combine(outside, "leak.md"), "장애 바깥");
            if (!TryMakeJunction(Path.Combine(_root, "link"), outside)) return;

            Assert.DoesNotContain("바깥", Run("search_text", new { query = "장애" }).Content);
            Assert.True(Run("read_file", new { path = "link/leak.md" }).IsError);
        }

        [Fact]
        public void Cancelling_stops_a_search()
        {
            var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            Assert.ThrowsAny<OperationCanceledException>(
                () => _tools.Run("search_text", JObject.FromObject(new { query = "x" }), cancellation.Token));
        }
    }

    /// <summary>Design Ref: workspace-chat §15.1 - 도구가 읽을 확장자 설정.</summary>
    public class ToolFileTypesTests
    {
        [Fact]
        public void Extensions_are_cleaned_up_in_order()
        {
            Assert.Equal(new[] { "sql", "md", "c++" }, ToolFileTypes.Parse(" .SQL, *.md; md  c++ bad/ext ..\\x a.b").Extensions);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" , ; ")]
        [InlineData("../.., \\\\server")]
        public void Nothing_usable_means_the_default(string text)
        {
            Assert.Equal(new[] { "md", "markdown", "txt", "sql" }, ToolFileTypes.Parse(text).Extensions);
        }

        [Fact]
        public void Matching_uses_only_the_last_extension()
        {
            ToolFileTypes types = ToolFileTypes.Parse("sql");
            Assert.True(types.Includes(@"C:\a\B.SQL"));
            Assert.False(types.Includes("b.sql.bak"));
            Assert.False(types.Includes("sql"));
            Assert.False(types.Includes(null));
        }

        [Fact]
        public void The_settings_default_matches_the_core_default()
        {
            Assert.Equal(ToolFileTypes.Default, AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings.DefaultToolFileExtensions);
            Assert.Equal(ToolFileTypes.Default, new AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings().ToolFileExtensions);

            var blank = new AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings { ToolFileExtensions = "  ", ToolReadLines = 0 };
            blank.Normalize();
            Assert.Equal(ToolFileTypes.Default, blank.ToolFileExtensions);
            Assert.Equal(WorkspaceTools.DefaultReadLines, blank.ToolReadLines);

            Assert.Equal(WorkspaceTools.DefaultReadLines, AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings.DefaultToolReadLines);
            Assert.Equal(WorkspaceTools.MinReadLines, AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings.MinToolReadLines);
            Assert.Equal(WorkspaceTools.MaxReadLinesLimit, AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings.MaxToolReadLines);

            var huge = new AIMarkdownPlusPlus.Infrastructure.Settings.PluginSettings { ToolReadLines = 999999 };
            huge.Normalize();
            Assert.Equal(WorkspaceTools.MaxReadLinesLimit, huge.ToolReadLines);
        }
    }

    /// <summary>Design Ref: workspace-chat §15.2 - 공급자 요청의 도구 모양.</summary>
    public class ToolRequestTests
    {
        private static IReadOnlyList<ToolDefinition> DefaultDefinitions()
        {
            WorkspacePath workspace;
            string reason;
            Assert.True(WorkspacePath.TryCreate(Path.GetTempPath(), out workspace, out reason));
            return new WorkspaceTools(workspace).Definitions;
        }

        private static ChatRequest ToolRequest()
        {
            var call = JArray.Parse(
                "[{\"type\":\"text\",\"text\":\"찾아볼게요\"},{\"type\":\"tool_use\",\"id\":\"toolu_1\",\"name\":\"search_text\",\"input\":{\"query\":\"장애\"}}]");
            return new ChatRequest
            {
                Model = "claude-opus-5-5",
                MaxTokens = 1000,
                Tools = DefaultDefinitions(),
                Turns = new[]
                {
                    new ChatTurn(ChatRole.User, "장애 메모 찾아줘"),
                    new ChatTurn(ChatRole.Assistant, "찾아볼게요", "claude", call),
                    ChatTurn.ForToolResults(new[] { new ToolResult("toolu_1", "1건", false), new ToolResult("toolu_2", "없음", true) }),
                },
            };
        }

        [Fact]
        public void Claude_gets_strict_tools_and_result_blocks_only()
        {
            JObject body = ClaudeProvider.BuildBody(ToolRequest());

            JArray tools = (JArray)body["tools"];
            Assert.Equal(4, tools.Count);
            Assert.True((bool)tools[0]["strict"]);
            Assert.NotNull(tools[0]["input_schema"]);
            Assert.Null(body["tool_choice"]);
            Assert.Null(tools[0]["eager_input_streaming"]);

            JArray messages = (JArray)body["messages"];
            Assert.Equal("tool_use", (string)messages[1]["content"][1]["type"]);   // 받은 블록 그대로
            JArray results = (JArray)messages[2]["content"];
            Assert.Equal("user", (string)messages[2]["role"]);
            Assert.All(results, block => Assert.Equal("tool_result", (string)block["type"]));
            Assert.Equal("toolu_1", (string)results[0]["tool_use_id"]);
            Assert.Equal("1건", (string)results[0]["content"]);
            Assert.Null(results[0]["is_error"]);
            Assert.True((bool)results[1]["is_error"]);
        }

        [Fact]
        public void A_request_without_tools_has_no_tools_field()
        {
            ChatRequest request = ToolRequest();
            request.Tools = null;

            Assert.Null(ClaudeProvider.BuildBody(request)["tools"]);
        }

        [Fact]
        public void The_OpenAI_compatible_body_leaves_tool_turns_out_without_tools()
        {
            ChatRequest request = ToolRequest();
            request.Tools = null;
            var turns = request.Turns.ToList();
            turns.Add(new ChatTurn(ChatRole.Assistant, "찾아볼게요\n\n1건 있습니다", "claude"));
            turns.Add(new ChatTurn(ChatRole.User, "고마워"));
            request.Turns = turns;

            JObject body = OpenAiCompatibleProvider.BuildBody(request);

            Assert.Null(body["tools"]);
            Assert.Equal(new[] { "user", "assistant", "user" }, body["messages"].Select(message => (string)message["role"]));
            Assert.Equal("찾아볼게요\n\n1건 있습니다", (string)body["messages"][1]["content"]);
        }

        [Fact]
        public void The_OpenAI_compatible_body_sends_functions_calls_and_tool_messages()
        {
            JObject body = OpenAiCompatibleProvider.BuildBody(ToolRequest());

            JArray tools = (JArray)body["tools"];
            Assert.Equal(4, tools.Count);
            Assert.Equal("function", (string)tools[0]["type"]);
            Assert.Equal("list_files", (string)tools[0]["function"]["name"]);
            Assert.NotNull(tools[0]["function"]["parameters"]);
            Assert.Null(tools[0]["strict"]);

            JArray messages = (JArray)body["messages"];
            Assert.Equal(new[] { "user", "assistant", "tool", "tool" }, messages.Select(message => (string)message["role"]));
            JToken call = messages[1]["tool_calls"][0];
            Assert.Equal("찾아볼게요", (string)messages[1]["content"]);
            Assert.Equal("toolu_1", (string)call["id"]);
            Assert.Equal("function", (string)call["type"]);
            Assert.Equal("search_text", (string)call["function"]["name"]);
            Assert.Equal("{\"query\":\"장애\"}", (string)call["function"]["arguments"]);   // 글로 된 JSON
            Assert.Equal("toolu_1", (string)messages[2]["tool_call_id"]);
            Assert.Equal("1건", (string)messages[2]["content"]);
            Assert.Equal("오류: 없음", (string)messages[3]["content"]);
        }

        [Fact]
        public void Claude_leaves_out_tool_turns_another_provider_made()
        {
            var raw = JArray.Parse("[{\"type\":\"tool_use\",\"id\":\"call_0\",\"name\":\"list_files\",\"input\":{}}]");
            var request = new ChatRequest
            {
                Model = "claude-opus-5-5",
                MaxTokens = 1000,
                Tools = DefaultDefinitions(),
                Turns = new[]
                {
                    new ChatTurn(ChatRole.User, "목록"),
                    new ChatTurn(ChatRole.Assistant, "", OpenAiCompatibleProvider.ProviderName, raw),
                    ChatTurn.ForToolResults(new[] { new ToolResult("call_0", "a.md", false) }),
                    new ChatTurn(ChatRole.Assistant, "a.md 하나입니다", OpenAiCompatibleProvider.ProviderName),
                    new ChatTurn(ChatRole.User, "고마워"),
                },
            };

            JArray messages = (JArray)ClaudeProvider.BuildBody(request)["messages"];

            Assert.Equal(new[] { "user", "assistant", "user" }, messages.Select(message => (string)message["role"]));
            Assert.Equal("a.md 하나입니다", (string)messages[1]["content"]);
        }
    }
}

namespace AIMarkdownPlusPlus.NppPlugin.Tests
{
    /// <summary>Design Ref: workspace-chat §15.6 - 찾아 바꾸기, 비교, 인코딩.</summary>
    public class ChangeEngineTests
    {
        private static DecodedText Text(string text) => new DecodedText(text, TextEncodingKind.Utf8);

        private static string Apply(string text, params string[] pairs)
        {
            var edits = Enumerable.Range(0, pairs.Length / 2).Select(i => new TextEdit(pairs[2 * i], pairs[2 * i + 1])).ToArray();
            string result, problem;
            Assert.True(TextEditor.TryApply(Text(text), edits, out result, out problem), problem);
            return result;
        }

        private static string Problem(string text, string find, string replace)
        {
            string result, problem;
            Assert.False(TextEditor.TryApply(Text(text), new[] { new TextEdit(find, replace) }, out result, out problem));
            return problem;
        }

        [Fact]
        public void Edits_apply_in_order_and_keep_the_file_line_ending()
        {
            Assert.Equal("# A\r\n\r\nnew 1\r\nnew 2\r\nend\r\n", Apply("# A\r\n\r\nold\r\nend\r\n", "old", "new 1\nnew 2"));
            Assert.Equal("c", Apply("a", "a", "b", "b", "c"));
            Assert.Equal("x\ny\n", Apply("x\nold\ny\n", "old\n", ""));
        }

        [Fact]
        public void A_find_must_match_exactly_once()
        {
            Assert.Contains("없다", Problem("abc", "zzz", "y"));
            Assert.Contains("2군데", Problem("a a", "a", "b"));
            Assert.Contains("비어", Problem("abc", "", "b"));
            Assert.Contains("같다", Problem("abc", "a", "a"));
        }

        [Fact]
        public void Line_endings_are_detected()
        {
            Assert.Equal("\r\n", Text("a\r\nb\r\n").LineEnding);
            Assert.Equal("\n", Text("a\nb\n").LineEnding);
            Assert.Equal("\r\n", Text("one line").LineEnding);
        }

        [Fact]
        public void The_diff_shows_changed_lines_with_context()
        {
            string before = string.Join("\n", Enumerable.Range(1, 20).Select(i => "line " + i)) + "\n";
            string after = before.Replace("line 3\n", "line three\n").Replace("line 18\n", "");

            LineDiff.Result diff = LineDiff.Unified("a.md", before, after);

            Assert.Equal(1, diff.Added);
            Assert.Equal(2, diff.Removed);
            Assert.StartsWith("--- a/a.md\n+++ b/a.md\n@@ -1,6 +1,6 @@\n line 1\n line 2\n-line 3\n+line three\n line 4\n", diff.Text);
            Assert.Contains("@@ -15,6 +15,5 @@\n line 15\n line 16\n line 17\n-line 18\n line 19\n line 20\n", diff.Text);
        }

        [Fact]
        public void The_diff_handles_empty_sides_and_no_change()
        {
            Assert.Contains("@@ -0,0 +1,2 @@\n+a\n+b\n", LineDiff.Unified("n.md", "", "a\nb\n").Text);
            Assert.Contains("@@ -1,1 +0,0 @@\n-a\n", LineDiff.Unified("n.md", "a\n", "").Text);
            Assert.Contains("줄 내용은 같다", LineDiff.Unified("n.md", "a\r\n", "a\n").Text);
        }

        [Fact]
        public void A_large_rewrite_still_produces_a_diff()
        {
            string before = string.Join("\n", Enumerable.Range(1, 3000).Select(i => "a" + i));
            string after = string.Join("\n", Enumerable.Range(1, 3000).Select(i => "b" + i));

            LineDiff.Result diff = LineDiff.Unified("big.md", before, after);

            Assert.Equal(3000, diff.Added);
            Assert.Equal(3000, diff.Removed);
        }

        [Theory]
        [InlineData(TextEncodingKind.Utf8)]
        [InlineData(TextEncodingKind.Utf8Bom)]
        [InlineData(TextEncodingKind.Utf16Le)]
        [InlineData(TextEncodingKind.Utf16Be)]
        [InlineData(TextEncodingKind.Ansi)]
        public void Encoding_round_trips(TextEncodingKind kind)
        {
            byte[] bytes = TextFiles.Encode("한글 abc\r\n", kind);
            DecodedText decoded = TextFiles.DecodeDetailed(bytes);

            Assert.Equal("한글 abc\r\n", decoded.Text);
            Assert.Equal(kind, decoded.Encoding);
        }

        [Fact]
        public void Ansi_refuses_characters_it_cannot_hold()
        {
            Assert.Null(TextFiles.Encode("emoji \U0001F600", TextEncodingKind.Ansi));
        }
    }

    /// <summary>Design Ref: workspace-chat §15.6 - 변경안을 만들고 적용한다.</summary>
    public sealed class ProposalTests : TempFolderTests
    {
        private readonly string _root;
        private readonly WorkspaceTools _tools;
        private readonly BackupStore _backups;

        public ProposalTests()
        {
            _root = MakeFolder("notes");
            File.WriteAllBytes(Path.Combine(_root, "a.md"), new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("# 제목\r\n\r\n본문 old\r\n")).ToArray());
            File.WriteAllText(Path.Combine(_root, "b.sql"), "select 1;\n", new UTF8Encoding(false));
            WorkspacePath workspace;
            string reason;
            Assert.True(WorkspacePath.TryCreate(_root, out workspace, out reason));
            _tools = new WorkspaceTools(workspace);
            _backups = new BackupStore(MakeFolder("backups"));
        }

        private ToolOutcome Propose(object files)
        {
            return _tools.Run("propose_changes", JObject.FromObject(new { summary = "제목 정리", files }), CancellationToken.None);
        }

        [Fact]
        public void A_proposal_is_checked_and_shown_but_nothing_is_written()
        {
            byte[] before = File.ReadAllBytes(Path.Combine(_root, "a.md"));

            ToolOutcome outcome = Propose(new[]
            {
                new { path = "a.md", edits = new[] { new { find = "본문 old", replace = "본문 new" } } },
                new { path = "b.sql", edits = new[] { new { find = "select 1;", replace = "select 2;" } } },
            });

            Assert.False(outcome.IsError, outcome.Content);
            Assert.Contains("아직 적용되지 않았다", outcome.Content);
            ChangeProposal proposal = outcome.Proposal;
            Assert.Equal("제목 정리", proposal.Summary);
            Assert.Equal(new[] { "a.md", "b.sql" }, proposal.Files.Select(file => file.Path));
            Assert.Equal(TextFiles.Hash(before), proposal.Files[0].OriginalHash);
            Assert.Contains("-본문 old\n+본문 new", proposal.Files[0].Diff);
            Assert.All(proposal.Files, file => Assert.Equal(ChangeState.Pending, file.State));
            Assert.Equal(before, File.ReadAllBytes(Path.Combine(_root, "a.md")));
            Assert.Contains("propose_changes", _tools.Definitions.Select(tool => tool.Name));
        }

        [Fact]
        public void A_proposal_with_any_problem_shows_nothing()
        {
            ToolOutcome outcome = Propose(new object[]
            {
                new { path = "a.md", edits = new[] { new { find = "본문 old", replace = "x" } } },
                new { path = "b.sql", edits = new[] { new { find = "없는 글", replace = "x" } } },
                new { path = "..\\out.md", edits = new[] { new { find = "a", replace = "b" } } },
                new { path = "a.md", edits = new[] { new { find = "제목", replace = "x" } } },
            });

            Assert.True(outcome.IsError);
            Assert.Null(outcome.Proposal);
            Assert.Contains("b.sql edits[0]", outcome.Content);
            Assert.Contains("작업 폴더 밖", outcome.Content);
            Assert.Contains("두 번", outcome.Content);
        }

        [Fact]
        public void Too_many_files_is_an_error()
        {
            var files = Enumerable.Range(0, WorkspaceTools.MaxProposalFiles + 1)
                .Select(i => new { path = "a.md", edits = new[] { new { find = "a", replace = "b" } } }).ToArray();
            Assert.True(Propose(files).IsError);
        }

        [Fact]
        public void Applying_keeps_the_encoding_and_line_endings_and_backs_up_the_original()
        {
            string path = Path.Combine(_root, "a.md");
            byte[] original = File.ReadAllBytes(path);
            ChangeProposal proposal = Propose(new[] { new { path = "a.md", edits = new[] { new { find = "본문 old", replace = "본문 new\n둘째 줄" } } } }).Proposal;

            string full;
            Assert.True(_tools.ApplyChange(proposal.Id, 0, proposal.Files[0], _backups, out full));

            Assert.Equal(path, full);
            byte[] written = File.ReadAllBytes(path);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, written.Take(3));
            Assert.Equal("# 제목\r\n\r\n본문 new\r\n둘째 줄\r\n", Encoding.UTF8.GetString(written, 3, written.Length - 3));
            Assert.Equal(ChangeState.Applied, proposal.Files[0].State);
            Assert.Equal(original, File.ReadAllBytes(proposal.Files[0].BackupFile));
            Assert.Empty(Directory.GetFiles(_root, "*.tmp", SearchOption.AllDirectories));
        }

        [Fact]
        public void A_file_changed_after_the_proposal_is_not_written()
        {
            string path = Path.Combine(_root, "b.sql");
            ChangeProposal proposal = Propose(new[] { new { path = "b.sql", edits = new[] { new { find = "select 1;", replace = "select 2;" } } } }).Proposal;
            File.WriteAllText(path, "select 1; -- 사용자가 고침\n");

            string full;
            Assert.False(_tools.ApplyChange(proposal.Id, 0, proposal.Files[0], _backups, out full));

            Assert.Equal(ChangeState.Failed, proposal.Files[0].State);
            Assert.Contains("바뀌어", proposal.Files[0].Message);
            Assert.Equal("select 1; -- 사용자가 고침\n", File.ReadAllText(path));
        }

        // ── 새 파일, 되돌리기, 백업 (module-13, Design Ref: workspace-chat §15.7) ──

        private ToolOutcome ProposeNew(params object[] newFiles)
        {
            return _tools.Run("propose_changes", JObject.FromObject(new { summary = "새 파일", files = new object[0], new_files = newFiles }), CancellationToken.None);
        }

        [Fact]
        public void A_new_file_is_proposed_with_its_whole_content()
        {
            ChangeProposal proposal = ProposeNew(new { path = "sub/새.md", content = "# 새 문서\n본문" }).Proposal;

            FileChange file = proposal.Files.Single();
            Assert.True(file.Created);
            Assert.Equal("sub/새.md", file.Path);
            Assert.Equal("# 새 문서\r\n본문\r\n", file.Content);
            Assert.StartsWith("--- /dev/null\n+++ b/sub/새.md\n@@ -0,0 +1,2 @@\n+# 새 문서\n+본문\n", file.Diff);
            Assert.False(Directory.Exists(Path.Combine(_root, "sub")));   // 제안만으로는 아무것도 만들지 않는다
        }

        [Theory]
        [InlineData("a.md", "이미 있다")]
        [InlineData("../밖.md", "작업 폴더 밖")]
        [InlineData(".hidden/x.md", "작업 폴더 밖")]
        [InlineData("x.exe", "확장자")]
        public void A_new_file_must_be_new_inside_and_readable(string path, string expected)
        {
            ToolOutcome outcome = ProposeNew(new { path, content = "x" });

            Assert.True(outcome.IsError);
            Assert.Contains(expected, outcome.Content);
        }

        [Fact]
        public void Creating_writes_utf8_and_reverting_deletes_it_only_if_unchanged()
        {
            ChangeProposal proposal = ProposeNew(new { path = "sub/새.md", content = "한글" }, new { path = "b.md", content = "둘" }).Proposal;
            string full, problem;

            Assert.True(_tools.ApplyChange(proposal.Id, 0, proposal.Files[0], _backups, out full));
            Assert.Equal(Encoding.UTF8.GetBytes("한글\r\n"), File.ReadAllBytes(full));   // BOM 없음
            Assert.Null(proposal.Files[0].BackupFile);

            File.WriteAllText(Path.Combine(_root, "b.md"), "그새 생김");
            Assert.False(_tools.ApplyChange(proposal.Id, 1, proposal.Files[1], _backups, out full));
            Assert.Contains("이미 있어", proposal.Files[1].Message);
            Assert.Equal("그새 생김", File.ReadAllText(Path.Combine(_root, "b.md")));

            Assert.True(_tools.RevertChange(proposal.Files[0], _backups, out full, out problem));
            Assert.False(File.Exists(full));
            Assert.Equal(ChangeState.Reverted, proposal.Files[0].State);
        }

        [Fact]
        public void Reverting_restores_the_original_bytes()
        {
            string path = Path.Combine(_root, "a.md");
            byte[] original = File.ReadAllBytes(path);
            ChangeProposal proposal = Propose(new[] { new { path = "a.md", edits = new[] { new { find = "본문 old", replace = "본문 new" } } } }).Proposal;
            string full, problem;
            Assert.True(_tools.ApplyChange(proposal.Id, 0, proposal.Files[0], _backups, out full));

            Assert.True(_tools.RevertChange(proposal.Files[0], _backups, out full, out problem));

            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Equal("되돌림", proposal.Files[0].Message);
            Assert.True(_tools.ApplyChange(proposal.Id, 0, proposal.Files[0], _backups, out full));   // 다시 적용
        }

        [Fact]
        public void Reverting_does_not_overwrite_later_edits_or_work_without_a_backup()
        {
            string path = Path.Combine(_root, "b.sql");
            ChangeProposal proposal = Propose(new[] { new { path = "b.sql", edits = new[] { new { find = "select 1;", replace = "select 2;" } } } }).Proposal;
            string full, problem;
            Assert.True(_tools.ApplyChange(proposal.Id, 0, proposal.Files[0], _backups, out full));

            File.Delete(proposal.Files[0].BackupFile);
            Assert.False(_tools.RevertChange(proposal.Files[0], _backups, out full, out problem));
            Assert.Contains("원본 사본이 없어", problem);

            File.WriteAllText(path, "select 3;\n");
            Assert.False(_tools.RevertChange(proposal.Files[0], _backups, out full, out problem));
            Assert.Contains("바뀌어", problem);
            Assert.Equal(ChangeState.Applied, proposal.Files[0].State);
            Assert.Equal("select 3;\n", File.ReadAllText(path));
        }

        [Fact]
        public void Without_a_backup_folder_nothing_is_written()
        {
            ChangeProposal proposal = Propose(new[] { new { path = "b.sql", edits = new[] { new { find = "select 1;", replace = "select 2;" } } } }).Proposal;
            string full;

            Assert.False(_tools.ApplyChange(proposal.Id, 0, proposal.Files[0], null, out full));
            Assert.Equal("select 1;\n", File.ReadAllText(Path.Combine(_root, "b.sql")));
        }

        [Fact]
        public void Old_backups_are_pruned_by_age_and_count()
        {
            string root = MakeFolder("pruned");
            DateTime now = new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);
            var store = new BackupStore(root, () => now);
            for (int i = 0; i < BackupStore.KeepCount + 3; i++)
            {
                string folder = Directory.CreateDirectory(Path.Combine(root, "P" + i.ToString("D3"))).FullName;
                Directory.SetCreationTimeUtc(folder, now.AddMinutes(-i));
            }
            Directory.SetCreationTimeUtc(Path.Combine(root, "P001"), now.AddDays(-31));

            store.Prune();

            string[] left = Directory.GetDirectories(root).Select(Path.GetFileName).ToArray();
            Assert.Equal(BackupStore.KeepCount, left.Length);
            Assert.DoesNotContain("P001", left);   // 30일이 지남
            Assert.Contains("P000", left);
            Assert.DoesNotContain("P202", left);   // 200개 밖
        }

        [Fact]
        public void A_read_only_file_is_reported_not_thrown()
        {
            string path = Path.Combine(_root, "b.sql");
            ChangeProposal proposal = Propose(new[] { new { path = "b.sql", edits = new[] { new { find = "select 1;", replace = "select 2;" } } } }).Proposal;
            File.SetAttributes(path, FileAttributes.ReadOnly);

            string full;
            Assert.False(_tools.ApplyChange(proposal.Id, 0, proposal.Files[0], _backups, out full));
            Assert.Equal(ChangeState.Failed, proposal.Files[0].State);
            Assert.Equal("select 1;\n", File.ReadAllText(path));
        }
    }
}
