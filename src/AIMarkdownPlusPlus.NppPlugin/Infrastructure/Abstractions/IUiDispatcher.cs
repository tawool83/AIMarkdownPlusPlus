using System;

namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>
    /// 백그라운드 스레드에서 UI 스레드로 작업을 넘긴다.
    /// Design Ref: §6.2 — WebView2와 Scintilla 호출은 UI 스레드에서만 한다.
    /// </summary>
    public interface IUiDispatcher
    {
        /// <summary>action을 UI 스레드에서 나중에 실행한다. 어느 스레드에서 호출해도 된다.</summary>
        void Post(Action action);
    }
}
