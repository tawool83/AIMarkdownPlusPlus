using System;
using System.Threading.Tasks;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;

namespace AIMarkdownPlusPlus.Viewer
{
    /// <summary>렌더링 한 번에 필요한 입력. UI 스레드에서 만든다.</summary>
    public sealed class RenderJob
    {
        public RenderJob(DocumentInfo document, string text, int firstLine)
        {
            Document = document;
            Text = text ?? "";
            FirstLine = firstLine;
        }

        /// <summary>스케줄러가 붙이는 순번. 클수록 최신이다.</summary>
        public int Seq { get; internal set; }

        public DocumentInfo Document { get; }

        public string Text { get; }

        /// <summary>입력을 읽을 때 에디터 맨 위에 보이던 문서 줄.</summary>
        public int FirstLine { get; }
    }

    /// <summary>
    /// 렌더링 요청을 모아서(디바운스) 백그라운드에서 변환하고, 최신 결과만 전달한다.
    /// Design Ref: §2.2 편집 → 미리보기 갱신, §4.3 렌더링
    ///
    /// 흐름: Request → 타이머 만료(UI) → capture(UI) → render(백그라운드) → deliver(UI).
    /// 변환이 끝났을 때 더 새로운 요청이 시작됐으면 그 결과는 버린다.
    ///
    /// Request, Cancel, Dispose는 UI 스레드에서 호출한다.
    /// </summary>
    public sealed class RenderScheduler : IDisposable
    {
        private readonly IUiTimer _timer;
        private readonly IUiDispatcher _ui;
        private readonly Func<RenderJob> _capture;
        private readonly Func<string, string> _render;
        private readonly Action<RenderJob, string, Exception> _deliver;
        private readonly Action<Action> _runBackground;
        private int _latestSeq;
        private bool _disposed;

        /// <param name="capture">UI 스레드에서 입력을 읽는다. null을 돌려주면 이번 렌더링을 건너뛴다.</param>
        /// <param name="render">백그라운드 스레드에서 텍스트를 HTML로 바꾼다.</param>
        /// <param name="deliver">UI 스레드에서 결과를 받는다. 변환이 실패했으면 html은 null이고 예외가 온다.</param>
        /// <param name="runBackground">백그라운드 실행기. 테스트에서 바꿔 끼운다. 기본은 Task.Run.</param>
        public RenderScheduler(
            IUiTimer timer,
            IUiDispatcher ui,
            Func<RenderJob> capture,
            Func<string, string> render,
            Action<RenderJob, string, Exception> deliver,
            Action<Action> runBackground = null)
        {
            _timer = timer ?? throw new ArgumentNullException(nameof(timer));
            _ui = ui ?? throw new ArgumentNullException(nameof(ui));
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
            _render = render ?? throw new ArgumentNullException(nameof(render));
            _deliver = deliver ?? throw new ArgumentNullException(nameof(deliver));
            _runBackground = runBackground ?? (action => Task.Run(action));
        }

        /// <summary>delayMs 뒤에 렌더링한다. 그 전에 다시 부르면 처음부터 다시 센다.</summary>
        public void Request(int delayMs)
        {
            if (_disposed) return;
            _timer.Start(delayMs, OnTimer);
        }

        /// <summary>예약을 취소하고, 진행 중인 변환의 결과도 버리게 한다.</summary>
        public void Cancel()
        {
            _timer.Stop();
            _latestSeq++;
        }

        private void OnTimer()
        {
            if (_disposed) return;

            RenderJob job = _capture();
            if (job == null)
            {
                // 건너뛰는 경우에도 진행 중이던 이전 결과가 뒤늦게 화면을 덮지 않게 한다.
                _latestSeq++;
                return;
            }

            job.Seq = ++_latestSeq;

            _runBackground(() =>
            {
                string html = null;
                Exception error = null;
                try
                {
                    html = _render(job.Text);
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                _ui.Post(() =>
                {
                    if (_disposed || job.Seq != _latestSeq) return;
                    _deliver(job, html, error);
                });
            });
        }

        public void Dispose()
        {
            _disposed = true;
            _timer.Dispose();
        }
    }
}
