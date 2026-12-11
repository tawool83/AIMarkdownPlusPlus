using System;
using System.Runtime.InteropServices;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using Kbg.NppPluginNET.PluginInfrastructure;

namespace AIMarkdownPlusPlus.Infrastructure.NppAdapters
{
    /// <summary>
    /// 플러그인 메뉴(플러그인 > AIMarkdownPlusPlus)의 항목을 숨기거나 다시 보여준다.
    /// Design Ref: workspace-chat §3.2 — AI를 끄면 AI 모듈의 명령을 메뉴에서 뺀다. 실패하면 비활성화로 대신한다.
    ///
    /// Notepad++가 메뉴를 만든 뒤(NPPN_READY 이후)에 UI 스레드에서 쓴다.
    /// </summary>
    internal static class PluginMenu
    {
        private const int NppPluginMenu = 0;          // NPPM_GETMENUHANDLE의 NPPPLUGINMENU
        private const uint MF_BYCOMMAND = 0x0000;
        private const uint MF_BYPOSITION = 0x0400;
        private const uint MF_STRING = 0x0000;
        private const uint MF_ENABLED = 0x0000;
        private const uint MF_GRAYED = 0x0001;
        private const uint InvalidId = 0xFFFFFFFF;

        /// <summary>
        /// 명령 하나를 메뉴에서 빼거나 원래 자리에 다시 넣는다.
        /// </summary>
        /// <param name="commandIndex">NppSession.AddCommand가 돌려준 순번.</param>
        /// <param name="firstCommandIndex">이 플러그인 메뉴의 첫 항목의 순번. 하위 메뉴를 찾는 데 쓴다.</param>
        public static void SetCommandVisible(int commandIndex, int firstCommandIndex, bool visible)
        {
            int commandId = NppSession.CommandId(commandIndex);
            string name = NppSession.Commands.Items[commandIndex]._itemName;

            IntPtr pluginsMenu = Win32.SendMessage(
                NppSession.Handle, (uint)NppMsg.NPPM_GETMENUHANDLE, NppPluginMenu, 0);
            IntPtr menu = FindSubMenu(pluginsMenu, (uint)NppSession.CommandId(firstCommandIndex));
            if (menu == IntPtr.Zero)
            {
                // 하위 메뉴를 찾지 못했다. 빼고 넣는 대신 회색으로 만든다.
                Logger.Warn("Plugin submenu not found, disabling the menu item instead");
                EnableMenuItem(pluginsMenu, (uint)commandId, MF_BYCOMMAND | (visible ? MF_ENABLED : MF_GRAYED));
                return;
            }

            bool present = PositionOf(menu, (uint)commandId) >= 0;
            if (visible == present) return;

            if (!visible)
            {
                bool removed = RemoveMenu(menu, (uint)commandId, MF_BYCOMMAND);
                Logger.Info("Menu command " + commandIndex + " hidden: " + removed);
                return;
            }

            // 등록 순서에서 이 명령보다 앞에 있으면서 지금 메뉴에 있는 마지막 항목의 바로 뒤에 넣는다.
            int position = 0;
            for (int index = commandIndex - 1; index >= firstCommandIndex; index--)
            {
                FuncItem item = NppSession.Commands.Items[index];
                if (item._pFunc == null) continue;   // 구분선은 ID가 없다

                int found = PositionOf(menu, (uint)item._cmdID);
                if (found >= 0)
                {
                    position = found + 1;
                    break;
                }
            }

            bool inserted = InsertMenu(
                menu, (uint)position, MF_BYPOSITION | MF_STRING, new UIntPtr((uint)commandId), name);
            if (inserted)
            {
                Logger.Info("Menu command " + commandIndex + " shown at position " + position);
            }
            else
            {
                Logger.Warn("Could not put menu command " + commandIndex + " back");
            }
        }

        /// <summary>firstCommandId를 첫 항목으로 가진 하위 메뉴를 찾는다.</summary>
        private static IntPtr FindSubMenu(IntPtr parent, uint firstCommandId)
        {
            if (parent == IntPtr.Zero) return IntPtr.Zero;

            int count = GetMenuItemCount(parent);
            for (int i = 0; i < count; i++)
            {
                IntPtr sub = GetSubMenu(parent, i);
                if (sub != IntPtr.Zero && GetMenuItemID(sub, 0) == firstCommandId) return sub;
            }
            return IntPtr.Zero;
        }

        private static int PositionOf(IntPtr menu, uint commandId)
        {
            int count = GetMenuItemCount(menu);
            for (int i = 0; i < count; i++)
            {
                uint id = GetMenuItemID(menu, i);
                if (id != InvalidId && id == commandId) return i;
            }
            return -1;
        }

        [DllImport("user32")]
        private static extern int GetMenuItemCount(IntPtr hMenu);

        [DllImport("user32")]
        private static extern IntPtr GetSubMenu(IntPtr hMenu, int position);

        [DllImport("user32")]
        private static extern uint GetMenuItemID(IntPtr hMenu, int position);

        [DllImport("user32")]
        private static extern bool RemoveMenu(IntPtr hMenu, uint position, uint flags);

        [DllImport("user32", CharSet = CharSet.Unicode)]
        private static extern bool InsertMenu(IntPtr hMenu, uint position, uint flags, UIntPtr newItemId, string text);

        [DllImport("user32")]
        private static extern bool EnableMenuItem(IntPtr hMenu, uint item, uint flags);
    }
}
