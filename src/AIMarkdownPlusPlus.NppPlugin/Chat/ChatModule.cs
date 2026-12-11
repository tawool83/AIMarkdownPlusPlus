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

        private ModuleContext _context;

        public void Initialize(ModuleContext context)
        {
            _context = context;
        }

        public void Execute(string commandKey)
        {
            if (commandKey != ChatManifest.Toggle) return;

            // module-1: 채팅 패널이 아직 없다. 미리보기 패널을 열고 채팅 탭으로 간다 (1단계 동작).
            // module-2에서 이 명령은 호스트가 처리하는 패널 여닫기가 되어 여기로 오지 않는다.
            _context.Panel.Show();
            if (_context.Settings.Current.ActiveTab != PluginSettings.ChatTab)
            {
                _context.Settings.Update(settings => settings.ActiveTab = PluginSettings.ChatTab);
            }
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
