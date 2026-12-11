using System;
using System.Diagnostics;
using System.Text;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using Kbg.NppPluginNET.PluginInfrastructure;

namespace AIMarkdownPlusPlus.Infrastructure.NppAdapters
{
    /// <summary>INppHost의 Notepad++ 구현. UI 스레드에서만 쓴다.</summary>
    internal sealed class NppHost : INppHost
    {
        private const int PathBufferLength = 1024;

        // 반입한 템플릿의 NppMsg에 없는 메시지. Notepad++ 8.4.1 이후에 있다.
        // 지원하지 않는 버전은 0을 돌려주므로 라이트로 판단된다. Design Ref: §4.3 테마
        private const uint NPPM_ISDARKMODEENABLED = Constants.NPPMSG + 107;

        public NppHost(string configDirectory)
        {
            ConfigDirectory = configDirectory;
        }

        public string ConfigDirectory { get; }

        public DocumentInfo GetCurrentDocument()
        {
            var path = new StringBuilder(PathBufferLength);
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETFULLCURRENTPATH, PathBufferLength, path);

            IntPtr bufferId = Win32.SendMessage(
                NppSession.Handle, (uint)NppMsg.NPPM_GETCURRENTBUFFERID, IntPtr.Zero, IntPtr.Zero);

            return new DocumentInfo(bufferId.ToInt64().ToString(), path.ToString());
        }

        public bool IsDarkMode()
        {
            IntPtr result = Win32.SendMessage(NppSession.Handle, NPPM_ISDARKMODEENABLED, IntPtr.Zero, IntPtr.Zero);
            return result != IntPtr.Zero;
        }

        public void OpenExternal(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) return;
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }

        public bool OpenFile(string fullPath, int line)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            IntPtr opened = Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_DOOPEN, 0, fullPath);
            if (opened == IntPtr.Zero) return false;

            int which;
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETCURRENTSCINTILLA, 0, out which);
            IntPtr scintilla = which == 0 ? NppSession.Data._scintillaMainHandle : NppSession.Data._scintillaSecondHandle;
            if (line > 0)
            {
                int index = line - 1;
                Win32.SendMessage(scintilla, SciMsg.SCI_ENSUREVISIBLE, index, 0);
                Win32.SendMessage(scintilla, SciMsg.SCI_GOTOLINE, index, 0);
                // 그 줄이 화면 위쪽 1/3쯤에 오게 한다.
                int onScreen = (int)Win32.SendMessage(scintilla, SciMsg.SCI_LINESONSCREEN, 0, 0);
                Win32.SendMessage(scintilla, SciMsg.SCI_SETFIRSTVISIBLELINE, Math.Max(0, index - onScreen / 3), 0);
            }
            Win32.SendMessage(scintilla, SciMsg.SCI_GRABFOCUS, 0, 0);
            return true;
        }
    }
}
