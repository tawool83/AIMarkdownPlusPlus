using System;
using AIMarkdownPlusPlus.Infrastructure.Abstractions;

namespace AIMarkdownPlusPlus.Infrastructure.Modules
{
    /// <summary>
    /// 모듈이 쓸 수 있는 호스트 기능의 묶음. Design Ref: §5.3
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
            IUiDispatcher ui)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Editor = editor ?? throw new ArgumentNullException(nameof(editor));
            Web = web ?? throw new ArgumentNullException(nameof(web));
            Page = page ?? throw new ArgumentNullException(nameof(page));
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            Clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
            Dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
            Ui = ui ?? throw new ArgumentNullException(nameof(ui));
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
    }
}
