using AIMarkdownPlusPlus.Infrastructure.Modules;
using AIMarkdownPlusPlus.Infrastructure.Localization;

namespace AIMarkdownPlusPlus.Viewer
{
    /// <summary>
    /// 미리보기 모듈의 선언. Design Ref: workspace-chat §3.1, §3.2
    /// ViewerModule 안에 두지 않는다. 그 클래스는 Markdig의 형식을 필드로 가지므로,
    /// DLL이 빠졌을 때 선언까지 읽지 못하게 된다.
    /// </summary>
    public static class ViewerManifest
    {
        public const string Toggle = "toggle";
        public const string SyncScroll = "syncScroll";
        public const string ExportHtml = "exportHtml";
        public const string ExportPdf = "exportPdf";
        public const string CopyHtml = "copyHtml";

        public static ModuleManifest Value => new ModuleManifest(
            "viewer",
            false,
            new PanelSpec("AIMarkdownPlusPlus", "index.html", Toggle, true),
            // 기본 단축키는 지정하지 않는다 (원본의 Ctrl+Shift+M과 겹치지 않게). Design Ref: §5.1
            new MenuCommandSpec(Toggle, UiText.T("미리보기 열기/닫기", "Open/Close Preview"), 100, true),
            new MenuCommandSpec(SyncScroll, UiText.T("스크롤 동기화", "Synchronize Scrolling"), 200, true),
            new MenuCommandSpec(ExportHtml, UiText.T("HTML로 내보내기...", "Export to HTML..."), 300),
            new MenuCommandSpec(ExportPdf, UiText.T("PDF로 내보내기...", "Export to PDF..."), 310),
            new MenuCommandSpec(CopyHtml, UiText.T("HTML로 클립보드에 복사", "Copy HTML to Clipboard"), 320));
    }
}
