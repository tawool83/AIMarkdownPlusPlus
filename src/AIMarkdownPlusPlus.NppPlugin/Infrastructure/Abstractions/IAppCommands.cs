namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>모듈이 호스트에 부탁하는, 모듈 바깥의 동작. UI 스레드에서 부른다.</summary>
    public interface IAppCommands
    {
        /// <summary>설정 창을 연다. 닫힐 때까지 돌아오지 않는다.</summary>
        void OpenSettings();
    }

    /// <summary>테스트에 쓰는 빈 구현.</summary>
    public sealed class NullAppCommands : IAppCommands
    {
        public static readonly NullAppCommands Instance = new NullAppCommands();

        public void OpenSettings()
        {
        }
    }
}
