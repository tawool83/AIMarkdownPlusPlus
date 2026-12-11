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
        public const string PickWorkspace = "pickWorkspace";
        public const string UseCurrentFolder = "useCurrentFolder";

        public static readonly ModuleManifest Value = new ModuleManifest(
            "chat",
            true,
            // 미리보기와 같은 쪽에 붙이면 Notepad++가 둘을 탭으로 겹친다. 처음에는 아래에 붙여 둘 다 보이게 한다.
            new PanelSpec("AI 채팅", "chat.html", Toggle, false, PanelSide.Bottom),
            new MenuCommandSpec(Toggle, "채팅 열기/닫기", 110, true),
            // 작업 폴더 명령도 같은 묶음(100번대)에 둔다. AI를 꺼서 숨겨도 구분선이 겹치지 않는다.
            new MenuCommandSpec(PickWorkspace, "작업 폴더 지정...", 120),
            new MenuCommandSpec(UseCurrentFolder, "현재 문서의 폴더를 작업 폴더로", 130));
    }
}
