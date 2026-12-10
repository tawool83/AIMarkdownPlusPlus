using System;

namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>
    /// 백그라운드 스레드에서 UI 스레드로 작업을 넘기고, UI 스레드 타이머를 만든다.
    /// Design Ref: §6.2 — WebView2와 Scintilla 호출은 UI 스레드에서만 한다.
    /// </summary>
    public interface IUiDispatcher
    {
        /// <summary>action을 UI 스레드에서 나중에 실행한다. 어느 스레드에서 호출해도 된다.</summary>
        void Post(Action action);

        /// <summary>UI 스레드에서 콜백을 부르는 타이머를 만든다. UI 스레드에서 호출한다.</summary>
        IUiTimer CreateTimer();
    }

    /// <summary>한 번만 울리는 UI 스레드 타이머. UI 스레드에서만 쓴다.</summary>
    public interface IUiTimer : IDisposable
    {
        /// <summary>delayMs 뒤에 callback을 한 번 부른다. 이미 돌고 있으면 처음부터 다시 센다.</summary>
        void Start(int delayMs, Action callback);

        void Stop();
    }
}
