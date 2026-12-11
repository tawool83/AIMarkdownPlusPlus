using System;
using System.Collections.Generic;

namespace AIMarkdownPlusPlus.Infrastructure.Modules
{
    /// <summary>
    /// 모듈의 선언: 이름, 패널, 메뉴 명령. Design Ref: workspace-chat §3.1
    ///
    /// 이 파일의 형식은 string, int, bool과 서로만 참조한다. 의존 DLL(Markdig, WebView2 등)이 빠져 있어도
    /// 읽을 수 있어야 메뉴를 등록할 수 있기 때문이다 (Design Ref: §6.1).
    /// </summary>
    public sealed class ModuleManifest
    {
        public ModuleManifest(string name, bool requiresAi, PanelSpec panel, params MenuCommandSpec[] commands)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("모듈 이름이 비어 있습니다.", nameof(name));

            Name = name;
            RequiresAi = requiresAi;
            Panel = panel;
            Commands = commands ?? new MenuCommandSpec[0];
        }

        /// <summary>모듈 이름이자 메시지 type의 접두어. "viewer", "chat".</summary>
        public string Name { get; }

        /// <summary>true면 "AI 기능 사용"이 꺼져 있을 때 이 모듈의 패널과 명령이 없다.</summary>
        public bool RequiresAi { get; }

        /// <summary>패널이 없으면 null.</summary>
        public PanelSpec Panel { get; }

        public IReadOnlyList<MenuCommandSpec> Commands { get; }
    }

    /// <summary>패널을 처음 열 때 붙는 자리. 그 뒤로는 Notepad++가 사용자가 옮긴 자리를 기억한다.</summary>
    public enum PanelSide
    {
        Right,
        Bottom,
    }

    public sealed class PanelSpec
    {
        public PanelSpec(
            string title, string page, string toggleCommandKey, bool servesDocumentImages,
            PanelSide defaultSide = PanelSide.Right)
        {
            DefaultSide = defaultSide;
            Title = title;
            Page = page;
            ToggleCommandKey = toggleCommandKey;
            ServesDocumentImages = servesDocumentImages;
        }

        /// <summary>도킹 패널의 제목.</summary>
        public string Title { get; }

        /// <summary>assets 폴더 안의 페이지. "index.html".</summary>
        public string Page { get; }

        /// <summary>이 패널을 여닫는 명령의 Key.</summary>
        public string ToggleCommandKey { get; }

        public PanelSide DefaultSide { get; }

        /// <summary>문서 이미지(doc 호스트) 요청에 응답하는지.</summary>
        public bool ServesDocumentImages { get; }
    }

    public sealed class MenuCommandSpec
    {
        public MenuCommandSpec(string key, string text, int order, bool checkable = false)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("명령 Key가 비어 있습니다.", nameof(key));

            Key = key;
            Text = text;
            Order = order;
            Checkable = checkable;
        }

        /// <summary>모듈 안에서 유일하다.</summary>
        public string Key { get; }

        public string Text { get; }

        /// <summary>메뉴 안의 위치. 백의 자리가 같으면 같은 묶음이고, 묶음 사이에 구분선이 들어간다.</summary>
        public int Order { get; }

        public bool Checkable { get; }
    }
}
