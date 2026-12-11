using AIMarkdownPlusPlus.Infrastructure.Modules;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>
    /// 채팅 모듈의 선언. Design Ref: workspace-chat §3.1, §3.2
    ///
    /// "AI 기능 사용"이 꺼져 있으면 패널도 명령도 없다 (Plan FR-04).
    /// Toggle의 순번(1)은 1단계의 "채팅 열기"와 같다.
    /// </summary>
    public static class ChatManifest
    {
        public const string Toggle = "toggle";

        public static readonly ModuleManifest Value = new ModuleManifest(
            "chat",
            true,
            // 미리보기와 같은 쪽에 붙이면 Notepad++가 둘을 탭으로 겹친다. 처음에는 아래에 붙여 둘 다 보이게 한다.
            new PanelSpec("AI 채팅", "chat.html", Toggle, false, PanelSide.Bottom),
            new MenuCommandSpec(Toggle, "채팅 열기/닫기", 110, true));
    }
}
