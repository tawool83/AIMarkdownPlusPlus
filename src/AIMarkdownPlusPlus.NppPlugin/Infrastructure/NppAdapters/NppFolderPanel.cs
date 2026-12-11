using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using Kbg.NppPluginNET.PluginInfrastructure;

namespace AIMarkdownPlusPlus.Infrastructure.NppAdapters
{
    /// <summary>
    /// IFolderPanel의 Notepad++ 구현. Design Ref: workspace-chat §4.5 폴더 창 연동
    ///
    /// Notepad++에는 폴더 창에 폴더를 넣는 플러그인 메시지가 없다. 그래서 자기 Notepad++ 창에
    /// "폴더 하나를 끌어다 놓았다"는 Windows 메시지(WM_DROPFILES)를 보낸다.
    /// 같은 프로세스의 창에 보내므로 다른 Notepad++ 창으로 가는 일이 없다.
    ///
    /// 걸리는 점: Notepad++ 환경 설정 "폴더를 끌어다 놓으면 폴더 안의 파일을 모두 연다"가 켜져 있으면
    /// 폴더 창 대신 파일이 전부 열린다. 그 설정을 config.xml에서 읽어, 꺼져 있다고 확인될 때만 보낸다.
    /// </summary>
    internal sealed class NppFolderPanel : IFolderPanel
    {
        private const uint WM_DROPFILES = 0x0233;
        private const uint GHND = 0x0042;
        private const int DropHeaderSize = 20;

        private static readonly Regex DropSetting =
            new Regex("isFolderDroppedOpenFiles\\s*=\\s*\"(?<value>[^\"]*)\"", RegexOptions.IgnoreCase);

        private readonly string _nppConfigFile;

        /// <param name="pluginConfigDirectory">이 플러그인의 설정 폴더 (…\plugins\Config\AIMarkdownPlusPlus).</param>
        public NppFolderPanel(string pluginConfigDirectory)
        {
            // config.xml은 plugins 폴더와 같은 자리에 있다. 설치판은 %APPDATA%\Notepad++, 포터블은 실행 파일 폴더다.
            string directory = pluginConfigDirectory;
            for (int i = 0; i < 3 && !string.IsNullOrEmpty(directory); i++) directory = Path.GetDirectoryName(directory);
            _nppConfigFile = string.IsNullOrEmpty(directory) ? null : Path.Combine(directory, "config.xml");
        }

        public bool Open(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return false;

            if (!DropAddsToFolderPanel(_nppConfigFile))
            {
                Logger.Info("Folder panel: not opened. The folder-drop preference is on or could not be read.");
                return false;
            }

            bool posted = PostFolderDrop(directory.TrimEnd('\\', '/'));
            Logger.Info("Folder panel: drop " + (posted ? "posted" : "failed") + " for " + directory);
            return posted;
        }

        /// <summary>
        /// 폴더를 끌어다 놓으면 폴더 창에 추가되는 설정인지. 파일을 읽지 못하거나 항목이 없으면 false로 답한다.
        /// 파일 수백 개가 열리는 사고가 안내 한 줄보다 훨씬 나쁘다.
        /// </summary>
        internal static bool DropAddsToFolderPanel(string nppConfigFile)
        {
            if (string.IsNullOrEmpty(nppConfigFile)) return false;

            try
            {
                string xml;
                using (var stream = new FileStream(nppConfigFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    xml = reader.ReadToEnd();
                }

                Match match = DropSetting.Match(xml);
                return match.Success && string.Equals(match.Groups["value"].Value, "no", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>DROPFILES 구조체와 경로 하나를 담은 메모리 블록의 내용. 테스트할 수 있게 따로 둔다.</summary>
        internal static byte[] BuildDropData(string directory, int x, int y)
        {
            byte[] path = Encoding.Unicode.GetBytes(directory);

            // 머리 20바이트 + 경로 + 끝 표시(널 둘)
            var data = new byte[DropHeaderSize + path.Length + 4];
            BitConverter.GetBytes(DropHeaderSize).CopyTo(data, 0);   // pFiles: 경로 목록이 시작하는 위치
            BitConverter.GetBytes(x).CopyTo(data, 4);                // pt: 놓은 자리 (창 안 좌표)
            BitConverter.GetBytes(y).CopyTo(data, 8);
            BitConverter.GetBytes(0).CopyTo(data, 12);               // fNC: 좌표가 클라이언트 영역 기준이다
            BitConverter.GetBytes(1).CopyTo(data, 16);               // fWide: 유니코드 경로
            path.CopyTo(data, DropHeaderSize);
            return data;
        }

        private static bool PostFolderDrop(string directory)
        {
            IntPtr npp = NppSession.Handle;
            Point point = DropPoint(npp);
            byte[] data = BuildDropData(directory, point.X, point.Y);

            IntPtr memory = GlobalAlloc(GHND, new UIntPtr((uint)data.Length));
            if (memory == IntPtr.Zero) return false;

            IntPtr locked = GlobalLock(memory);
            if (locked == IntPtr.Zero)
            {
                GlobalFree(memory);
                return false;
            }
            Marshal.Copy(data, 0, locked, data.Length);
            GlobalUnlock(memory);

            // 받은 쪽(Notepad++)이 DragFinish로 메모리를 푼다. 보내지 못했을 때만 여기서 푼다.
            if (PostMessage(npp, WM_DROPFILES, memory, IntPtr.Zero)) return true;

            GlobalFree(memory);
            return false;
        }

        /// <summary>
        /// 놓은 자리로 알릴 좌표. Notepad++는 이 자리로 어느 편집 뷰에 놓았는지 판단하고 그 뷰로 포커스를 옮긴다.
        /// 지금 쓰는 편집 뷰의 가운데를 주어 포커스가 다른 뷰로 넘어가지 않게 한다.
        /// </summary>
        private static Point DropPoint(IntPtr npp)
        {
            IntPtr which;
            Win32.SendMessage(npp, (uint)NppMsg.NPPM_GETCURRENTSCINTILLA, IntPtr.Zero, out which);
            IntPtr editor = which == IntPtr.Zero
                ? NppSession.Data._scintillaMainHandle
                : NppSession.Data._scintillaSecondHandle;

            Rect bounds;
            var point = new Point { X = 1, Y = 1 };
            if (editor != IntPtr.Zero && GetWindowRect(editor, out bounds) && bounds.Right > bounds.Left)
            {
                var center = new Point { X = (bounds.Left + bounds.Right) / 2, Y = (bounds.Top + bounds.Bottom) / 2 };
                if (ScreenToClient(npp, ref center)) point = center;
            }
            return point;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr memory);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalUnlock(IntPtr memory);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr memory);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr window, out Rect bounds);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ScreenToClient(IntPtr window, ref Point point);
    }
}
