using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using AIMarkdownPlusPlus.Chat;
using AIMarkdownPlusPlus.Core;
using AIMarkdownPlusPlus.Core.Providers;
using AIMarkdownPlusPlus.Core.Tasks;
using AIMarkdownPlusPlus.Core.Workspace;
using AIMarkdownPlusPlus.Infrastructure.Localization;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using AIMarkdownPlusPlus.Viewer;
using Xunit;

namespace AIMarkdownPlusPlus.Tests
{
    /// <summary>
    /// 화면 글의 언어. 기본은 한국어이고, 다른 테스트는 모두 한국어 글을 본다.
    /// 여기서만 영어로 바꿔 보고 끝나면 되돌린다(IDisposable). 테스트는 한 번에 하나씩 돈다(AssemblyInfo.cs).
    /// </summary>
    public class LocalizationTests : IDisposable
    {
        public LocalizationTests()
        {
            Assert.False(UiText.English, "테스트는 한국어에서 시작해야 합니다.");
        }

        public void Dispose()
        {
            UseKorean();
        }

        private static void UseEnglish()
        {
            UiText.Use(UiText.EnglishCode);
            CoreText.English = UiText.English;
        }

        private static void UseKorean()
        {
            UiText.Use(UiText.Korean);
            CoreText.English = UiText.English;
        }

        [Fact]
        public void Setting_values_choose_the_language_and_auto_follows_windows()
        {
            Assert.Equal(UiText.Korean, UiText.Resolve("ko"));
            Assert.Equal(UiText.EnglishCode, UiText.Resolve("en"));

            CultureInfo culture = CultureInfo.CurrentUICulture;
            try
            {
                Thread.CurrentThread.CurrentUICulture = new CultureInfo("ko-KR");
                Assert.Equal(UiText.Korean, UiText.Resolve(UiText.Auto));

                Thread.CurrentThread.CurrentUICulture = new CultureInfo("de-DE");
                Assert.Equal(UiText.EnglishCode, UiText.Resolve(UiText.Auto));

                // 모르는 값은 auto로 본다.
                Assert.Equal(UiText.EnglishCode, UiText.Resolve("fr"));
            }
            finally
            {
                Thread.CurrentThread.CurrentUICulture = culture;
            }
        }

        [Fact]
        public void The_menu_and_the_panels_are_english()
        {
            UseEnglish();

            Assert.Equal("en", UiText.Language);
            Assert.Equal("AI Chat", ChatManifest.Value.Panel.Title);
            Assert.Equal(
                new[] { "Open/Close Preview", "Synchronize Scrolling", "Export to HTML...", "Export to PDF...", "Copy HTML to Clipboard" },
                ViewerManifest.Value.Commands.Select(command => command.Text).ToArray());
            Assert.Equal(
                new[] { "Open/Close Chat", "Set Work Folder...", "Use Current Document's Folder as Work Folder" },
                ChatManifest.Value.Commands.Select(command => command.Text).ToArray());

            // 모듈 이름과 명령 Key는 번역하지 않는다. 메시지 type과 저장해 둔 도킹 배치가 이것을 쓴다.
            Assert.Equal("viewer", ViewerManifest.Value.Name);
            Assert.Equal("chat", ChatManifest.Value.Name);
            Assert.Equal(ViewerManifest.Toggle, ViewerManifest.Value.Commands[0].Key);
        }

        [Fact]
        public void The_settings_dialog_is_english_and_keeps_the_language_choice()
        {
            var settings = new PluginSettings();
            Assert.Equal(UiText.Auto, settings.UiLanguage);

            UseEnglish();
            using (var dialog = new SettingsDialog(settings))
            {
                Assert.Equal(UiText.Auto, dialog.LanguageValue);
                Assert.Contains("Check connection", dialog.VisibleText());
                Assert.Contains("No key stored", dialog.VisibleText());

                dialog.LanguageValue = UiText.Korean;
                dialog.ApplyTo(settings);
            }
            Assert.Equal(UiText.Korean, settings.UiLanguage);

            // 고른 값은 다시 열어도 그대로다. 적용은 Notepad++를 다시 켤 때 된다(글은 아직 영어다).
            using (var dialog = new SettingsDialog(settings))
            {
                Assert.Equal(UiText.Korean, dialog.LanguageValue);
            }
        }

