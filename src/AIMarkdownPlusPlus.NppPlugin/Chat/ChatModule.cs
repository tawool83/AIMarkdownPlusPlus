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
    /// module-2: 패널을 띄우고 작업 폴더가 없는 상태를 보여준다.
    /// 작업 폴더는 module-3, 대화는 C 단계에서 추가한다.
    /// </summary>
    public sealed class ChatModule : IFeatureModule
    {
        private ModuleContext _context;

        public string Name => "chat";

        /// <summary>웹이 작업 폴더 상태를 화면에 반영했다. 진단과 smoke test에 쓴다.</summary>
        public event Action<JObject> Rendered;

        public void Initialize(ModuleContext context)
        {
            _context = context;

            context.Web.On("chat.rendered", OnRendered);
            context.Web.On("chat.pickWorkspace", payload => PostNotReady());
            context.Web.On("chat.revealWorkspace", payload => PostNotReady());
        }

        public void Execute(string commandKey)
        {
            // 패널 여닫기는 호스트가 처리한다. 그 밖의 명령은 module-3에서 추가한다.
            Logger.Warn("Chat: unknown command " + commandKey);
        }

        public void OnNotification(NppNotification notification)
        {
        }

        public void OnPanelVisibilityChanged(bool visible)
        {
        }

        public void OnWebReady()
        {
            // 새로 로드된 페이지는 이전 상태를 모른다.
            PostWorkspace();
        }

        public void OnSettingsChanged(PluginSettings settings)
        {
        }

        public void Shutdown()
        {
        }

        private void PostWorkspace()
        {
            _context.Web.Post("chat.workspace", new
            {
                state = "none",
                name = (string)null,
                path = (string)null,
                fileCount = (int?)null,
                documentCount = (int?)null,
                truncated = false,
                scanning = false,
            });
        }

        private void PostNotReady()
        {
            _context.Web.Post("chat.notice", new { kind = "info", text = "작업 폴더 지정은 아직 준비 중입니다." });
        }

        private void OnRendered(JObject payload)
        {
            Logger.Info("Chat rendered: state=" + (string)payload["state"]);

            Action<JObject> handler = Rendered;
            if (handler != null) handler(payload);
        }
    }
}
