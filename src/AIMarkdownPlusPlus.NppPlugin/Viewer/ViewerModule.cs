using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Settings;

namespace AIMarkdownPlusPlus.Viewer
{
    /// <summary>
    /// Markdown 미리보기 모듈. Design Ref: §5.3
    /// module-1에서는 계약만 구현한다. 렌더링, 스크롤 동기화, 내보내기는 module-2 이후에 들어온다.
    /// </summary>
    public sealed class ViewerModule : IFeatureModule
    {
        private ModuleContext _context;

        public string Name => "viewer";

        public void Initialize(ModuleContext context)
        {
            _context = context;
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
