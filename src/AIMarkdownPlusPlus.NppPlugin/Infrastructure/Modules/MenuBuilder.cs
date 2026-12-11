using System;
using System.Collections.Generic;
using System.Linq;

namespace AIMarkdownPlusPlus.Infrastructure.Modules
{
    /// <summary>메뉴의 한 줄. 구분선이면 Command가 null이다.</summary>
    public sealed class MenuEntry
    {
        internal MenuEntry(ModuleManifest module, MenuCommandSpec command)
        {
            Module = module;
            Command = command;
        }

        /// <summary>명령을 선언한 모듈. 공통 명령(설정, 정보)과 구분선은 null.</summary>
        public ModuleManifest Module { get; }

        public MenuCommandSpec Command { get; }

        public bool IsSeparator => Command == null;
    }

    /// <summary>
    /// 모듈의 선언을 모아 메뉴의 순서를 정한다. Design Ref: workspace-chat §3.2
    /// Notepad++를 모르는 순수 함수다. 결과의 순번이 곧 Notepad++에 등록하는 명령의 순번이다.
    /// </summary>
    public static class MenuBuilder
    {
        private const int GroupSize = 100;

        /// <param name="rootCommands">어느 모듈에도 속하지 않는 공통 명령.</param>
        public static IReadOnlyList<MenuEntry> Build(
            IEnumerable<ModuleManifest> modules, IEnumerable<MenuCommandSpec> rootCommands)
        {
            var commands = new List<MenuEntry>();
            foreach (ModuleManifest module in modules)
            {
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (MenuCommandSpec command in module.Commands)
                {
                    if (!keys.Add(command.Key))
                    {
                        throw new InvalidOperationException(
                            "모듈 '" + module.Name + "'에 같은 명령 Key가 둘 있습니다: " + command.Key);
                    }
                    commands.Add(new MenuEntry(module, command));
                }
            }
            if (rootCommands != null)
            {
                commands.AddRange(rootCommands.Select(command => new MenuEntry(null, command)));
            }

            var entries = new List<MenuEntry>();
            int? previousGroup = null;
            // OrderBy는 순서가 같은 항목의 선언 순서를 지킨다.
            foreach (MenuEntry entry in commands.OrderBy(entry => entry.Command.Order))
            {
                int group = entry.Command.Order / GroupSize;
                if (previousGroup.HasValue && previousGroup.Value != group) entries.Add(new MenuEntry(null, null));
                entries.Add(entry);
                previousGroup = group;
            }
            return entries;
        }

        /// <summary>모듈의 명령이 메뉴에서 차지하는 순번. 없으면 -1.</summary>
        public static int IndexOf(IReadOnlyList<MenuEntry> entries, string moduleName, string commandKey)
        {
            for (int index = 0; index < entries.Count; index++)
            {
                MenuEntry entry = entries[index];
                if (entry.IsSeparator) continue;
                string owner = entry.Module != null ? entry.Module.Name : null;
                if (owner == moduleName && entry.Command.Key == commandKey) return index;
            }
            return -1;
        }
    }
}
