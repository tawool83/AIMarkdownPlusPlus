using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace AIMarkdownPlusPlus.Core.Workspace
{
    /// <summary>폴더 안의 항목 하나. 이름과 특성만 본다. 내용은 읽지 않는다.</summary>
    internal struct NativeEntry
    {
        public string Name;
        public FileAttributes Attributes;

        /// <summary>다른 곳을 가리키는 링크(심볼릭 링크, 정션)인지.</summary>
        public bool IsLink;

        /// <summary>파일 크기(바이트). 폴더는 0.</summary>
        public long Size;

        /// <summary>마지막으로 고친 시각(UTC).</summary>
        public DateTime LastWriteUtc;

        public bool IsDirectory => (Attributes & FileAttributes.Directory) != 0;
    }

    /// <summary>
    /// Windows의 FindFirstFile로 폴더를 읽는다. Design Ref: workspace-chat §3.4
    ///
    /// System.IO 대신 쓰는 이유: 재분석 지점의 종류(tag)가 필요하다.
    /// OneDrive 폴더의 파일과 폴더도 재분석 지점이라, 특성만 보고 건너뛰면 OneDrive 안의 폴더는 전부 비어 보인다.
    /// 다른 곳을 가리키는 링크(심볼릭 링크, 정션)만 따라가지 않는다.
    /// </summary>
    internal static class NativeFiles
    {
        private const uint SymbolicLinkTag = 0xA000000C;
        private const uint MountPointTag = 0xA0000003;
        private const int ErrorFileNotFound = 2;
        private const int ErrorPathNotFound = 3;
        private const int ErrorNoMoreFiles = 18;
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            public uint Attributes;
            // 시각 셋은 쓰지 않는다. 8바이트 정수로 두면 정렬 때문에 뒤의 필드가 4바이트씩 밀린다.
            public uint CreationTimeLow;
            public uint CreationTimeHigh;
            public uint LastAccessTimeLow;
            public uint LastAccessTimeHigh;
            public uint LastWriteTimeLow;
            public uint LastWriteTimeHigh;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint ReparseTag;
            public uint Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string FileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string AlternateFileName;
        }

        [DllImport("kernel32.dll", EntryPoint = "FindFirstFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFile(string pattern, out FindData data);

        [DllImport("kernel32.dll", EntryPoint = "FindNextFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FindNextFile(IntPtr handle, out FindData data);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FindClose(IntPtr handle);

        /// <summary>
        /// 폴더 바로 아래의 항목을 돌려준다. 폴더가 없으면 null, 읽을 수 없으면(접근 거부 등) 빈 목록과 denied = true.
        /// </summary>
        public static List<NativeEntry> List(string directory, out bool denied)
        {
            denied = false;
            var entries = new List<NativeEntry>();

            FindData data;
            IntPtr handle = FindFirstFile(Path.Combine(directory, "*"), out data);
            if (handle == InvalidHandle)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == ErrorFileNotFound || error == ErrorPathNotFound) return null;

                denied = true;
                return entries;
            }

            try
            {
                do
                {
                    if (data.FileName == "." || data.FileName == "..") continue;
                    entries.Add(ToEntry(data));
                }
                while (FindNextFile(handle, out data));
            }
            finally
            {
                FindClose(handle);
            }

            return entries;
        }

        /// <summary>
        /// 경로가 다른 곳을 가리키는 링크인지. 없는 경로는 false다.
        /// 재분석 지점인데 종류를 읽지 못하면 링크로 본다(막는 쪽이 안전하다).
        /// </summary>
        public static bool IsLink(string path)
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }

            if ((attributes & FileAttributes.ReparsePoint) == 0) return false;

            FindData data;
            IntPtr handle = FindFirstFile(path, out data);
            if (handle == InvalidHandle) return true;

            FindClose(handle);
            return ToEntry(data).IsLink;
        }

        private static NativeEntry ToEntry(FindData data)
        {
            var attributes = (FileAttributes)data.Attributes;
            bool reparse = (attributes & FileAttributes.ReparsePoint) != 0;

            return new NativeEntry
            {
                Name = data.FileName,
                Attributes = attributes,
                IsLink = reparse && (data.ReparseTag == SymbolicLinkTag || data.ReparseTag == MountPointTag),
                Size = ((long)data.FileSizeHigh << 32) | data.FileSizeLow,
                LastWriteUtc = DateTime.FromFileTimeUtc(((long)data.LastWriteTimeHigh << 32) | data.LastWriteTimeLow),
            };
        }
    }
}
