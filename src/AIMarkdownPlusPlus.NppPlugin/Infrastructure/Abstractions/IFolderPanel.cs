namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>Notepad++의 "폴더를 작업 영역으로" 창. UI 스레드에서 호출한다. Design Ref: workspace-chat §4.5</summary>
    public interface IFolderPanel
    {
        /// <summary>
        /// 폴더 창에 폴더를 추가하고 창을 보여 달라고 요청한다. 이미 있는 폴더면 창만 보인다.
        /// 요청하지 못했으면 false. 호출자가 직접 여는 방법을 안내한다.
        /// </summary>
        bool Open(string directory);
    }

    /// <summary>테스트에 쓰는 빈 구현. 열지 못한 것으로 답한다.</summary>
    public sealed class NullFolderPanel : IFolderPanel
    {
        public static readonly NullFolderPanel Instance = new NullFolderPanel();

        public bool Open(string directory)
        {
            return false;
        }
    }
}
