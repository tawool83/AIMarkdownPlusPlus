using AIMarkdownPlusPlus.Infrastructure.Modules;

namespace AIMarkdownPlusPlus.Chat
{
    /// <summary>
    /// 채팅 모듈의 선언. Design Ref: workspace-chat §3.1, §3.2
    ///
    /// module-1: 아직 자기 패널이 없다. "채팅 열기"는 미리보기 패널을 열고 채팅 탭으로 간다 (1단계 동작).
    /// module-2에서 패널(chat.html)을 갖고 명령이 "채팅 열기/닫기"가 된다.
    /// </summary>
    public static class ChatManifest
    {
        public const string Toggle = "toggle";

        public static readonly ModuleManifest Value = new ModuleManifest(
            "chat",
            true,
            null,
            new MenuCommandSpec(Toggle, "채팅 열기", 110));
    }
}
