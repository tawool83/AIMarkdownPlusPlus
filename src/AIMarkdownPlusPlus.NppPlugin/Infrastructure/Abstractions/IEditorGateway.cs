namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>
    /// 현재 활성 에디터(Scintilla)에 대한 접근. 모든 멤버는 UI 스레드에서 호출한다.
    /// </summary>
    public interface IEditorGateway
    {
        /// <summary>문서 전체 텍스트.</summary>
        string GetText();

        /// <summary>문서 길이(바이트). 큰 문서인지 판단하는 데 쓴다.</summary>
        long GetTextLength();

        int GetLineCount();

        /// <summary>화면에 보이는 줄 수.</summary>
        int GetLinesOnScreen();

        /// <summary>
        /// 화면 맨 위에 보이는 문서 줄(0부터). 줄 바꿈과 접힌 줄을 반영한 화면 줄이 아니라 문서 줄이다.
        /// Design Ref: §4.3 스크롤 동기화
        /// </summary>
        int GetFirstVisibleDocLine();

        /// <summary>
        /// 문서 줄(0부터)이 화면 맨 위에 오게 스크롤한다. 커서와 선택은 건드리지 않는다.
        /// 문서 끝에 가까우면 에디터가 갈 수 있는 데까지만 간다.
        /// </summary>
        void SetFirstVisibleDocLine(int line);

        /// <summary>선택한 영역이 있는가.</summary>
        bool HasSelection();

        /// <summary>선택한 글. 여러 곳을 골랐으면 이어 붙인 것. 없으면 빈 문자열.</summary>
        string GetSelectedText();

        /// <summary>문서의 줄바꿈: "\r\n", "\n", "\r".</summary>
        string GetLineEnding();

        /// <summary>
        /// 글을 넣는다. replaceSelection이 true면 선택 영역을 바꾸고, false면 선택을 풀고 커서 위치에 넣는다.
        /// Ctrl+Z 한 번에 되돌아간다. 읽기 전용 문서면 아무것도 하지 않고 false.
        /// Design Ref: workspace-chat §14.9 코드 블록의 동작
        /// </summary>
        bool InsertText(string text, bool replaceSelection);
    }
}
