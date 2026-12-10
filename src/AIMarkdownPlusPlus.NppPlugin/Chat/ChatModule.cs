using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>
    /// AI 채팅 모듈. Design Ref: §5.3
    /// 1단계에서는 자리만 둔다. 웹의 채팅 탭은 "준비 중"을 보여준다.
    /// 2단계에서 Core의 AI 공급자를 연결하고 chat.* 메시지를 처리한다.
    /// </summary>
    public sealed class ChatModule : IFeatureModule
    {
        public string Name => "chat";

        public void Initialize(ModuleContext context)
        {
        }

        public void OnNotification(NppNotification notification)
        {
        }

        public void OnPanelVisibilityChanged(bool visible)
        {
        }

        public void OnWebReady()
        {
        }

        public void OnSettingsChanged(PluginSettings settings)
        {
        }

        public void Shutdown()
        {
        }
    }
}
