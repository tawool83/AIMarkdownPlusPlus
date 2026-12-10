using System.IO;

namespace AIMarkdownPlusPlus.Infrastructure.Hosting
{
    /// <summary>
    /// 플러그인 이름과 거기서 나오는 값을 한 곳에서 관리한다.
    /// Design Ref: §2.5 — DLL 이름, 메뉴 이름, 설정 폴더, 가상 호스트 이름이 모두 여기서 나온다.
    /// Plan FR-01: 원본 MarkdownViewer++와 동시에 설치해도 충돌하지 않는다.
    /// </summary>
    internal static class PluginInfo
    {
        /// <summary>플러그인 이름. csproj의 AssemblyName, 설치 폴더 이름과 같아야 한다.</summary>
        public const string Name = "AIMarkdownPlusPlus";

        /// <summary>Notepad++가 도킹 패널의 소유 플러그인을 식별하는 데 쓰는 DLL 파일 이름.</summary>
        public const string ModuleFileName = Name + ".dll";

        /// <summary>번들 자산(assets/)을 제공하는 가상 호스트.</summary>
        public const string AppHost = "app.aimdpp.example";

        /// <summary>현재 문서 폴더의 이미지를 제공하는 가상 호스트.</summary>
        public const string DocHost = "doc.aimdpp.example";

        public const string LogFileName = "plugin.log";

        /// <summary>플러그인 DLL이 놓인 폴더. 의존 DLL과 assets/가 여기에 함께 있다.</summary>
        public static string PluginDirectory { get; } =
            Path.GetDirectoryName(typeof(PluginInfo).Assembly.Location);

        public static string AssetsDirectory => Path.Combine(PluginDirectory, "assets");

        public static string Version =>
            typeof(PluginInfo).Assembly.GetName().Version.ToString(3);
    }
}
