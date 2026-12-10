namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>사용자에게 보이는 대화상자. UI 스레드에서 호출한다.</summary>
    public interface IDialogService
    {
        /// <summary>저장할 파일 경로를 묻는다. 취소하면 null.</summary>
        string ShowSaveFile(string defaultFileName, string initialDirectory, string filter);

        void ShowInfo(string message);

        void ShowError(string message);
    }
}
