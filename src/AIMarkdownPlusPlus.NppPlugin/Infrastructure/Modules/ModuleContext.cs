using System;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;

namespace AIMarkdownPlusPlus.Infrastructure.Modules
{
    /// <summary>
    /// 모듈이 쓸 수 있는 호스트 기능의 묶음. 모듈마다 하나씩 만든다. Design Ref: §5.3, workspace-chat §5.3
    /// 모듈은 여기 있는 인터페이스에만 의존하므로 Notepad++ 없이 테스트할 수 있다.
    /// </summary>
    public sealed class ModuleContext
    {
        public ModuleContext(
            INppHost host,
            IEditorGateway editor,
            IWebBridge web,
            IWebPage page,
            ISettingsStore settings,
            IClipboardService clipboard,
            IDialogService dialogs,
            IUiDispatcher ui,
            IPanel panel = null,
            IModuleMenu menu = null,
            IFolderPanel folderPanel = null,
            IAppCommands app = null)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Editor = editor ?? throw new ArgumentNullException(nameof(editor));
            Web = web ?? throw new ArgumentNullException(nameof(web));
            Page = page ?? throw new ArgumentNullException(nameof(page));
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            Clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
            Dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            Ui = ui ?? throw new ArgumentNullException(nameof(ui));
            Panel = panel ?? NullPanel.Instance;
            Menu = menu ?? NullModuleMenu.Instance;
            FolderPanel = folderPanel ?? NullFolderPanel.Instance;
            App = app ?? NullAppCommands.Instance;
        }

        public INppHost Host { get; }

        public IEditorGateway Editor { get; }

        public IWebBridge Web { get; }

        /// <summary>웹 페이지에 결과를 기다리는 요청을 보낸다 (내보내기).</summary>
        public IWebPage Page { get; }

        public ISettingsStore Settings { get; }

        public IClipboardService Clipboard { get; }

        public IDialogService Dialogs { get; }

        public IUiDispatcher Ui { get; }

        /// <summary>이 모듈의 도킹 패널. Web과 Page도 이 패널의 것이다.</summary>
        public IPanel Panel { get; }

        /// <summary>이 모듈의 메뉴 명령.</summary>
        public IModuleMenu Menu { get; }

        /// <summary>Notepad++의 "폴더를 작업 영역으로" 창.</summary>
        public IFolderPanel FolderPanel { get; }

        /// <summary>설정 창 열기처럼 모듈 바깥에 있는 동작.</summary>
        public IAppCommands App { get; }
    }
}
