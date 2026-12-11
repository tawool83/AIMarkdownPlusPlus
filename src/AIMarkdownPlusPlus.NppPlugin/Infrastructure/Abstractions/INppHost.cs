namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>
    /// Notepad++ 본체에 대한 질의와 요청.
    /// Design Ref: §1.2 — Viewer와 Chat은 Notepad++ 타입을 직접 쓰지 않고 이 인터페이스로만 접근한다.
    /// 모든 멤버는 UI 스레드에서 호출한다.
    /// </summary>
    public interface INppHost
    {
        /// <summary>이 플러그인 전용 설정 폴더.</summary>
        string ConfigDirectory { get; }

        /// <summary>지금 활성화된 문서.</summary>
        DocumentInfo GetCurrentDocument();

        /// <summary>Notepad++가 다크 모드인지. 지원하지 않는 버전이면 false.</summary>
        bool IsDarkMode();

        /// <summary>URL이나 파일을 Windows 기본 프로그램으로 연다.</summary>
        void OpenExternal(string target);

        /// <summary>
        /// 파일을 Notepad++에서 열고(이미 열려 있으면 그 탭으로) 그 줄로 간다. 못 열면 false.
        /// 경로 검사는 부르는 쪽이 WorkspacePath로 한다. Design Ref: workspace-chat §15.4
        /// </summary>
        /// <param name="line">1부터. 0이면 줄을 옮기지 않는다.</param>
        bool OpenFile(string fullPath, int line);
    }
}
