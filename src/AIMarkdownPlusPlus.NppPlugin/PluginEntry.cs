using System;
using System.Runtime.InteropServices;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.NppAdapters;
using Kbg.NppPluginNET.PluginInfrastructure;

namespace AIMarkdownPlusPlus
{
    /// <summary>
    /// Notepad++가 호출하는 네이티브 진입점.
    ///
    /// Design Ref: §2.5 — 이 클래스의 정적 메서드 여섯 개는 빌드 뒤에 네이티브 export로 바뀐다
    /// (build/DllExport.targets의 NativeExportFunctions 목록). 메서드 이름을 바꾸면 그 목록도 바꿔야 한다.
    /// Design Ref: §6.1 — 모든 진입점은 예외를 Notepad++로 넘기지 않는다.
    /// </summary>
    internal static class PluginEntry
    {
        private static IntPtr _pluginName = IntPtr.Zero;

        static PluginEntry()
        {
            // 의존 DLL을 쓰는 코드가 실행되기 전에 걸어야 한다.
            AssemblyLoader.Install();
        }

        private static bool isUnicode()
        {
            return true;
        }

        private static void setInfo(NppData notepadPlusData)
        {
            NppSession.Data = notepadPlusData;
            SafeCall.Run("setInfo", () => PluginRoot.Instance.OnSetInfo());
        }

        private static IntPtr getFuncsArray(ref int count)
        {
            count = NppSession.Commands.Items.Count;
            return NppSession.Commands.NativePointer;
        }

        private static uint messageProc(uint message, IntPtr wParam, IntPtr lParam)
        {
            return 1;
        }

        private static IntPtr getName()
        {
            if (_pluginName == IntPtr.Zero) _pluginName = Marshal.StringToHGlobalUni(PluginInfo.Name);
            return _pluginName;
        }

        private static void beNotified(IntPtr notifyCode)
        {
            SafeCall.Run("beNotified", () =>
            {
                var notification = (ScNotification)Marshal.PtrToStructure(notifyCode, typeof(ScNotification));
                uint code = notification.Header.Code;

                if (code == (uint)NppMsg.NPPN_TBMODIFICATION)
                {
                    // Notepad++가 메뉴 명령 ID를 배정했다. 등록 목록에 반영한다.
                    NppSession.Commands.RefreshItems();
                }
                else if (code == (uint)NppMsg.NPPN_SHUTDOWN)
                {
                    PluginRoot.Instance.OnShutdown();
                }
                else
                {
                    PluginRoot.Instance.OnNotification(notification);
                }
            });
        }
    }
}
