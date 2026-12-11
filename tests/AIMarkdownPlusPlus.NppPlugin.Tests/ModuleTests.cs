using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AIMarkdownPlusPlus.Chat;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Web;
using AIMarkdownPlusPlus.Viewer;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AIMarkdownPlusPlus.Tests
{
    /// <summary>모듈의 선언과 메뉴 구성. Design Ref: workspace-chat §3.1, §3.2, §8.2</summary>
    public class MenuBuilderTests
    {
        private static readonly MenuCommandSpec[] RootCommands =
        {
            new MenuCommandSpec("settings", "설정...", 900),
            new MenuCommandSpec("about", "정보", 910),
        };

        private static IReadOnlyList<MenuEntry> BuildReal()
        {
            return MenuBuilder.Build(new[] { ViewerManifest.Value, ChatManifest.Value }, RootCommands);
        }

        private static string Describe(IEnumerable<MenuEntry> entries)
        {
            return string.Join(" | ", entries.Select(entry =>
                entry.IsSeparator ? "---" : (entry.Module != null ? entry.Module.Name : "root") + "." + entry.Command.Key));
        }

        [Fact]
        public void Commands_are_ordered_and_groups_are_separated()
        {
            Assert.Equal(
                "viewer.toggle | chat.toggle | chat.pickWorkspace | chat.useCurrentFolder | --- | viewer.syncScroll | --- | " +
                "viewer.exportHtml | viewer.exportPdf | viewer.copyHtml | --- | root.settings | root.about",
                Describe(BuildReal()));
        }

        [Fact]
        public void Viewer_toggle_is_command_0()
        {
            // Notepad++가 저장해 둔 도킹 배치가 이 순번을 쓴다.
            Assert.Equal(0, MenuBuilder.IndexOf(BuildReal(), "viewer", ViewerManifest.Toggle));
        }

        [Fact]
        public void Chat_toggle_is_command_1()
        {
            Assert.Equal(1, MenuBuilder.IndexOf(BuildReal(), "chat", ChatManifest.Toggle));
        }

        [Fact]
        public void Commands_of_an_ai_module_are_not_split_by_a_separator()
        {
            // 숨겨도 구분선이 겹치지 않으려면 AI 모듈의 명령이 한 묶음 안에 있어야 한다.
            foreach (ModuleManifest module in new[] { ViewerManifest.Value, ChatManifest.Value }.Where(m => m.RequiresAi))
            {
                int[] groups = module.Commands.Select(command => command.Order / 100).Distinct().ToArray();
                Assert.True(groups.Length <= 1, module.Name + "의 명령이 여러 묶음에 걸쳐 있습니다.");
            }
        }

        [Fact]
        public void Ai_module_between_other_commands_leaves_no_double_separator_when_removed()
        {
            var ai = new ModuleManifest("ai", true, null,
                new MenuCommandSpec("a", "A", 110), new MenuCommandSpec("b", "B", 120));
            var other = new ModuleManifest("other", false, null,
                new MenuCommandSpec("x", "X", 100), new MenuCommandSpec("y", "Y", 200));

            IReadOnlyList<MenuEntry> entries = MenuBuilder.Build(new[] { other, ai }, null);
            Assert.Equal("other.x | ai.a | ai.b | --- | other.y", Describe(entries));

            var withoutAi = entries.Where(entry => entry.IsSeparator || !entry.Module.RequiresAi).ToList();
            Assert.Equal("other.x | --- | other.y", Describe(withoutAi));
        }

        [Fact]
        public void Same_order_keeps_declaration_order()
        {
            var module = new ModuleManifest("m", false, null,
                new MenuCommandSpec("first", "1", 100), new MenuCommandSpec("second", "2", 100));

            Assert.Equal("m.first | m.second", Describe(MenuBuilder.Build(new[] { module }, null)));
        }

        [Fact]
        public void Duplicate_key_in_a_module_is_rejected()
        {
            var module = new ModuleManifest("m", false, null,
                new MenuCommandSpec("same", "1", 100), new MenuCommandSpec("same", "2", 110));

            Assert.Throws<InvalidOperationException>(() => MenuBuilder.Build(new[] { module }, null));
        }

        [Fact]
        public void Same_key_in_different_modules_is_allowed()
        {
            IReadOnlyList<MenuEntry> entries = BuildReal();

            Assert.NotEqual(
                MenuBuilder.IndexOf(entries, "viewer", "toggle"), MenuBuilder.IndexOf(entries, "chat", "toggle"));
            Assert.Equal(-1, MenuBuilder.IndexOf(entries, "viewer", "nope"));
        }
    }

    public class ModuleManifestTests
    {
        private static readonly Regex UsingLine =
            new Regex(@"^\s*using\s+(static\s+)?(?<ns>[A-Za-z0-9_.]+)\s*;", RegexOptions.Multiline);

        private static string PluginSourceRoot()
        {
            string directory = AppContext.BaseDirectory;
            while (directory != null && !File.Exists(Path.Combine(directory, "AIMarkdownPlusPlus.sln")))
            {
                directory = Path.GetDirectoryName(directory);
            }
            Assert.True(directory != null, "저장소 루트(AIMarkdownPlusPlus.sln)를 찾지 못했습니다.");
            return Path.Combine(directory, "src", "AIMarkdownPlusPlus.NppPlugin");
        }

        [Theory]
        [InlineData("Infrastructure/Modules/ModuleManifest.cs")]
        [InlineData("Infrastructure/Modules/MenuBuilder.cs")]
        [InlineData("Viewer/ViewerManifest.cs")]
        [InlineData("Chat/ChatManifest.cs")]
        public void Declarations_use_only_the_base_library(string relativePath)
        {
            // 의존 DLL이 빠져도 메뉴를 등록하려면 선언이 그 DLL의 형식을 건드리지 않아야 한다.
            string source = File.ReadAllText(Path.Combine(PluginSourceRoot(), relativePath));
            // UiText(화면 글의 언어)도 System만 쓰므로 괜찮다.
            string[] allowed = { "System", "AIMarkdownPlusPlus.Infrastructure.Modules", "AIMarkdownPlusPlus.Infrastructure.Localization" };

            foreach (Match match in UsingLine.Matches(source))
            {
                string ns = match.Groups["ns"].Value;
                Assert.True(allowed.Any(prefix => ns == prefix || ns.StartsWith(prefix + ".")),
                    relativePath + "가 선언에 허용되지 않은 네임스페이스를 씁니다: " + ns);
            }
        }

        [Fact]
        public void Chat_has_its_own_panel_and_page()
        {
            Assert.Equal("chat.html", ChatManifest.Value.Panel.Page);
            Assert.NotEqual(ViewerManifest.Value.Panel.Title, ChatManifest.Value.Panel.Title);
            Assert.False(ChatManifest.Value.Panel.ServesDocumentImages);
            Assert.True(ViewerManifest.Value.Panel.ServesDocumentImages);
        }

        [Fact]
        public void Panel_pages_exist_and_share_one_content_security_policy()
        {
            // Design Ref: workspace-chat §7 — 채팅 페이지도 네트워크에 나가지 않는다.
            var csp = new Regex("Content-Security-Policy\"\\s+content=\"(?<value>[^\"]+)\"");
            var policies = new List<string>();
            foreach (ModuleManifest module in new[] { ViewerManifest.Value, ChatManifest.Value })
            {
                string path = Path.Combine(PluginSourceRoot(), "assets", module.Panel.Page);
                Assert.True(File.Exists(path), "페이지가 없습니다: " + path);

                string html = File.ReadAllText(path);
                Match match = csp.Match(html);
                Assert.True(match.Success, module.Panel.Page + "에 CSP가 없습니다.");
                policies.Add(match.Groups["value"].Value);
                Assert.DoesNotContain("connect-src", match.Groups["value"].Value);
                Assert.DoesNotMatch(new Regex("<script(?![^>]*\\ssrc=)"), html);
            }
            Assert.Single(policies.Distinct());
        }

        [Fact]
        public void Viewer_page_has_no_tabs()
        {
            string assets = Path.Combine(PluginSourceRoot(), "assets");
            string index = File.ReadAllText(Path.Combine(assets, "index.html"));

            Assert.DoesNotContain("tab-bar", index);
            Assert.DoesNotContain("tab-chat", index);
            foreach (string script in Directory.GetFiles(Path.Combine(assets, "js"), "*.js"))
            {
                string source = File.ReadAllText(script);
                Assert.DoesNotContain("app.tabChanged", source);
                Assert.DoesNotContain("app.config", source);
            }
        }

        [Fact]
        public void Viewer_panel_keeps_the_title_saved_docking_layouts_use()
        {
            Assert.Equal(PluginInfo.Name, ViewerManifest.Value.Panel.Title);
            Assert.Equal("index.html", ViewerManifest.Value.Panel.Page);
        }

        [Fact]
        public void Every_panel_has_its_toggle_command()
        {
            foreach (ModuleManifest module in new[] { ViewerManifest.Value, ChatManifest.Value })
            {
                if (module.Panel == null) continue;
                Assert.Contains(module.Commands, command => command.Key == module.Panel.ToggleCommandKey);
            }
        }

        [Fact]
        public void Module_names_match_the_modules()
        {
            Assert.Equal(new ViewerModule().Name, ViewerManifest.Value.Name);
            Assert.Equal(new ChatModule().Name, ChatManifest.Value.Name);
            Assert.False(ViewerManifest.Value.RequiresAi);
            Assert.True(ChatManifest.Value.RequiresAi);
        }
    }

    public class PanelRouterTests
    {
        [Fact]
        public void Each_panel_router_handles_its_own_ready_message()
        {
            // 패널마다 라우터가 따로 있다. 한쪽의 app.ready가 다른 쪽에 영향을 주지 않는다.
            var sentA = new List<string>();
            var sentB = new List<string>();
            var a = new MessageRouter(sentA.Add);
            var b = new MessageRouter(sentB.Add);
            int readyA = 0, readyB = 0;
            a.On(MessageRouter.ReadyType, payload => readyA++);
            b.On(MessageRouter.ReadyType, payload => readyB++);

            a.Post("viewer.render", new { seq = 1 });
            b.Post("chat.workspace", new { state = "none" });
            a.Dispatch(new JObject { ["type"] = "app.ready", ["payload"] = new JObject() }.ToString());

            Assert.Equal(1, readyA);
            Assert.Equal(0, readyB);
            Assert.True(a.IsReady);
            Assert.False(b.IsReady);
            Assert.Single(sentA);
            Assert.Empty(sentB);
        }
    }
}
