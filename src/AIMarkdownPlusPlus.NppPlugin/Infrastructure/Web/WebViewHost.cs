using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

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

    /// <summary>
    /// 도킹 패널 안의 WebView2를 만들고 번들 자산(assets/index.html)을 띄운다.
    ///
    /// Design Ref: §1.3 — WebView2 런타임이 없어도 Notepad++는 죽지 않고 안내문만 보여준다.
    /// Design Ref: §4.3 — 자산은 가상 호스트에 폴더를 매핑해 제공한다. 외부 네트워크를 쓰지 않는다.
    /// Design Ref: §7 — 번들 페이지 밖으로의 이동과 새 창을 막는다.
    /// </summary>
    internal sealed class WebViewHost : IDisposable
    {
        private const string RuntimeDownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";

        private readonly Control _parent;
        private readonly string _userDataFolder;
        private WebView2 _web;

        public WebViewHost(Control parent, string userDataFolder)
        {
            _parent = parent;
            _userDataFolder = userDataFolder;
        }

        public WebViewState State { get; private set; } = WebViewState.NotStarted;

        public static string AppOrigin => "https://" + PluginInfo.AppHost;

        public static string IndexUrl => AppOrigin + "/index.html";

        /// <summary>웹에서 보낸 메시지(JSON 문자열). UI 스레드에서 발생한다.</summary>
        public event Action<string> MessageReceived;

        /// <summary>
        /// WebView2를 초기화한다. UI 스레드에서 호출해야 한다.
        /// 실패해도 예외를 던지지 않고 State에 결과를 남기며 패널에 안내문을 보여준다.
        /// </summary>
        public async Task InitializeAsync()
        {
            if (State != WebViewState.NotStarted) return;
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
                CoreWebView2Environment.SetLoaderDllFolderPath(PluginInfo.PluginDirectory);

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
                        "WebView2 런타임이 설치되어 있지 않아 미리보기를 표시할 수 없습니다.",
                        "런타임 내려받기 페이지 열기", RuntimeDownloadUrl);
                    return;
                }

                Directory.CreateDirectory(_userDataFolder);
                CoreWebView2Environment environment =
                    await CoreWebView2Environment.CreateAsync(null, _userDataFolder, null);

                _web = new WebView2 { Dock = DockStyle.Fill };
                _parent.Controls.Add(_web);
                await _web.EnsureCoreWebView2Async(environment);

                CoreWebView2 core = _web.CoreWebView2;
                core.SetVirtualHostNameToFolderMapping(
                    PluginInfo.AppHost, PluginInfo.AssetsDirectory, CoreWebView2HostResourceAccessKind.Deny);

                CoreWebView2Settings settings = core.Settings;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreDevToolsEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = false;
                settings.IsGeneralAutofillEnabled = false;
                settings.IsPasswordAutosaveEnabled = false;

                core.NavigationStarting += OnNavigationStarting;
                core.NewWindowRequested += (sender, e) => e.Handled = true;
                core.WebMessageReceived += OnWebMessageReceived;

                core.Navigate(IndexUrl);

                State = WebViewState.Ready;
                Logger.Info("WebView2 ready, runtime " + runtimeVersion +
                            ", thread " + Thread.CurrentThread.ManagedThreadId);
            }
            catch (Exception ex)
            {
                State = WebViewState.Failed;
                Logger.Error("WebView2 initialization failed", ex);
                ShowNotice(
                    "미리보기를 초기화하지 못했습니다. 자세한 내용은 로그 파일을 확인하세요.\r\n" + Logger.FilePath,
                    null, null);
            }
        }

        /// <summary>웹으로 JSON 메시지를 보낸다. UI 스레드에서 호출해야 한다.</summary>
        public void PostJson(string json)
        {
            if (State != WebViewState.Ready || _web == null || _web.CoreWebView2 == null) return;
            _web.CoreWebView2.PostWebMessageAsJson(json);
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            // 번들 페이지 하나만 허용한다. 문서 안의 링크는 뷰어 모듈이 기본 브라우저로 연다.
            if (!string.Equals(e.Uri, IndexUrl, StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                Logger.Warn("Blocked navigation to " + e.Uri);
            }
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

        public void Dispose()
        {
            if (_web != null)
            {
                _web.Dispose();
                _web = null;
            }
        }
    }
}
