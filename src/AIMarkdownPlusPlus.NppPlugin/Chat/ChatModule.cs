using System;
using AIMarkdownPlusPlus.Infrastructure.Hosting;
using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;
using Newtonsoft.Json.Linq;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>
    /// AI 채팅 모듈. 채팅 패널(chat.html)의 주인이다. Design Ref: workspace-chat §4.4, §5.3
    ///
    /// 지금은 작업 폴더의 상태를 보여주고 지정하는 데까지다. 작업 폴더의 흐름은 WorkspaceController가 맡는다.
    /// 대화는 C 단계에서 추가한다.
    /// </summary>
    public sealed class ChatModule : IFeatureModule
    {
        private ModuleContext _context;
        private WorkspaceController _workspace;

        public string Name => "chat";

        /// <summary>웹이 작업 폴더 상태를 화면에 반영했다. 진단과 smoke test에 쓴다.</summary>
        public event Action<JObject> Rendered;

        public void Initialize(ModuleContext context)
        {
            _context = context;
            _workspace = new WorkspaceController(context);

            // 웹에서 오는 메시지는 경로를 싣지 않는다. 폴더는 호스트의 선택 창으로만 정한다. Design Ref: workspace-chat §7
            context.Web.On("chat.rendered", OnRendered);
            // 폴더 선택 창은 모달이다. WebView2의 메시지 처리기 안에서 띄우지 않고 처리기가 끝난 뒤에 띄운다.
            context.Web.On("chat.pickWorkspace", payload => context.Ui.Post(() => _workspace.Pick()));
            context.Web.On("chat.revealWorkspace", payload => _workspace.Reveal());
        }

        public void Execute(string commandKey)
        {
            // 패널 여닫기는 호스트가 처리한다.
            switch (commandKey)
            {
                case ChatManifest.PickWorkspace:
                    _workspace.Pick();
                    break;
                case ChatManifest.UseCurrentFolder:
                    _workspace.UseCurrentFolder();
                    break;
                default:
                    Logger.Warn("Chat: unknown command " + commandKey);
                    break;
            }
        }

        public void OnNotification(NppNotification notification)
        {
        }

        public void OnPanelVisibilityChanged(bool visible)
        {
            // 패널을 다시 열면 폴더가 아직 있는지 확인하고 수를 새로 센다.
            // 페이지가 아직 준비되지 않았으면 OnWebReady가 한다 (처음 열 때 두 번 세지 않는다).
            if (visible && _context.Web.IsReady) _workspace.Refresh();
        }

        public void OnWebReady()
        {
            // 새로 로드된 페이지는 이전 상태를 모른다.
            _workspace.Refresh();
        }

        public void OnSettingsChanged(PluginSettings settings)
        {
            _workspace.OnSettingsChanged(settings);
        }

        public void Shutdown()
        {
            if (_workspace != null) _workspace.Shutdown();
        }

        private void OnRendered(JObject payload)
        {
            // 경로는 싣지 않는다. 상태와 수만 남긴다.
            Logger.Info("Chat rendered: state=" + (string)payload["state"] +
                        ", scanning=" + (string)payload["scanning"] +
                        ", documents=" + (string)payload["documentCount"]);

            Action<JObject> handler = Rendered;
            if (handler != null) handler(payload);
        }
    }
}
