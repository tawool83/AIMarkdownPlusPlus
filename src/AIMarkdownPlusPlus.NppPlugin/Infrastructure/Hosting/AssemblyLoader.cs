using System;
using System.IO;
using System.Reflection;

namespace AIMarkdownPlusPlus.Infrastructure.Hosting
{
    /// <summary>
    /// 플러그인 폴더에 있는 의존 DLL(Markdig, Newtonsoft.Json, WebView2 등)을 로드한다.
    ///
    /// Design Ref: §1.3, §2.5 — CLR은 notepad++.exe가 있는 폴더에서만 어셈블리를 찾는다.
    /// 플러그인은 plugins\AIMarkdownPlusPlus\ 아래에 있으므로 직접 찾아 줘야 한다.
    ///
    /// 이 클래스는 의존 패키지의 타입을 참조하면 안 된다. 참조하면 핸들러를 걸기 전에
    /// 그 어셈블리를 찾으려다 실패한다.
    /// </summary>
    internal static class AssemblyLoader
    {
        private static readonly string BaseDirectory =
            Path.GetDirectoryName(typeof(AssemblyLoader).Assembly.Location);

        private static readonly System.Collections.Generic.HashSet<string> Missing =
            new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool _installed;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                string simpleName = new AssemblyName(args.Name).Name;

                // 위성 리소스 어셈블리는 배포하지 않는다.
                if (simpleName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;

                string path = Path.Combine(BaseDirectory, simpleName + ".dll");
                if (!File.Exists(path))
                {
                    // 같은 이름을 여러 번 물어 오므로 한 번만 남긴다.
                    lock (Missing)
                    {
                        if (Missing.Add(simpleName)) Logger.Warn("Dependency not found: " + path);
                    }
                    return null;
                }

                return Assembly.LoadFrom(path);
            }
            catch (Exception ex)
            {
                Logger.Error("AssemblyResolve failed for " + args.Name, ex);
                return null;
            }
        }
    }
}
