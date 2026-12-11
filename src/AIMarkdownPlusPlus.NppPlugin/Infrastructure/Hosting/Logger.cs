using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AIMarkdownPlusPlus.Infrastructure.Hosting
{
    /// <summary>
    /// 파일 로그. Design Ref: §6.3 — 시각, 수준, 메시지, 예외를 한 줄씩 남긴다.
    /// 문서 본문과 클립보드 내용은 남기지 않는다.
    ///
    /// 설정 폴더는 Notepad++가 setInfo를 호출한 뒤에야 알 수 있다.
    /// 그 전에 남긴 로그는 메모리에 모았다가 Initialize 때 쓴다.
    /// 로그 쓰기가 실패해도 예외를 밖으로 내보내지 않는다.
    /// </summary>
    internal static class Logger
    {
        private const long MaxBytes = 1024 * 1024;
        private const int MaxPendingLines = 200;

        private static readonly object Gate = new object();
        private static readonly List<string> Pending = new List<string>();
        private static string _path;
        private static long _size;

        public static string FilePath
        {
            get { lock (Gate) return _path; }
        }

        public static void Initialize(string directory)
        {
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    _path = Path.Combine(directory, PluginInfo.LogFileName);
                    RotateIfNeeded();
                    var info = new FileInfo(_path);
                    _size = info.Exists ? info.Length : 0;
                    if (Pending.Count > 0)
                    {
                        File.AppendAllLines(_path, Pending, Encoding.UTF8);
                        Pending.Clear();
                    }
                }
                catch
                {
                    _path = null;
                }
            }
        }

        public static void Info(string message) => Write("INFO", message, null);

        public static void Warn(string message) => Write("WARN", message, null);

        public static void Error(string message, Exception exception = null) => Write("ERROR", message, exception);

        /// <summary>
        /// 예외를 글로 바꾼다. ToString은 스택 추적을 만들면서 각 메서드의 매개변수 형식을 읽는데,
        /// 의존 DLL이 빠진 상황에서는 그 형식을 읽다가 다시 예외가 난다. 그때는 종류와 메시지만 남긴다.
        /// (기록하다 죽으면 시작 실패를 안내하는 경로 전체가 끊긴다.)
        /// </summary>
        private static string Describe(Exception exception)
        {
            try
            {
                return exception.ToString();
            }
            catch (Exception)
            {
                return exception.GetType().FullName + ": " + exception.Message + " (stack trace unavailable)";
            }
        }

        private static void Write(string level, string message, Exception exception)
        {
            var line = new StringBuilder();
            line.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            line.Append(' ').Append(level).Append(' ').Append(message);
            if (exception != null)
            {
                line.Append(" | ").Append(Describe(exception).Replace("\r\n", " \\n ").Replace("\n", " \\n "));
            }

            lock (Gate)
            {
                try
                {
                    if (_path == null)
                    {
                        if (Pending.Count < MaxPendingLines) Pending.Add(line.ToString());
                        return;
                    }
                    // Design Ref: §3.2 — 1MB를 넘으면 넘긴다. 오래 켜 둔 세션에서도 커지지 않게 쓸 때마다 본다.
                    if (_size >= MaxBytes)
                    {
                        // 넘기지 못해도(다른 프로그램이 파일을 열고 있을 때) 쓰기는 계속하고, 다음 1MB 뒤에 다시 해 본다.
                        _size = 0;
                        try
                        {
                            RotateIfNeeded();
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                        {
                            line.Insert(0, "(log rotation failed: " + ex.Message + ") ");
                        }
                    }

                    string text = line.Append(Environment.NewLine).ToString();
                    File.AppendAllText(_path, text, Encoding.UTF8);
                    _size += Encoding.UTF8.GetByteCount(text);
                }
                catch
                {
                    // 로그 실패가 Notepad++에 영향을 주면 안 된다. 실패를 남길 곳도 없다.
                }
            }
        }

        private static void RotateIfNeeded()
        {
            var info = new FileInfo(_path);
            if (!info.Exists || info.Length < MaxBytes) return;

            string rotated = _path + ".1";
            if (File.Exists(rotated)) File.Delete(rotated);
            File.Move(_path, rotated);
        }
    }
}
