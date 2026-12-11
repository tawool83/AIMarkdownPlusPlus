using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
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

        public EditorFileState GetEditorFileState(string fullPath)
        {
            int view, index;
            if (!FindOpen(fullPath, out view, out index)) return EditorFileState.NotOpen;
            return IsModified(view, index) ? EditorFileState.Modified : EditorFileState.Clean;
        }

        public bool ReloadFile(string fullPath)
        {
            int view, index;
            if (!FindOpen(fullPath, out view, out index)) return false;
            // 경고 없이 다시 읽는다. Notepad++는 이 메시지의 결과를 돌려주지 않는다.
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_RELOADFILE, 0, fullPath);
            return true;
        }

        /// <summary>그 파일이 열린 보기와 탭 순번. 탭을 바꾸지 않는다.</summary>
        private static bool FindOpen(string fullPath, out int view, out int index)
        {
            view = index = -1;
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            foreach (int candidate in new[] { (int)NppMsg.MAIN_VIEW, (int)NppMsg.SUB_VIEW })
            {
                int count = (int)Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETNBOPENFILES, 0,
                    candidate == (int)NppMsg.MAIN_VIEW ? (int)NppMsg.PRIMARY_VIEW : (int)NppMsg.SECOND_VIEW);
                for (int position = 0; position < count; position++)
                {
                    IntPtr buffer = Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETBUFFERIDFROMPOS, position, candidate);
                    if (buffer == IntPtr.Zero || !SamePath(PathOf(buffer), fullPath)) continue;
                    view = candidate;
                    index = position;
                    return true;
                }
            }
            return false;
        }

        public bool OpenNewDocument(string text, string language)
        {
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_MENUCOMMAND, 0, (int)NppMenuCmd.IDM_FILE_NEW);
            IntPtr scintilla = CurrentScintilla();

            int codePage = (int)Win32.SendMessage(scintilla, SciMsg.SCI_GETCODEPAGE, 0, 0);
            byte[] bytes = (codePage == 65001 ? Encoding.UTF8 : Encoding.Default).GetBytes(text ?? "");
            IntPtr native = Marshal.AllocHGlobal(bytes.Length + 1);
            try
            {
                Marshal.Copy(bytes, 0, native, bytes.Length);
                Marshal.WriteByte(native, bytes.Length, 0);
                Win32.SendMessage(scintilla, SciMsg.SCI_SETTEXT, 0, native);
            }
            finally
            {
                Marshal.FreeHGlobal(native);
            }

            if (language == "diff") Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_SETCURRENTLANGTYPE, 0, (int)LangType.L_DIFF);
            Win32.SendMessage(scintilla, SciMsg.SCI_EMPTYUNDOBUFFER, 0, 0);
            Win32.SendMessage(scintilla, SciMsg.SCI_SETSAVEPOINT, 0, 0);
            Win32.SendMessage(scintilla, SciMsg.SCI_GOTOPOS, 0, 0);
            return true;
        }

        /// <summary>그 탭에 저장하지 않은 수정이 있는가. 보이는 탭이 아니면 잠시 바꿔 보고 돌아온다.</summary>
        private static bool IsModified(int view, int index)
        {
            IntPtr scintilla = view == (int)NppMsg.MAIN_VIEW ? NppSession.Data._scintillaMainHandle : NppSession.Data._scintillaSecondHandle;
            int shown = (int)Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETCURRENTDOCINDEX, 0, view);
            if (shown == index) return Win32.SendMessage(scintilla, SciMsg.SCI_GETMODIFY, 0, 0) != IntPtr.Zero;

            IntPtr active = Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETCURRENTBUFFERID, IntPtr.Zero, IntPtr.Zero);
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_ACTIVATEDOC, view, index);
            bool modified = Win32.SendMessage(scintilla, SciMsg.SCI_GETMODIFY, 0, 0) != IntPtr.Zero;

            // 원래 보던 탭으로 돌아간다. 위치는 (보기 << 30) | 순번.
            int position = (int)Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETPOSFROMBUFFERID, active, (int)NppMsg.MAIN_VIEW);
            if (position >= 0) Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_ACTIVATEDOC, (position >> 30) & 0x3, position & 0x3FFFFFFF);
            return modified;
        }

        private static string PathOf(IntPtr buffer)
        {
            var path = new StringBuilder(PathBufferLength);
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETFULLPATHFROMBUFFERID, buffer, path);
            return path.ToString();
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals((a ?? "").TrimEnd('\\'), (b ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private static IntPtr CurrentScintilla()
        {
            int which;
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETCURRENTSCINTILLA, 0, out which);
            return which == 0 ? NppSession.Data._scintillaMainHandle : NppSession.Data._scintillaSecondHandle;
        }
    }
}