        [Fact]
        public void Chat_messages_are_english()
        {
            UseEnglish();

            Assert.Contains("spending limit", ChatText.Describe(
                new ProviderException(ProviderErrorKind.RateLimit, 429) { ErrorCode = "enforced_spend_limit_reached" }));
            Assert.Contains("Too many requests", ChatText.Describe(new ProviderException(ProviderErrorKind.RateLimit, 429)));
            Assert.Contains("ollama pull", ChatText.Describe(new ProviderException(ProviderErrorKind.ModelNotFound, 404), local: true));
            Assert.Contains("Continue?", ChatText.Notice("api.anthropic.com"));
            Assert.Contains("length limit", ChatText.ContinuePrompt);

            // 시스템 프롬프트는 언어와 상관없이 영어다. 모델은 사용자가 쓰는 언어로 답한다.
            Assert.Contains("You are an assistant inside AIMarkdownPlusPlus", ChatText.SystemPrompt);
        }

        [Fact]
        public void The_tools_and_their_results_are_english()
        {
            UseEnglish();

            WorkspacePath workspace;
            string reason;
            Assert.True(WorkspacePath.TryCreate("C:\\notes", out workspace, out reason));
            var tools = new WorkspaceTools(workspace);

            ToolDefinition list = tools.Definitions.Single(tool => tool.Name == WorkspaceTools.ListFiles);
            Assert.Contains("Lists the files in the work folder", list.Description);
            Assert.DoesNotContain("작업 폴더", list.Description);

            // 도구 이름과 인자 이름은 번역하지 않는다. 모델이 이 이름으로 부른다.
            Assert.Equal(
                new[] { "list_files", "search_text", "read_file", "propose_changes" },
                tools.Definitions.Select(tool => tool.Name).ToArray());

            ToolOutcome unknown = tools.Run("no_such_tool", new Newtonsoft.Json.Linq.JObject(), CancellationToken.None);
            Assert.True(unknown.IsError);
            Assert.Contains("Unknown tool", unknown.Content);

            // Core의 다른 글도 같은 언어를 따른다.
            WorkspacePath ignored;
            Assert.False(WorkspacePath.TryCreate("", out ignored, out reason));
            Assert.Equal("The folder path is empty.", reason);
        }

        [Fact]
        public void Korean_is_the_default()
        {
            // 다른 테스트가 보는 상태다. 되돌리기(Dispose)가 듣는지 여기서 확인한다.
            Assert.Equal("ko", UiText.Language);
            Assert.False(CoreText.English);
            Assert.Equal("미리보기 열기/닫기", ViewerManifest.Value.Commands[0].Text);
        }

        // ── 웹 화면의 사전 ───────────────────────────────────────────────────

        private static readonly Regex DictionaryKey = new Regex(@"(?m)^  '(?<key>(?:[^'\\]|\\.)*)':");
        private static readonly Regex JsText = new Regex(@"'(?<text>(?:[^'\\\r\n]|\\.)*)'");
        private static readonly Regex HtmlComment = new Regex(@"<!--.*?-->", RegexOptions.Singleline);
        private static readonly Regex HtmlNodeText = new Regex(@">(?<text>[^<>]*)<");
        private static readonly Regex HtmlAttribute = new Regex(@"=""(?<text>[^""]*)""");

        private static string AssetsRoot()
        {
            string directory = AppContext.BaseDirectory;
            while (directory != null && !File.Exists(Path.Combine(directory, "AIMarkdownPlusPlus.sln")))
            {
                directory = Path.GetDirectoryName(directory);
            }
            Assert.True(directory != null, "저장소 루트(AIMarkdownPlusPlus.sln)를 찾지 못했습니다.");
            return Path.Combine(directory, "src", "AIMarkdownPlusPlus.NppPlugin", "assets");
        }

