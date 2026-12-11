using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AIMarkdownPlusPlus.Infrastructure.Abstractions
{
    /// <summary>설정 창이 [연결 확인]으로 보내는 값. 아직 저장하지 않은 값이다.</summary>
    public sealed class AiConnectionInfo
    {
        /// <summary>PluginSettings.ClaudeProviderName 또는 OpenAiProviderName.</summary>
        public string Provider { get; set; }

        /// <summary>OpenAI 호환 엔드포인트. Claude는 쓰지 않는다.</summary>
        public string BaseUrl { get; set; }

        /// <summary>창에 새로 적은 키(평문). 비어 있으면 StoredKey를 쓴다.</summary>
        public string TypedKey { get; set; }

        /// <summary>저장돼 있는 키(암호문). 없거나 지우기로 했으면 null.</summary>
        public string StoredKey { get; set; }
    }

    /// <summary>[연결 확인]의 결과. 사용자에게 보일 글과 모델 목록.</summary>
    public sealed class AiConnectionResult
    {
        public bool Ok { get; set; }

        public string Message { get; set; }

        public IReadOnlyList<string> Models { get; set; } = new string[0];
    }

    /// <summary>
    /// 설정 창의 [연결 확인]. 모델 목록을 불러 연결과 키를 함께 확인한다. Design Ref: workspace-chat §14.5, §14.6
    /// 설정 창(Infrastructure)은 공급자(Core)를 모르므로 조립 지점이 구현을 넘긴다. 예외를 내지 않는다.
    /// </summary>
    public interface IAiConnectionProbe
    {
        Task<AiConnectionResult> CheckAsync(AiConnectionInfo info, CancellationToken cancellation);
    }
}
