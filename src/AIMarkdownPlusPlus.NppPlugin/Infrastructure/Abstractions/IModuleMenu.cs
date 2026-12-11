namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>모듈이 자기 메뉴 명령의 체크 표시를 바꾼다. Design Ref: workspace-chat §5.3</summary>
    public interface IModuleMenu
    {
        /// <param name="commandKey">모듈의 선언(ModuleManifest)에 있는 명령의 Key.</param>
        void SetChecked(string commandKey, bool isChecked);
    }

    /// <summary>테스트에 쓰는 빈 구현.</summary>
    public sealed class NullModuleMenu : IModuleMenu
    {
        public static readonly NullModuleMenu Instance = new NullModuleMenu();

        public void SetChecked(string commandKey, bool isChecked)
        {
        }
    }
}
