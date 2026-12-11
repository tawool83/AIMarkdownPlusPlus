namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>모듈이 보는 자기 도킹 패널. Design Ref: workspace-chat §5.3</summary>
    public interface IPanel
    {
        bool IsVisible { get; }

        void Show();

        void Hide();
    }

    /// <summary>패널이 없는 모듈과 테스트에 쓰는 빈 구현.</summary>
    public sealed class NullPanel : IPanel
    {
        public static readonly NullPanel Instance = new NullPanel();

        public bool IsVisible => false;

        public void Show()
        {
        }

        public void Hide()
        {
        }
    }
}
