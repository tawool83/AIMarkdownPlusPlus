using AIMarkdownPlusPlus.Infrastructure.Settings;

namespace AIMarkdownPlusPlus.Infrastructure.Modules
{
    /// <summary>
    /// 기능 모듈(뷰어, 채팅)의 계약. Design Ref: §5.3
    ///
    /// PluginRoot는 모듈을 이 인터페이스로만 다룬다. 모듈끼리는 서로를 모른다.
    /// 모든 멤버는 UI 스레드에서 호출된다.
    /// </summary>
    public interface IFeatureModule
    {
        /// <summary>모듈 이름이자 메시지 type의 접두어. "viewer", "chat".</summary>
        string Name { get; }

        /// <summary>메시지 처리기를 등록한다. 플러그인이 로드될 때 한 번 호출된다.</summary>
        void Initialize(ModuleContext context);

        /// <summary>
        /// 메뉴 명령을 실행한다. commandKey는 모듈의 선언(ModuleManifest)에 있는 Key다.
        /// 패널을 여닫는 명령은 호스트가 처리하므로 오지 않는다. Design Ref: workspace-chat §5.3
        /// </summary>
        void Execute(string commandKey);

        void OnNotification(NppNotification notification);

        /// <summary>이 모듈의 도킹 패널이 열리거나 닫혔다.</summary>
        void OnPanelVisibilityChanged(bool visible);

        /// <summary>
        /// 웹 페이지가 준비됐다. 처음 열릴 때와 페이지가 다시 로드된 뒤에 호출된다.
        /// 웹은 이전 상태를 기억하지 못하므로 모듈이 현재 상태를 다시 보낸다.
        /// </summary>
        void OnWebReady();

        void OnSettingsChanged(PluginSettings settings);

        void Shutdown();
    }
}
