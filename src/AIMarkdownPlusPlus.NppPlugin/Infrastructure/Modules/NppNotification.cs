namespace AIMarkdownPlusPlus.Infrastructure.Modules
{
    public enum NppNotificationKind
    {
        /// <summary>문서 텍스트가 추가되거나 삭제됐다.</summary>
        TextChanged,

        /// <summary>에디터가 세로로 스크롤됐다.</summary>
        VerticalScroll,

        /// <summary>다른 문서 탭이 활성화됐다.</summary>
        BufferActivated,

        FileSaved,

        FileRenamed,

        DarkModeChanged,

        /// <summary>Notepad++가 시작을 마쳤다.</summary>
        Ready,
    }

    /// <summary>
    /// Notepad++와 Scintilla의 알림을 모듈이 쓰기 좋게 옮겨 담은 값.
    /// Design Ref: §5.3 — 모듈은 연동 템플릿의 ScNotification을 직접 보지 않는다.
    /// </summary>
    public struct NppNotification
    {
        public NppNotification(NppNotificationKind kind, string bufferId = "")
        {
            Kind = kind;
            BufferId = bufferId ?? "";
        }

        public NppNotificationKind Kind { get; }

        /// <summary>BufferActivated, FileSaved, FileRenamed일 때의 버퍼 ID. 그 밖에는 빈 문자열.</summary>
        public string BufferId { get; }
    }
}
