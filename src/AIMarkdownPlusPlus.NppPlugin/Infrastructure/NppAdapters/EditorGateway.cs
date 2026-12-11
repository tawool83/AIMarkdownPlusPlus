using System;
using System.Runtime.InteropServices;
using System.Text;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using Kbg.NppPluginNET.PluginInfrastructure;

namespace AIMarkdownPlusPlus.Infrastructure.NppAdapters
{
    /// <summary>
    /// IEditorGateway의 Scintilla 구현. 호출할 때마다 현재 활성 뷰(주 뷰 또는 보조 뷰)를 찾는다.
    /// UI 스레드에서만 쓴다.
    /// </summary>
    internal sealed class EditorGateway : IEditorGateway
    {
        private const int Utf8CodePage = 65001;

        public string GetText()
        {
            IntPtr scintilla = CurrentScintilla();
            long length = Send(scintilla, SciMsg.SCI_GETLENGTH).ToInt64();
            if (length <= 0) return "";
            if (length > int.MaxValue - 2) throw new InvalidOperationException("Document is too large to read.");

            // SCI_GETTEXT의 길이 인자는 Scintilla 버전에 따라 끝의 NUL을 포함하기도 하고 아니기도 하다.
            // 버퍼를 length + 2로 잡고 length + 1을 넘기면 두 경우 모두 안전하다.
            int byteCount = (int)length;
            IntPtr buffer = Marshal.AllocHGlobal(byteCount + 2);
            try
            {
                Send(scintilla, SciMsg.SCI_GETTEXT, new IntPtr(byteCount + 1), buffer);

                var bytes = new byte[byteCount];
                Marshal.Copy(buffer, bytes, 0, byteCount);
                return DocumentEncoding(scintilla).GetString(bytes);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public long GetTextLength()
        {
            return Send(CurrentScintilla(), SciMsg.SCI_GETLENGTH).ToInt64();
        }

        public int GetLineCount()
        {
            return (int)Send(CurrentScintilla(), SciMsg.SCI_GETLINECOUNT).ToInt64();
        }

        public int GetLinesOnScreen()
        {
            return (int)Send(CurrentScintilla(), SciMsg.SCI_LINESONSCREEN).ToInt64();
        }

        public int GetFirstVisibleDocLine()
        {
            IntPtr scintilla = CurrentScintilla();
            IntPtr visibleLine = Send(scintilla, SciMsg.SCI_GETFIRSTVISIBLELINE);
            return (int)Send(scintilla, SciMsg.SCI_DOCLINEFROMVISIBLE, visibleLine, IntPtr.Zero).ToInt64();
        }

        public void SetFirstVisibleDocLine(int line)
        {
            IntPtr scintilla = CurrentScintilla();
            IntPtr visibleLine = Send(scintilla, SciMsg.SCI_VISIBLEFROMDOCLINE, new IntPtr(Math.Max(line, 0)), IntPtr.Zero);
            Send(scintilla, SciMsg.SCI_SETFIRSTVISIBLELINE, visibleLine, IntPtr.Zero);
        }

        public bool HasSelection()
        {
            return Send(CurrentScintilla(), SciMsg.SCI_GETSELECTIONEMPTY) == IntPtr.Zero;
        }

        public string GetSelectedText()
        {
            IntPtr scintilla = CurrentScintilla();
            if (Send(scintilla, SciMsg.SCI_GETSELECTIONEMPTY) != IntPtr.Zero) return "";

            // 길이에 끝의 NUL이 들어가는지는 Scintilla 버전마다 다르다. 넉넉히 잡고 NUL 앞까지 쓴다.
            long length = Send(scintilla, SciMsg.SCI_GETSELTEXT).ToInt64();
            if (length <= 0) return "";
            if (length > int.MaxValue - 2) throw new InvalidOperationException("Selection is too large to read.");

            int byteCount = (int)length;
            IntPtr buffer = Marshal.AllocHGlobal(byteCount + 2);
            try
            {
                Marshal.WriteByte(buffer, byteCount, 0);
                Marshal.WriteByte(buffer, byteCount + 1, 0);
                Send(scintilla, SciMsg.SCI_GETSELTEXT, IntPtr.Zero, buffer);

                var bytes = new byte[byteCount];
                Marshal.Copy(buffer, bytes, 0, byteCount);
                int end = Array.IndexOf(bytes, (byte)0);
                return DocumentEncoding(scintilla).GetString(bytes, 0, end < 0 ? byteCount : end);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public string GetLineEnding()
        {
            switch ((int)Send(CurrentScintilla(), SciMsg.SCI_GETEOLMODE).ToInt64())
            {
                case 1: return "\r";
                case 2: return "\n";
                default: return "\r\n";
            }
        }

        public bool InsertText(string text, bool replaceSelection)
        {
            IntPtr scintilla = CurrentScintilla();
            if (Send(scintilla, SciMsg.SCI_GETREADONLY) != IntPtr.Zero) return false;

            if (!replaceSelection)
            {
                IntPtr caret = Send(scintilla, SciMsg.SCI_GETCURRENTPOS);
                Send(scintilla, SciMsg.SCI_SETEMPTYSELECTION, caret, IntPtr.Zero);
            }

            byte[] bytes = DocumentEncoding(scintilla).GetBytes(text ?? "");
            IntPtr buffer = Marshal.AllocHGlobal(bytes.Length + 1);
            try
            {
                Marshal.Copy(bytes, 0, buffer, bytes.Length);
                Marshal.WriteByte(buffer, bytes.Length, 0);
                // SCI_REPLACESEL은 되돌리기 기록에 한 번으로 남는다.
                Send(scintilla, SciMsg.SCI_REPLACESEL, IntPtr.Zero, buffer);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            Send(scintilla, SciMsg.SCI_SCROLLCARET);
            Send(scintilla, SciMsg.SCI_GRABFOCUS);
            return true;
        }

        private static IntPtr CurrentScintilla()
        {
            int which;
            Win32.SendMessage(NppSession.Handle, (uint)NppMsg.NPPM_GETCURRENTSCINTILLA, 0, out which);
            return which == 0 ? NppSession.Data._scintillaMainHandle : NppSession.Data._scintillaSecondHandle;
        }

        private static Encoding DocumentEncoding(IntPtr scintilla)
        {
            // Notepad++는 유니코드 문서를 UTF-8로, ANSI 문서를 시스템 코드 페이지로 Scintilla에 넣는다.
            int codePage = (int)Send(scintilla, SciMsg.SCI_GETCODEPAGE).ToInt64();
            return codePage == Utf8CodePage ? Encoding.UTF8 : Encoding.Default;
        }

        private static IntPtr Send(IntPtr scintilla, SciMsg message)
        {
            return Win32.SendMessage(scintilla, (uint)message, IntPtr.Zero, IntPtr.Zero);
        }

        private static IntPtr Send(IntPtr scintilla, SciMsg message, IntPtr wParam, IntPtr lParam)
        {
            return Win32.SendMessage(scintilla, (uint)message, wParam, lParam);
        }
    }
}
