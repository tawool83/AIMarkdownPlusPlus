using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Infrastructure.Web
{
    internal enum WebViewState
    {
        NotStarted,
        Initializing,
        Ready,
        RuntimeMissing,
        Failed,
    }

    /// <summary>패널마다 다른 WebView2 호스트의 설정. Design Ref: workspace-chat §4.5 공유 환경</summary>
    internal sealed class WebViewHostOptions
    {
        /// <summary>로그에 붙일 패널 이름. "viewer", "chat".</summary>
        public string Name { get; set; } = "";

        /// <summary>assets 폴더 안의 페이지. "index.html".</summary>
        public string Page { get; set; } = "index.html";

        /// <summary>DevTools를 허용할지. 페이지를 띄울 때마다 다시 묻는다.</summary>
        public Func<bool> DevToolsEnabled { get; set; }

        /// <summary>현재 문서의 폴더. 저장 전 문서는 null. 문서 이미지 요청마다 다시 묻는다.</summary>
        public Func<string> DocumentDirectory { get; set; }

        /// <summary>http(s) 이미지를 요청해도 되는지. 이미지 요청마다 다시 묻는다.</summary>
        public Func<bool> RemoteImagesAllowed { get; set; }

        /// <summary>false면 문서 이미지(doc 호스트) 요청을 모두 404로 끝낸다.</summary>
        public bool ServesDocumentImages { get; set; } = true;
    }

    /// <summary>
    /// 도킹 패널 안의 WebView2를 만들고 번들 자산(assets의 페이지 하나)을 띄운다.
    ///
    /// Design Ref: §1.3 — WebView2 런타임이 없어도 Notepad++는 죽지 않고 안내문만 보여준다.
    /// Design Ref: §4.3 — 자산은 가상 호스트에 폴더를 매핑해 제공한다. 외부 네트워크를 쓰지 않는다.
    /// Design Ref: §6.1 — WebView2 프로세스가 죽으면 다시 띄운다. 연속 3회 실패하면 멈춘다.
    /// Design Ref: §7 — 번들 페이지 밖으로의 이동과 새 창을 막는다. 원격 이미지는 설정으로 허용했을 때만 요청한다.
    ///
    /// UI 스레드에서만 쓴다.
    /// </summary>
    internal sealed class WebViewHost : IDisposable
    {
        private const string RuntimeDownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";
        private const int MaxConsecutiveFailures = 3;

        private readonly Control _parent;
        private readonly WebEnvironment _shared;
        private readonly string _pageUrl;
        private readonly string _tag;
        private readonly bool _servesDocumentImages;
        private readonly Func<bool> _devToolsEnabled;
        private readonly Func<string> _documentDirectory;
        private readonly Func<bool> _remoteImagesAllowed;
        private CoreWebView2Environment _environment;
        private WebView2 _web;
        private int _consecutiveFailures;
        private bool _disposed;

        /// <param name="environment">모든 패널이 함께 쓰는 환경.</param>
        public WebViewHost(Control parent, WebEnvironment environment, WebViewHostOptions options)
        {
            _parent = parent;
            _shared = environment ?? throw new ArgumentNullException(nameof(environment));
            _pageUrl = AppOrigin + "/" + options.Page;
            _tag = "[" + options.Name + "] ";
            _servesDocumentImages = options.ServesDocumentImages;
            _devToolsEnabled = options.DevToolsEnabled ?? (() => false);
            _documentDirectory = options.DocumentDirectory ?? (() => null);
            _remoteImagesAllowed = options.RemoteImagesAllowed ?? (() => false);
        }

        public WebViewState State { get; private set; } = WebViewState.NotStarted;

        public static string AppOrigin => "https://" + PluginInfo.AppHost;

        public static string DocOrigin => "https://" + PluginInfo.DocHost;

        /// <summary>WebView2 코어. 준비되지 않았으면 null.</summary>
        private CoreWebView2 Core => State == WebViewState.Ready && _web != null ? _web.CoreWebView2 : null;

        /// <summary>웹에서 보낸 메시지(JSON 문자열).</summary>
        public event Action<string> MessageReceived;

        /// <summary>번들 페이지를 (다시) 로드하기 시작했다. 이전 페이지의 상태는 사라진다.</summary>
        public event Action PageLoading;

        /// <summary>
        /// WebView2를 초기화한다. 실패해도 예외를 던지지 않고 State에 결과를 남기며 패널에 안내문을 보여준다.
        /// </summary>
        public async Task InitializeAsync()
        {
            if (_disposed || State != WebViewState.NotStarted) return;
            State = WebViewState.Initializing;

            // Notepad++는 WinForms 메시지 루프(Application.Run)를 돌리지 않는다.
            // await 뒤에 UI 스레드로 돌아오려면 WinForms 동기화 컨텍스트가 있어야 한다.
            // 이 컨텍스트는 Control.BeginInvoke로 동작하므로 Notepad++의 메시지 루프에서도 처리된다.
            if (!(SynchronizationContext.Current is WindowsFormsSynchronizationContext))
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            }

            try
            {
                _shared.PrepareLoader();

                string runtimeVersion;
                try
                {
                    runtimeVersion = CoreWebView2Environment.GetAvailableBrowserVersionString();
                }
                catch (WebView2RuntimeNotFoundException)
                {
                    State = WebViewState.RuntimeMissing;
                    Logger.Warn("WebView2 runtime not found");
                    ShowNotice(
                        UiText.T("WebView2 런타임이 설치되어 있지 않아 이 패널을 표시할 수 없습니다.", "This panel cannot be shown because the WebView2 runtime is not installed."),
                        UiText.T("런타임 내려받기 페이지 열기", "Open the runtime download page"), RuntimeDownloadUrl);
                    return;
                }

                CoreWebView2Environment environment = await _shared.GetAsync();
                if (_disposed) return;

                _environment = environment;
                _web = new WebView2 { Dock = DockStyle.Fill };
                _parent.Controls.Clear();
                _parent.Controls.Add(_web);
                await _web.EnsureCoreWebView2Async(environment);
                if (_disposed) return;

                CoreWebView2 core = _web.CoreWebView2;
                core.SetVirtualHostNameToFolderMapping(
                    PluginInfo.AppHost, PluginInfo.AssetsDirectory, CoreWebView2HostResourceAccessKind.Deny);

                CoreWebView2Settings settings = core.Settings;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreDevToolsEnabled = _devToolsEnabled();
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = false;
                settings.IsGeneralAutofillEnabled = false;
                settings.IsPasswordAutosaveEnabled = false;

                core.NavigationStarting += OnNavigationStarting;
                core.NewWindowRequested += (sender, e) => e.Handled = true;
                core.WebMessageReceived += OnWebMessageReceived;
                core.ProcessFailed += OnProcessFailed;

                // Design Ref: §4.3 상대경로 이미지 — 문서 이미지는 요청을 가로채 파일에서 읽어 준다.
                core.AddWebResourceRequestedFilter(DocOrigin + "/*", CoreWebView2WebResourceContext.All);
                // Design Ref: §7 네트워크 — 그 밖의 이미지 요청도 보고, 허용하지 않은 원격 이미지는 막는다.
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image);
                core.WebResourceRequested += OnWebResourceRequested;

                State = WebViewState.Ready;
                core.Navigate(_pageUrl);

                Logger.Info(_tag + "WebView2 ready, runtime " + runtimeVersion +
                            ", thread " + Thread.CurrentThread.ManagedThreadId);
            }
            catch (Exception ex)
            {
                State = WebViewState.Failed;
                Logger.Error(_tag + "WebView2 initialization failed", ex);
                ShowNotice(
                    UiText.T("패널을 초기화하지 못했습니다. 자세한 내용은 로그 파일을 확인하세요.\r\n", "Could not initialize the panel. See the log file for details.\r\n") + Logger.FilePath,
                    null, null);
            }
        }

        /// <summary>웹으로 JSON 메시지를 보낸다.</summary>
        public void PostJson(string json)
        {
            CoreWebView2 core = Core;
            if (core == null) return;
            core.PostWebMessageAsJson(json);
        }

        /// <summary>JavaScript 식을 평가해 결과를 JSON 문자열로 돌려준다. 준비되지 않았으면 null.</summary>
        public async Task<string> EvaluateAsync(string expression)
        {
            CoreWebView2 core = Core;
            if (core == null) return null;
            return await core.ExecuteScriptAsync(expression);
        }

        /// <summary>
        /// 지금 화면의 페이지를 PDF로 저장한다. Design Ref: §4.3 내보내기
        /// 화면에만 필요한 요소를 빼고 라이트 테마로 바꾸는 일은 print.css가 한다.
        /// </summary>
        public async Task<bool> PrintToPdfAsync(string path, PdfPrintOptions options)
        {
            CoreWebView2 core = Core;
            if (core == null || _environment == null) return false;

            CoreWebView2PrintSettings settings = _environment.CreatePrintSettings();
            settings.Orientation = options.Landscape
                ? CoreWebView2PrintOrientation.Landscape
                : CoreWebView2PrintOrientation.Portrait;
            settings.PageWidth = options.PageWidthInches;
            settings.PageHeight = options.PageHeightInches;
            settings.MarginLeft = options.MarginLeftInches;
            settings.MarginTop = options.MarginTopInches;
            settings.MarginRight = options.MarginRightInches;
            settings.MarginBottom = options.MarginBottomInches;
            settings.ShouldPrintBackgrounds = true;   // 코드 블록과 표의 배경색
            settings.ShouldPrintHeaderAndFooter = false;

            return await core.PrintToPdfAsync(path, settings);
        }

        /// <summary>웹 페이지가 정상적으로 준비됐음을 알린다. 연속 실패 횟수를 되돌린다.</summary>
        public void NotifyPageReady()
        {
            _consecutiveFailures = 0;
        }

        /// <summary>DevTools 허용 여부가 바뀌었다. 다음 페이지 로드부터 적용된다.</summary>
        public void ApplyDevToolsSetting()
        {
            CoreWebView2 core = Core;
            if (core != null) core.Settings.AreDevToolsEnabled = _devToolsEnabled();
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            SafeCall.Run("WebViewHost.OnNavigationStarting", () =>
            {
                // 번들 페이지 하나만 허용한다. 문서 안의 링크는 뷰어 모듈이 기본 브라우저로 연다.
                if (!string.Equals(e.Uri, _pageUrl, StringComparison.OrdinalIgnoreCase))
                {
                    e.Cancel = true;
                    Logger.Warn("Blocked navigation to " + e.Uri);
                    return;
                }

                Action handler = PageLoading;
                if (handler != null) handler();
            });
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            SafeCall.Run("WebViewHost.OnWebMessageReceived", () =>
            {
                if (e.Source == null || !e.Source.StartsWith(AppOrigin + "/", StringComparison.OrdinalIgnoreCase))
                {
                    Logger.Warn("Ignored web message from " + e.Source);
                    return;
                }

                Action<string> handler = MessageReceived;
                if (handler != null) handler(e.WebMessageAsJson);
            });
        }

        private void OnWebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            SafeCall.Run("WebViewHost.OnWebResourceRequested", () =>
            {
                CoreWebView2Environment environment = _environment;
                if (environment == null) return;

                string uri = e.Request.Uri;
                if (uri.StartsWith(DocOrigin + "/", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_servesDocumentImages)
                    {
                        e.Response = environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                        return;
                    }

                    // 파일 확인과 읽기는 느릴 수 있으므로(네트워크 드라이브) UI 스레드 밖에서 한다.
                    string directory = _documentDirectory();
                    CoreWebView2Deferral deferral = e.GetDeferral();
                    var ignored = RespondWithDocumentImageAsync(e, deferral, environment, directory, uri);
                    return;
                }

                // 번들 자산은 가상 호스트 매핑이 응답한다.
                if (uri.StartsWith(AppOrigin + "/", StringComparison.OrdinalIgnoreCase)) return;

                if (IsRemote(uri) && !_remoteImagesAllowed())
                {
                    e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                }
            });
        }

        private static bool IsRemote(string uri)
        {
            return uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>문서 이미지를 백그라운드에서 읽고, UI 스레드로 돌아와 응답한다.</summary>
        private async Task RespondWithDocumentImageAsync(
            CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral,
            CoreWebView2Environment environment, string directory, string uri)
        {
            DocImage image = null;
            try
            {
                image = await Task.Run(() => ReadDocumentImage(directory, uri)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Error("Reading a document image failed", ex);
            }

            // Design Ref: §6.2 — CoreWebView2 객체는 UI 스레드에서만 만진다. 명시해서 넘긴다.
            Action respond = () => SafeCall.Run("WebViewHost.RespondWithDocumentImage", () =>
            {
                try
                {
                    if (_disposed) return;

                    e.Response = image != null
                        ? environment.CreateWebResourceResponse(
                            new MemoryStream(image.Content), 200, "OK",
                            "Content-Type: " + image.ContentType + "\r\nCache-Control: no-store")
                        : environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                }
                finally
                {
                    deferral.Complete();
                }
            });

            try
            {
                _parent.BeginInvoke(respond);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                // 패널이 이미 닫혔다. 응답을 받을 페이지도 없다.
                Logger.Warn("A document image request was dropped because the panel is gone");
            }
        }

        private sealed class DocImage
        {
            public byte[] Content;
            public string ContentType;
        }

        /// <summary>백그라운드 스레드에서 돈다. 찾지 못했거나 읽지 못했으면 null.</summary>
        private static DocImage ReadDocumentImage(string directory, string uri)
        {
            DocResource resource = DocResourceHandler.Resolve(directory, uri);
            if (!resource.Found) return null;

            try
            {
                // 이미지는 크지 않으므로 통째로 읽는다. 파일을 잡고 있지 않아 에디터에서 바로 바꿀 수 있다.
                return new DocImage
                {
                    Content = File.ReadAllBytes(resource.FilePath),
                    ContentType = resource.ContentType,
                };
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.Error("Reading a document image failed: " + resource.FilePath, ex);
                return null;
            }
        }

        private void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            SafeCall.Run("WebViewHost.OnProcessFailed", () =>
            {
                _consecutiveFailures++;
                Logger.Error(_tag + "WebView2 process failed: " + e.ProcessFailedKind +
                             " (" + _consecutiveFailures + "/" + MaxConsecutiveFailures + ")");

                if (_consecutiveFailures >= MaxConsecutiveFailures)
                {
                    State = WebViewState.Failed;
                    DisposeControl();
                    ShowNotice(
                        UiText.T("패널의 WebView2 프로세스가 반복해서 종료되어 중단했습니다. 패널을 닫았다가 다시 열어 주세요.\r\n", "The panel\'s WebView2 process kept exiting, so it was stopped. Close the panel and open it again.\r\n") +
                        Logger.FilePath, null, null);
                    return;
                }

                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    // 브라우저 프로세스가 죽으면 컨트롤을 다시 만들어야 한다. 환경도 새로 받는다.
                    _shared.Invalidate(_environment);
                    DisposeControl();
                    State = WebViewState.NotStarted;
                    var ignored = InitializeAsync();
                }
                else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited ||
                         e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                {
                    CoreWebView2 core = Core;
                    if (core != null) core.Reload();
                }
                // GPU, 유틸리티 등 보조 프로세스는 WebView2가 스스로 복구한다.
            });
        }

        /// <summary>
        /// 실패 상태에서 다시 시도한다. 패널을 닫았다가 다시 열 때 호출한다.
        /// </summary>
        public void RetryIfFailed()
        {
            if (State != WebViewState.Failed) return;
            _consecutiveFailures = 0;
            DisposeControl();
            State = WebViewState.NotStarted;
        }

        private void ShowNotice(string text, string linkText, string linkUrl)
        {
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(16),
                BackColor = SystemColors.Window,
            };

            panel.Controls.Add(new Label
            {
                Text = text,
                AutoSize = true,
                MaximumSize = new Size(480, 0),
                Margin = new Padding(0, 0, 0, 12),
            });

            if (linkText != null)
            {
                var link = new LinkLabel { Text = linkText, AutoSize = true };
                link.LinkClicked += (sender, e) => SafeCall.Run("WebViewHost.OpenLink", () =>
                    System.Diagnostics.Process.Start(linkUrl));
                panel.Controls.Add(link);
            }

            _parent.Controls.Clear();
            _parent.Controls.Add(panel);
        }

        private void DisposeControl()
        {
            if (_web == null) return;

            WebView2 web = _web;
            _web = null;
            _parent.Controls.Remove(web);
            try
            {
                web.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Error("Disposing WebView2 failed", ex);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            DisposeControl();
        }
    }
}
