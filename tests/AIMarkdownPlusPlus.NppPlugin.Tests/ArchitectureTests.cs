using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AIMarkdownPlusPlus.Core;
using Xunit;

namespace AIMarkdownPlusPlus.Tests
{
    /// <summary>
    /// 폴더 사이의 의존 규칙을 검사한다.
    /// Design Ref: §2.3 — 한 어셈블리 안의 폴더 경계는 컴파일러가 막아주지 않으므로 테스트로 막는다.
    /// </summary>
    public class ArchitectureTests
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

        private static IEnumerable<(string File, string Namespace)> UsingsIn(string folder)
        {
            string root = Path.Combine(PluginSourceRoot(), folder);
            if (!Directory.Exists(root)) yield break;

            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                foreach (Match match in UsingLine.Matches(File.ReadAllText(file)))
                {
                    yield return (file, match.Groups["ns"].Value);
                }
            }
        }

        private static void AssertNoUsing(string folder, params string[] forbiddenPrefixes)
        {
            var violations = UsingsIn(folder)
                .Where(u => forbiddenPrefixes.Any(p => u.Namespace == p || u.Namespace.StartsWith(p + ".")))
                .Select(u => Path.GetFileName(u.File) + " -> " + u.Namespace)
                .ToList();

            Assert.True(violations.Count == 0,
                folder + " 폴더가 금지된 네임스페이스를 참조합니다: " + string.Join(", ", violations));
        }

        [Fact]
        public void Viewer_does_not_reference_Chat_Core_or_Npp_interop()
        {
            AssertNoUsing("Viewer",
                "AIMarkdownPlusPlus.Chat",
                "AIMarkdownPlusPlus.Core",
                "Kbg.NppPluginNET",
                "NppDemo",
                // §2.3: Infrastructure는 추상화(Abstractions, Modules, Settings, Hosting)만 쓴다.
                "AIMarkdownPlusPlus.Infrastructure.NppAdapters",
                "AIMarkdownPlusPlus.Infrastructure.Web",
                "AIMarkdownPlusPlus.Infrastructure.Docking",
                "AIMarkdownPlusPlus.Infrastructure.Npp");
        }

        [Fact]
        public void Chat_does_not_reference_Viewer_or_Npp_interop()
        {
            AssertNoUsing("Chat",
                "AIMarkdownPlusPlus.Viewer",
                "Kbg.NppPluginNET",
                "NppDemo",
                "AIMarkdownPlusPlus.Infrastructure.NppAdapters",
                "AIMarkdownPlusPlus.Infrastructure.Web",
                "AIMarkdownPlusPlus.Infrastructure.Docking",
                "AIMarkdownPlusPlus.Infrastructure.Npp");
        }

        [Fact]
        public void Chat_leaves_path_checks_to_WorkspacePath()
        {
            // 작업 폴더 안인지 판단하는 곳은 Core의 WorkspacePath 하나다. Design Ref: workspace-chat §7
            // Chat이 경로를 직접 정규화하거나 접두어를 비교하기 시작하면 규칙이 둘로 갈라진다.
            string root = Path.Combine(PluginSourceRoot(), "Chat");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string source = File.ReadAllText(file);
                Assert.False(source.Contains("Path.GetFullPath"), Path.GetFileName(file) + "가 Path.GetFullPath를 직접 부릅니다.");
                Assert.False(source.Contains("using System.IO;"), Path.GetFileName(file) + "가 System.IO를 직접 씁니다.");
            }
        }

        [Fact]
        public void Infrastructure_does_not_reference_feature_modules_or_Core()
        {
            AssertNoUsing("Infrastructure",
                "AIMarkdownPlusPlus.Viewer",
                "AIMarkdownPlusPlus.Chat",
                "AIMarkdownPlusPlus.Core");
        }

        [Fact]
        public void Core_does_not_reference_UI_or_host_assemblies()
        {
            Assembly core = typeof(CoreInfo).Assembly;
            string[] forbidden = { "System.Windows.Forms", "Microsoft.Web.WebView2", "PresentationFramework", "Newtonsoft.Json", "AIMarkdownPlusPlus" };

            var violations = core.GetReferencedAssemblies()
                .Select(a => a.Name)
                .Where(name => forbidden.Any(f => name == f || name.StartsWith(f + ".")))
                .ToList();

            Assert.True(violations.Count == 0,
                "Core가 금지된 어셈블리를 참조합니다: " + string.Join(", ", violations));
        }

        [Fact]
        public void Web_assets_use_the_host_names_from_PluginInfo()
        {
            // Design Ref: §2.5 — 가상 호스트 이름은 PluginInfo가 기준이다.
            // CSP(index.html)와 viewer.js에는 값을 넘겨줄 수 없어 사본이 있다. 어긋나면 여기서 잡는다.
            string assets = Path.Combine(PluginSourceRoot(), "assets");
            string index = File.ReadAllText(Path.Combine(assets, "index.html"));
            string viewer = File.ReadAllText(Path.Combine(assets, "js", "viewer.js"));

            Assert.Contains("https://" + AIMarkdownPlusPlus.Infrastructure.Hosting.PluginInfo.AppHost, index);
            Assert.Contains("https://" + AIMarkdownPlusPlus.Infrastructure.Hosting.PluginInfo.DocHost, index);
            Assert.Contains("'https://" + AIMarkdownPlusPlus.Infrastructure.Hosting.PluginInfo.DocHost + "'", viewer);
        }

        [Fact]
        public void Plugin_assembly_name_matches_PluginInfo()
        {
            // Notepad++는 DLL 이름과 설치 폴더 이름이 같아야 플러그인을 로드한다.
            Assembly plugin = typeof(AIMarkdownPlusPlus.Infrastructure.Hosting.PluginInfo).Assembly;
            Assert.Equal(AIMarkdownPlusPlus.Infrastructure.Hosting.PluginInfo.Name, plugin.GetName().Name);
            Assert.Equal(AIMarkdownPlusPlus.Infrastructure.Hosting.PluginInfo.ModuleFileName, plugin.GetName().Name + ".dll");
        }
    }
}
