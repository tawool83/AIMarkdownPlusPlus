using System;

namespace AIMarkdownPlusPlus.Infrastructure.Hosting
{
    /// <summary>
    /// Notepad++가 호출하는 진입점과 콜백을 감싼다.
    /// Design Ref: §6.1 — 플러그인은 notepad++.exe 안에서 돈다. 처리되지 않은 예외는
    /// Notepad++ 전체를 죽이므로 경계에서 반드시 잡아 로그로 남긴다.
    /// </summary>
    internal static class SafeCall
    {
        public static void Run(string where, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Error("Unhandled exception in " + where, ex);
            }
        }

        public static T Run<T>(string where, Func<T> func, T fallback)
        {
            try
            {
                return func();
            }
            catch (Exception ex)
            {
                Logger.Error("Unhandled exception in " + where, ex);
                return fallback;
            }
        }
    }
}
