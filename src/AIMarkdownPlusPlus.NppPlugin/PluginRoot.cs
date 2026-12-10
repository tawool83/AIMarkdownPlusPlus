using System;
using System.IO;
using System.Windows.Forms;
using AIMarkdownPlusPlus.Infrastructure.Docking;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.NppAdapters;
using AIMarkdownPlusPlus.Infrastructure.Web;
using Kbg.NppPluginNET.PluginInfrastructure;

namespace AIMarkdownPlusPlus
{
    /// <summary>
    /// 플러그인의 조립 지점. 메뉴를 등록하고 도킹 패널과 WebView2 호스트를 만든다.
    /// Design Ref: §2.3 — Infrastructure, Viewer, Chat을 모두 참조할 수 있는 유일한 곳이다.
    ///
    /// module-0 범위: 메뉴, 도킹 패널, WebView2에 번들 페이지를 띄우는 데까지.
    /// 설정 저장소, 메시지 라우터, 뷰어 모듈은 module-1 이후에 들어온다.
    /// </summary>
    internal sealed class PluginRoot
    {
        /// <summary>이 환경 변수가 1이면 시작 직후 패널을 열고 웹 페이지가 뜨면 Notepad++를 닫는다. scripts/smoke-test.ps1이 쓴다.</summary>
        private const string SmokeTestVariable = "AIMDPP_SMOKE";

        public static readonly PluginRoot Instance = new PluginRoot();

        private int _togglePanelCommand;
        private string _configDirectory;
        private DockPanelForm _panel;
        private WebViewHost _webHost;

        private PluginRoot()
        {
        }

        private static bool IsSmokeTest =>
            Environment.GetEnvironmentVariable(SmokeTestVariable) == "1";

        /// <summary>Notepad++가 setInfo를 호출했다. 메뉴 명령은 여기서만 등록할 수 있다.</summary>
        public void OnSetInfo()
        {
            _configDirectory = NppSession.GetPluginConfigDirectory();
            Logger.Initialize(_configDirectory);
            Logger.Info(PluginInfo.Name + " " + PluginInfo.Version + " loading from " + PluginInfo.PluginDirectory);

            _togglePanelCommand = NppSession.AddCommand("미리보기 열기/닫기", TogglePanel);
            NppSession.AddSeparator();
            NppSession.AddCommand("정보", ShowAbout);
        }

        public void OnNotification(ScNotification notification)
        {
            uint code = notification.Header.Code;

            if (code == (uint)NppMsg.NPPN_READY)
            {
                Logger.Info("Notepad++ ready");
                if (IsSmokeTest) TogglePanel();
            }
        }

        public void OnShutdown()
        {
            Logger.Info("Shutting down");
            if (_webHost != null) _webHost.Dispose();
            if (_panel != null) _panel.Dispose();
        }

        private void TogglePanel()
        {
            SafeCall.Run("PluginRoot.TogglePanel", () =>
            {
                if (_panel == null) CreatePanel();

                if (_panel.IsShown)
                {
                    _panel.HidePanel();
                    NppSession.SetCommandChecked(_togglePanelCommand, false);
                    return;
                }

                _panel.ShowPanel();
                NppSession.SetCommandChecked(_togglePanelCommand, true);

                // 초기화는 패널을 처음 열 때 한 번만 시작한다. 결과는 호스트가 로그와 안내문으로 남긴다.
                if (_webHost.State == WebViewState.NotStarted)
                {
                    var ignored = _webHost.InitializeAsync();
                }
            });
        }

        private void CreatePanel()
        {
            _panel = new DockPanelForm(_togglePanelCommand);
            _panel.ClosedByUser += () => NppSession.SetCommandChecked(_togglePanelCommand, false);

            _webHost = new WebViewHost(_panel, Path.Combine(_configDirectory, "WebView2"));
            _webHost.MessageReceived += OnWebMessage;
        }

        private void OnWebMessage(string json)
        {
            // module-1에서 MessageRouter가 이 자리를 대신한다.
            Logger.Info("Web message: " + json);

            if (IsSmokeTest && json.Contains("\"app.ready\""))
            {
                Logger.Info("SMOKE PASS");
                NppSession.RequestClose();
            }
        }

        private void ShowAbout()
        {
            SafeCall.Run("PluginRoot.ShowAbout", () =>
            {
                MessageBox.Show(
                    PluginInfo.Name + " " + PluginInfo.Version + "\r\n\r\n" +
                    "Notepad++용 Markdown 뷰어 + AI 채팅 플러그인.\r\n" +
                    "MarkdownViewer++ (Savas Ziplies, MIT)에서 출발했습니다.",
                    PluginInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }
    }
}
