using System;
using System.IO;
using System.Runtime.CompilerServices;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Web;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Infrastructure.Docking
{
    /// <summary>
    /// 도킹 패널 하나의 묶음: WebView2 호스트와 메시지 라우터. Design Ref: workspace-chat §4.5 패널의 수명
    ///
    /// - 폼은 PluginRoot가 만들어 넘긴다. 시작에 실패했을 때의 안내에도 같은 폼을 쓰기 때문이다.
    /// - WebView2는 패널을 처음 열 때 만든다.
    /// - app.ready, app.initialized, app.error를 처리한다. 패널끼리는 메시지를 주고받지 않는다.
    ///
    /// UI 스레드에서만 쓴다.
    /// </summary>
    internal sealed class PanelHost : IPanel, IDisposable
    {
        private readonly string _name;
        private readonly Func<DockPanelForm> _form;
        private readonly WebEnvironment _environment;
        private readonly WebViewHostOptions _options;
        private readonly Func<object> _initPayload;
        private WebViewHost _webHost;

        /// <param name="name">로그에 붙일 패널 이름. "viewer", "chat".</param>
        /// <param name="form">패널의 폼. 처음 열 때 부른다.</param>
        /// <param name="initPayload">app.init의 payload.</param>
        public PanelHost(
            string name, Func<DockPanelForm> form, WebEnvironment environment, WebViewHostOptions options,
            Func<object> initPayload)
        {
            _name = name;
            _form = form ?? throw new ArgumentNullException(nameof(form));
            _environment = environment ?? throw new ArgumentNullException(nameof(environment));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _initPayload = initPayload ?? throw new ArgumentNullException(nameof(initPayload));

            Router = new MessageRouter(json =>
            {
                if (_webHost != null) _webHost.PostJson(json);
            });
            Router.On(MessageRouter.ReadyType, OnWebReady);
            Router.On("app.initialized", OnWebInitialized);
            Router.On("app.error", OnWebError);

            Page = new WebPageProxy(() => _webHost);
        }

        public MessageRouter Router { get; }

        public IWebPage Page { get; }

        /// <summary>패널이 열리거나 닫혔다. 사용자가 닫기(X)를 누른 것은 폼이 따로 알린다.</summary>
        public event Action<bool> VisibilityChanged;

        /// <summary>웹 페이지가 준비됐고 app.init을 보냈다.</summary>
        public event Action WebReady;

        public bool IsVisible
        {
            get
            {
                DockPanelForm form = _webHost != null ? _form() : null;
                return form != null && form.IsShown;
            }
        }

        public void Show()
        {
            ShowCore();
        }

        public void Hide()
        {
            if (!IsVisible) return;

            _form().HidePanel();
            RaiseVisibilityChanged(false);
        }

        // WebView2 DLL이 빠져 있으면 WebViewHost를 쓰는 메서드는 호출되는 순간 예외가 난다.
        // 그 예외를 PluginRoot가 잡을 수 있게 따로 떼어 둔다 (Design Ref: §6.1).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ShowCore()
        {
            DockPanelForm form = _form();
            if (_webHost == null)
            {
                _webHost = new WebViewHost(form, _environment, _options);
                _webHost.MessageReceived += json => Router.Dispatch(json);
                _webHost.PageLoading += () => Router.Reset();
            }
            if (form.IsShown) return;

            form.ShowPanel();
            RaiseVisibilityChanged(true);

            _webHost.RetryIfFailed();
            if (_webHost.State == WebViewState.NotStarted)
            {
                // 결과는 호스트가 로그와 안내문으로 남긴다.
                var ignored = _webHost.InitializeAsync();
            }
        }

        public void Post(string type, object payload)
        {
            Router.Post(type, payload);
        }

        public void ApplyDevToolsSetting()
        {
            if (_webHost != null) _webHost.ApplyDevToolsSetting();
        }

        /// <summary>
        /// WebView2 호스트를 정리한다. WebView2 DLL이 빠져 있으면 호스트의 형식을 쓰는 것만으로 예외가 나므로
        /// 그 코드를 따로 떼어 감싼다.
        /// </summary>
        public void DisposeWeb()
        {
            try
            {
                DisposeWebCore();
            }
            catch (Exception ex) when (IsMissingDependency(ex))
            {
                // 호스트가 WebView2 컨트롤을 만든 적이 없으므로 정리할 것도 없다.
                _webHost = null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DisposeWebCore()
        {
            if (_webHost == null) return;

            _webHost.Dispose();
            _webHost = null;
        }

        public void Dispose()
        {
            DisposeWeb();
        }

        internal static bool IsMissingDependency(Exception error)
        {
            return error is FileNotFoundException || error is FileLoadException ||
                   error is TypeLoadException || error is BadImageFormatException;
        }

        private void RaiseVisibilityChanged(bool visible)
        {
            Action<bool> handler = VisibilityChanged;
            if (handler != null) handler(visible);
        }

        /// <summary>
        /// 웹 페이지가 준비됐다. 초기 상태를 보낸 뒤 모듈에 알린다.
        /// 라우터는 이 처리기가 끝난 뒤에 그동안 쌓인 메시지를 보낸다.
        /// </summary>
        private void OnWebReady(JObject payload)
        {
            if (_webHost != null) _webHost.NotifyPageReady();

            Router.Post("app.init", _initPayload());

            Action handler = WebReady;
            if (handler != null) handler();
        }

        /// <summary>웹이 app.init을 적용했다. 호스트와 웹 사이의 왕복이 끝났다는 뜻이다.</summary>
        private void OnWebInitialized(JObject payload)
        {
            Logger.Info("[" + _name + "] Web initialized: theme=" + (string)payload["theme"] +
                        ", aiEnabled=" + (string)payload["aiEnabled"] +
                        ", activeTab=" + (string)payload["activeTab"]);
        }

        private void OnWebError(JObject payload)
        {
            Logger.Error("[" + _name + "] Web error: " + (string)payload["message"] +
                         " at " + (string)payload["source"] + ":" + (string)payload["line"]);
        }
    }
}