        private static bool HasKorean(string text)
        {
            return text.Any(letter => letter >= '가' && letter <= '힣');
        }

        /// <summary>주석을 뺀 줄. 사전에 없어도 되는 글이 주석에 있을 수 있다.</summary>
        private static IEnumerable<string> CodeLines(string source)
        {
            return source.Split('\n')
                .Select(line => line.Trim())
                .Where(line => !line.StartsWith("//", StringComparison.Ordinal) &&
                               !line.StartsWith("*", StringComparison.Ordinal) &&
                               !line.StartsWith("/*", StringComparison.Ordinal));
        }

        [Fact]
        public void The_web_dictionary_has_an_english_text_for_every_korean_one()
        {
            // i18n.js의 열쇠는 한국어 글 그대로다. 화면에 넣는 한국어 글이 사전에 없으면
            // 영어로 바꿔도 한국어가 그대로 보인다. 새 글을 넣고 사전을 잊는 것을 여기서 잡는다.
            string assets = AssetsRoot();
            string i18n = File.ReadAllText(Path.Combine(assets, "js", "i18n.js"));
            var keys = new HashSet<string>(DictionaryKey.Matches(i18n).Cast<Match>().Select(match => match.Groups["key"].Value));
            Assert.True(keys.Count > 50, "사전이 비었습니다: i18n.js를 읽지 못했을 수 있습니다.");

            var missing = new List<string>();
            foreach (string name in new[] { "chat.js", "viewer.js" })
            {
                string source = File.ReadAllText(Path.Combine(assets, "js", name));
                foreach (string line in CodeLines(source))
                {
                    foreach (Match match in JsText.Matches(line))
                    {
                        string text = match.Groups["text"].Value;
                        if (HasKorean(text) && !keys.Contains(text)) missing.Add(name + ": " + text);
                    }
                }
            }

            foreach (string name in new[] { "chat.html", "index.html" })
            {
                string html = HtmlComment.Replace(File.ReadAllText(Path.Combine(assets, name)), "");
                IEnumerable<string> texts = HtmlNodeText.Matches(html).Cast<Match>()
                    .Concat(HtmlAttribute.Matches(html).Cast<Match>())
                    .Select(match => match.Groups["text"].Value.Trim());
                foreach (string text in texts)
                {
                    if (HasKorean(text) && !keys.Contains(text)) missing.Add(name + ": " + text);
                }
            }

            Assert.True(missing.Count == 0, "i18n.js의 사전에 없는 글이 있습니다:\n" + string.Join("\n", missing));
        }

        [Fact]
        public void The_pages_translate_their_fixed_text()
        {
            // HTML의 고정 글은 data-i18n 특성으로 바꾼다(i18n.js의 translate). 특성이 없으면 영어에서도 한국어가 보인다.
            string assets = AssetsRoot();
            string chat = HtmlComment.Replace(File.ReadAllText(Path.Combine(assets, "chat.html")), "");

            foreach (Match tag in new Regex(@"<(?<tag>button|textarea|select|option)\b[^>]*>").Matches(chat))
            {
                string markup = tag.Value;
                int end = chat.IndexOf('<', tag.Index + markup.Length);
                string text = end > 0 ? chat.Substring(tag.Index + markup.Length, end - tag.Index - markup.Length).Trim() : "";
                bool korean = HasKorean(text) || HasKorean(markup);
                if (korean)
                {
                    Assert.Contains("data-i18n", markup);
                }
            }

            // shell.js가 app.init의 language를 i18n에 넘긴다.
            string shell = File.ReadAllText(Path.Combine(assets, "js", "shell.js"));
            Assert.Contains("useLanguage(payload.language)", shell);
            Assert.Contains("translate()", shell);
        }
    }
}
