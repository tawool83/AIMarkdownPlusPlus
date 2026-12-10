using System;
using AIMarkdownPlusPlus.Infrastructure.Settings;

namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>플러그인 설정의 읽기, 변경, 저장.</summary>
    public interface ISettingsStore
    {
        /// <summary>현재 설정. 직접 고치지 말고 Update를 쓴다.</summary>
        PluginSettings Current { get; }

        /// <summary>설정을 바꾸고 저장한 뒤 Changed를 발생시킨다.</summary>
        void Update(Action<PluginSettings> change);

        event Action<PluginSettings> Changed;
    }
}
